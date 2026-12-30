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
        var plan = matches.Count == 1 ? await PlanCoversAsync(document, hidden, query, by, null, default)
            : await WithProgressAsync("Đang thay chữ trong ảnh scan…", (progress, cancel) => PlanCoversAsync(document, hidden, query, by, progress, cancel));
        if (plan is null || !ReferenceEquals(Document, document))
        {
            return; // đã huỷ, chưa đổi gì
        }

        var (done, problem) = (0, (string?)null);
        if (plan.Count > 0)
        {
            var results = await document.CoverAsync([.. plan.Select(p => p.Cover)]);
            done = plan.Zip(results).GroupBy(p => p.First.Match).Count(g => g.All(p => p.Second.Status == PdfTextStatus.Success));
            problem = results.Select(Problem).FirstOrDefault(p => p is not null);
        }

        var missed = hidden.Count - done;
        var real = matches.Where(m => !m.IsHidden).ToList();
        if (real.Count > 0)
        {
            var (texts, broken) = await RewordAsync(document, real, query, by);
            var result = await document.RewriteTextAsync([.. real.Select(m => m.Page).Distinct()], null, (p, l) => texts.TryGetValue((p, l.Id), out var text) ? new PdfTextRewrite(text, PdfTextChange.None) : null, PdfTextFit.Shrink);
            ExplainFailed(result);
            ExplainBroken(broken);
            done += result.Changed > 0 ? Math.Max(1, real.Count - broken - result.Failed) : 0;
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

    /// <returns>Các miếng che kèm số thứ tự chỗ khớp; chỗ nào không chắc dù chỉ một dòng thì bỏ cả chỗ đó.</returns>
    private async Task<IReadOnlyList<(int Match, PdfCover Cover)>> PlanCoversAsync(IPdfDocument document, IReadOnlyList<PdfTextMatch> matches, PdfFind query, string by, IProgress<double>? progress, CancellationToken cancel)
    {
        var scans = ScansOf(document);

        // Trang có sẵn lớp chữ tốt thì lúc tìm chưa phải đọc ảnh; giờ cần biết đúng chỗ chữ nằm.
        var unread = matches.Select(m => m.Page).Distinct().Where(p => scans.LinesOf(p) is null).ToList();
        if (unread.Count > 0)
        {
            scans.Keep(await OcrPages.ReadAsync(document, unread, ocr, OcrLanguage.Vietnamese, n => progress?.Report(0.5 * n / unread.Count), cancel, spares: true));
        }

        using var options = JsonDocument.Parse(new JsonObject { ["find"] = query.Text.Trim() }.ToJsonString());
        var (spots, owners) = (new List<Spot>(), new List<int>());
        for (var i = 0; i < matches.Count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            var (match, lines) = (matches[i], scans.LinesOf(matches[i].Page) ?? []);
            var find = matches[i].IsNear ? query with { IgnoreAccents = true } : query;
            if (match.IsWrapped)
            {
                var rows = WrappedSpots(match, lines, find, by, document.Pages[match.Page].Width, i);
                spots.AddRange(rows);
                owners.AddRange(rows.Select(_ => i));
                continue;
            }

            var spot = SpotsIn(match.Page, [.. lines.Where(l => l.Turn == 0)], lines, find, document.Pages[match.Page].Width).Find(s => ScanPages.Overlaps(s.Box, match.Bounds));
            if (spot is not null)
            {
                spots.Add(spot);
                owners.Add(i);
            }
        }

        var read = unread.Count > 0 ? 0.5 : 0;
        var covers = await PlanCoversAsync(document, spots, by, options.RootElement, share => progress?.Report(read + (1 - read) * share), cancel);
        var unsure = owners.Where((_, i) => covers[i] is null).ToHashSet();
        return [.. owners.Zip(covers).Where(p => !unsure.Contains(p.First)).Select(p => (p.First, p.Second!))];
    }
}
