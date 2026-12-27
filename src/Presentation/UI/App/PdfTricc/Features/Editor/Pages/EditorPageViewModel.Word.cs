using PdfTricc.Application.Common.Interfaces;
using PdfTricc.Application.Common.Models;
using PdfTricc.Features.Editor.Services;
using PdfTricc.Features.Home.Services;

namespace PdfTricc.Features.Editor.Pages;

/// <summary>Chuyển file đang mở sang Word (màn <see cref="Views.WordView"/>).</summary>
public sealed partial class EditorPageViewModel
{
    private static readonly SemaphoreSlim WordGate = new(1, 1); // mỗi lúc chỉ mở một Word ẩn

    /// <summary>Có Word trên máy thì mới xem trước được đúng như Word sẽ hiện.</summary>
    public static bool CanPreviewWord { get; } = OfficeToPdf.IsInstalled(OfficeApp.Word);

    public Task SaveWordAsync(WordDraft draft) => RunBusyAsync(async () =>
    {
        if (!await licenseDialog.AllowAsync() || Document is not { } document
            || await SavePdfDialog.ShowAsync(Path.GetDirectoryName(document.Path)!, $"{Path.GetFileNameWithoutExtension(FileName)}.docx", "Tài liệu Word (*.docx)\0*.docx\0", "docx") is not { } path)
        {
            return;
        }

        exporter.Report(await PdfExporter.WriteAsync(path, await draft.ToDocxAsync()), $"Đã chuyển {draft.PageCount} trang sang Word", path);
    }, "Không chuyển được sang Word");

    /// <summary>Nhờ Word dàn trang file sắp tạo ra, để xem trước. null là đã bị bỏ giữa chừng.</summary>
    public async Task<IPdfDocument?> PreviewWordAsync(WordDraft draft, CancellationToken cancel)
    {
        var name = Path.Combine(Path.GetTempPath(), $"pdftricc-{Guid.NewGuid():N}");
        await WordGate.WaitAsync(cancel);
        try
        {
            await File.WriteAllBytesAsync(name + ".docx", await draft.ToDocxAsync(), cancel);
            cancel.ThrowIfCancellationRequested();
            await OfficeToPdf.ConvertAsync(OfficeApp.Word, name + ".docx", name + ".pdf");
            return (await engine.OpenAsync(name + ".pdf")).Document;
        }
        finally
        {
            WordGate.Release();
            DeleteTemp(name + ".docx");
            DeleteTemp(name + ".pdf");
        }
    }

    public void WarnNoPreview() => Toast.Warning("Chưa xem trước được", "Word không dàn trang được lúc này. Vẫn chuyển sang Word bình thường.");

    public void WarnPages(int count) => exporter.ReadPages("?", count); // chỉ để báo sai

    private static void DeleteTemp(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warning(ex, "Không xoá được file tạm");
        }
    }
}
