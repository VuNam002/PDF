using PdfTricc.Application.Common.Export;
using PdfTricc.Application.Common.Interfaces;
using PdfTricc.Application.Common.Models;
using PdfTricc.Application.Common.Ocr;
using PdfTricc.Features.Editor.Services;
using PdfTricc.Features.Editor.Views;
using PdfTricc.UI.Controls;

namespace PdfTricc.Features.Editor.Pages;

/// <summary>Nhận dạng chữ trên trang scan: đặt một lớp chữ ẩn lên ảnh để tìm, chép và xuất chữ được. Hoàn tác được như mọi thao tác sửa.</summary>
public sealed partial class EditorPageViewModel
{
    [RelayCommand]
    private async Task RecognizeTextAsync()
    {
        if (!IsBusy && CanEdit && await CommitTextAsync() && await licenseDialog.AllowAsync())
        {
            await RunBusyAsync(RecognizeCoreAsync, "Không nhận dạng được chữ");
        }
    }

    private async Task RecognizeCoreAsync()
    {
        if (Document is not { } document)
        {
            return;
        }

        var texts = await PdfExporter.ReadPagesAsync(document);

        // Kể cả trang không phải ảnh mà cũng không có chữ: bản vẽ hay xuất chữ thành nét.
        var scans = Enumerable.Range(0, texts.Count).Where(i => texts[i].IsPicture || texts[i].Kind is PdfPageTextKind.Scan or PdfPageTextKind.Empty).ToList();
        if (scans.Count == 0)
        {
            Toast.Info("Không có trang scan", "Chữ trong file này đã là chữ thật, tìm và chép được sẵn.");
            return;
        }

        // Chọn sẵn các trang chưa có chữ; mọi trang đều đã có thì đọc lại tất cả.
        var missing = scans.Where(i => texts[i].Hidden.Count == 0).ToList();
        List<(string Text, IReadOnlyList<int> Pages)> scopes = [];
        if (missing.Count > 0)
        {
            scopes.Add(($"{missing.Count} trang chưa có chữ", missing));
        }

        if (missing.Count < scans.Count)
        {
            scopes.Add(($"Đọc lại cả {scans.Count} trang scan", scans));
        }

        if (scans.Contains(CurrentPage) && scans.Count > 1)
        {
            scopes.Add(($"Chỉ trang đang xem (trang {CurrentPage + 1})", [CurrentPage]));
        }

        var (scope, language) = (FormDialog.Choice(0, [.. scopes.Select(s => s.Text)]), OcrLanguageInput());
        if (await FormDialog.ShowAsync("Nhận dạng chữ", "Đọc chữ trong ảnh scan để tìm, chép và xuất ra được. Hình trang giữ nguyên. Chạy ngay trên máy, không cần mạng.",
            "Bắt đầu", null, ("Trang", scope), ("Ngôn ngữ", language)) != FormAnswer.Accept)
        {
            return;
        }

        var pages = scopes[Math.Max(0, scope.SelectedIndex)].Pages;
        List<(int Page, IReadOnlyList<OcrLine> Lines)> found = [];
        IReadOnlyList<int>? failed = null;
        await WithProgressAsync("Đang nhận dạng chữ…", async (progress, cancel) =>
        {
            const double reading = 0.6; // phần của thanh tiến độ dành cho đọc, còn lại là ghi vào trang
            var read = await OcrPages.ReadAsync(document, pages, ocr, OcrLanguages[Math.Max(0, language.SelectedIndex)], n => progress.Report(reading * n / pages.Count), cancel);
            found = [.. read.Where(p => p.Lines.Count > 0)];
            return failed = await document.SetHiddenTextAsync(found, n => progress.Report(reading + (1 - reading) * n / found.Count), cancel);
        });
        if (failed is null)
        {
            return; // đã huỷ, chưa trang nào bị đổi
        }

        if (found.Count == 0)
        {
            Toast.Info("Không thấy chữ nào", "Trang trống, ảnh quá mờ, hoặc là chữ viết tay.");
            return;
        }

        var done = found.Where(p => !failed.Contains(p.Page)).ToList();
        if (done.Count > 0)
        {
            AfterEdit(document, null);
            Toast.Show(ToastKind.Success, $"Đã nhận dạng {done.Count} trang, {done.Sum(p => p.Lines.Sum(l => l.Words.Count))} từ",
                "Giờ tìm (Ctrl+F) và xuất chữ được. Nhớ bấm Lưu. Máy có thể đọc sai vài chữ, hãy xem lại số liệu quan trọng.", 12000, "Chép chữ", () => CopyPagesAsync(document, [.. done.Select(p => p.Page)]).FireAndForget());
        }

        if (failed.Count > 0)
        {
            Toast.Warning($"{failed.Count} trang không ghi được chữ", $"Trang {string.Join(", ", failed.Take(10).Select(p => p + 1))}: nội dung trang quá đặc biệt nên giữ nguyên cho an toàn.");
        }
    }

    internal static readonly OcrLanguage[] OcrLanguages = [OcrLanguage.Vietnamese, OcrLanguage.English];

    private static Select OcrLanguageInput() => FormDialog.Choice(0, "Tiếng Việt (có lẫn tiếng Anh cũng được)", "Chỉ tiếng Anh");

    private async Task CopyPagesAsync(IPdfDocument document, IReadOnlyList<int> pages)
    {
        try
        {
            var texts = new List<PdfPageText>();
            foreach (var page in pages)
            {
                texts.Add((await document.ReadTextAsync(page)).WithHidden());
            }

            SystemClipboard.SetText(TextExport.ToText(texts));
            Toast.Success("Đã chép chữ", "Dán vào Word, Zalo hay chỗ khác bằng Ctrl+V.");
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Không chép được chữ");
            Toast.Error("Không chép được chữ", "Hãy thử lại.");
        }
    }
}
