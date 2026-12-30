using System.Text.Json;
using System.Text.Json.Nodes;
using PdfTricc.Application.Common.Interfaces;
using PdfTricc.Application.Common.Models;
using PdfTricc.Application.Common.Ocr;

namespace PdfTricc.Features.Editor.Pages;

/// <summary>Thay chữ trong ảnh scan ngay từ ô tìm: che chữ cũ rồi gõ chữ mới đúng chỗ, đúng cỡ.</summary>
public sealed partial class EditorPageViewModel
{
    /// <summary>Thay các chỗ này; chỗ nào là chữ thật thì sửa thẳng, chỗ nào trong ảnh thì che và gõ đè.</summary>
    private Task RetypeScansAsync(IReadOnlyList<PdfTextMatch> matches) => RunBusyAsync(async () =>
    {
        var (query, by) = (Query, ReplaceText.Trim());
        if (Document is not { } document)
        {
            return;
        }

        if (by.Length == 0)
        {
            Toast.Info("Chưa có chữ mới", "Gõ chữ mới vào ô “Thay bằng” rồi bấm Thay.");
            return;
        }

        var hidden = matches.Where(m => m.IsHidden).ToList();
        var covers = matches.Count == 1 ? await PlanCoversAsync(document, hidden, query, by, null, default)
            : await WithProgressAsync("Đang thay chữ trong ảnh scan…", (progress, cancel) => PlanCoversAsync(document, hidden, query, by, progress, cancel));
        if (covers is null || !ReferenceEquals(Document, document))
        {
            return; // đã huỷ, chưa đổi gì
        }

        var (done, problem) = (0, (string?)null);
        if (covers.Count > 0)
        {
            foreach (var result in await document.CoverAsync(covers))
            {
                done += result.Status == PdfTextStatus.Success ? 1 : 0;
                problem ??= Problem(result);
            }
        }

        var missed = hidden.Count - done;
        var real = matches.Where(m => !m.IsHidden).ToList();
        if (real.Count > 0)
        {
            var result = await document.RewriteTextAsync([.. real.Select(m => m.Page).Distinct()], null, (_, l) => query.In(l.Text).Any() ? new PdfTextRewrite(query.Replace(l.Text, by), PdfTextChange.None) : null, PdfTextFit.Shrink);
            ExplainFailed(result);
            done += result.Changed > 0 ? real.Count - result.Failed : 0;
        }

        if (done > 0)
        {
            _findFrom = matches.Count == 1 ? (matches[0].Page, matches[0].LineId, matches[0].Start + 1) : null;
            AfterEdit(document, null);
            Toast.Success(matches.Count == 1 ? $"Đã thay ở trang {matches[0].Page + 1}" : $"Đã thay {done} chỗ", "Chữ cũ được che bằng màu giấy. Bấm Ctrl+Z để bỏ, xem lại rồi hãy Lưu.");
        }

        if (missed > 0)
        {
            Toast.Warning($"{missed} chỗ chưa thay được", (problem ?? "Chữ chạy dọc hoặc quá mờ") + ". Hãy dùng “Che và gõ đè” ở thẻ Trang chủ cho các chỗ này.");
        }
    }, "Không thay được");

    private async Task<IReadOnlyList<PdfCover>> PlanCoversAsync(IPdfDocument document, IReadOnlyList<PdfTextMatch> matches, PdfFind query, string by, IProgress<double>? progress, CancellationToken cancel)
    {
        var scans = ScansOf(document);

        // Trang có sẵn lớp chữ tốt thì lúc tìm chưa phải đọc ảnh; giờ cần biết đúng chỗ chữ nằm.
        var unread = matches.Select(m => m.Page).Distinct().Where(p => scans.LinesOf(p) is null).ToList();
        if (unread.Count > 0)
        {
            scans.Keep(await OcrPages.ReadAsync(document, unread, ocr, OcrLanguage.Vietnamese, n => progress?.Report(0.5 * n / unread.Count), cancel));
        }

        using var options = JsonDocument.Parse(new JsonObject { ["find"] = query.Text.Trim() }.ToJsonString());
        var covers = new List<PdfCover>();
        for (var i = 0; i < matches.Count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            var (match, lines) = (matches[i], scans.LinesOf(matches[i].Page) ?? []);
            var spot = SpotsIn(match.Page, [.. lines.Where(l => l.Turn == 0)], lines, query, document.Pages[match.Page].Width).Find(s => ScanPages.Overlaps(s.Box, match.Bounds));
            if (spot is not null)
            {
                covers.Add(await PlanCoverAsync(document, spot, by, options.RootElement));
            }

            progress?.Report((unread.Count > 0 ? 0.5 : 0) + (unread.Count > 0 ? 0.5 : 1) * (i + 1) / matches.Count);
        }

        return covers;
    }
}
