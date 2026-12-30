using System.Text;
using PdfTricc.Application.Common.Export;
using PdfTricc.Application.Common.Interfaces;
using PdfTricc.Application.Common.Models;
using PdfTricc.Features.Editor.Views;
using PdfTricc.UI.Controls;

namespace PdfTricc.Features.Editor.Services;

/// <summary>
/// Xuất ra Excel, chữ, ảnh và tách file ở màn chỉnh sửa; file nguồn không đổi. Chuyển cả loạt file thì ở màn chuyển đổi.
/// </summary>
public sealed class PdfExporter(IAppNavigator navigator)
{
    private IToastService Toast => navigator.Toast;

    internal static Input PagesInput() => new() { Placeholder = "Để trống là mọi trang, hoặc ví dụ 2-5, 8" };

    /// <summary>null là nhập sai (đã báo).</summary>
    public IReadOnlyList<int>? ReadPages(string? text, int count)
    {
        var pages = string.IsNullOrWhiteSpace(text) ? [.. Enumerable.Range(0, count)] : PageList.Parse(text, count);
        if (pages is null)
        {
            Toast.Warning("Số trang chưa đúng", $"Nhập số trang từ 1 đến {count}, ví dụ 2-5, 8.");
        }

        return pages;
    }

    /// <param name="name">Tên file, dùng để đặt tên các file tách ra.</param>
    /// <param name="parts">Mỗi phần: trang đầu (chỉ số từ 0) và số trang.</param>
    public async Task SplitAsync(IPdfDocument document, string name, IReadOnlyList<(int First, int Count)> parts)
    {
        if (await FolderDialog.ShowAsync() is { } folder)
        {
            await SplitAsync(document, name, parts, folder);
        }
    }

    /// <returns>Kết quả ghi và file đầu tiên.</returns>
    public async Task<(PdfSaveStatus Status, string First)> SplitAsync(IPdfDocument document, string name, IReadOnlyList<(int First, int Count)> parts, string folder)
    {
        var digits = document.Pages.Count.ToString().Length;
        var files = parts.Select(p => (Name(p.First + 1, p.First + p.Count), (IReadOnlyList<int>)[.. Enumerable.Range(p.First, p.Count)])).ToList();
        var status = await document.ExportPagesAsync(files);
        Report(status, $"Đã tách thành {files.Count} file", files[0].Item1);
        return (status, files[0].Item1);

        string Name(int first, int last) => FreePath(folder, $"{Path.GetFileNameWithoutExtension(name)}_trang-{Number(first)}" + (last > first ? $"-{Number(last)}" : string.Empty), ".pdf");
        string Number(int page) => page.ToString().PadLeft(digits, '0');
    }

    public async Task ExportImagesAsync(IPdfDocument document, string name)
    {
        int[] sharpness = [96, 150, 300];
        var (format, dpi, pagesText) = (FormDialog.Choice(0, "PNG (nét, file to)", "JPG (file nhỏ)"), FormDialog.Choice(1, "Xem trên màn hình (96 dpi)", "Vừa (150 dpi)", "In ấn (300 dpi)"), PagesInput());
        if (await FormDialog.ShowAsync("Xuất ra ảnh", "Mỗi trang thành một ảnh.", "Chọn thư mục", null, ("Loại ảnh", format), ("Độ nét", dpi), ("Trang", pagesText)) != FormAnswer.Accept
            || ReadPages(pagesText.Text, document.Pages.Count) is not { } pages || await FolderDialog.ShowAsync() is not { } folder)
        {
            return;
        }

        await ExportImagesAsync(document, name, pages, format.SelectedIndex == 1, sharpness[dpi.SelectedIndex], folder);
    }

    /// <returns>Kết quả ghi và ảnh đầu tiên.</returns>
    public async Task<(PdfSaveStatus Status, string First)> ExportImagesAsync(IPdfDocument document, string name, IReadOnlyList<int> pages, bool jpeg, int dots, string folder, CancellationToken cancel = default)
    {
        var first = string.Empty;
        for (var i = 0; i < pages.Count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            var page = pages[i];
            if (await document.RenderAsync(page, (int)Math.Round(document.Pages[page].Width / 72 * dots)) is not { } bmp)
            {
                throw new InvalidOperationException($"Trang {page + 1} bị hỏng, không vẽ được.");
            }

            var image = await Task.Run(() => ImageFiles.FromBmpAsync(bmp, jpeg, dots));
            var path = FreePath(folder, $"{Path.GetFileNameWithoutExtension(name)}_trang-{(page + 1).ToString().PadLeft(document.Pages.Count.ToString().Length, '0')}", jpeg ? ".jpg" : ".png");
            var status = await WriteAsync(path, image);
            if (status != PdfSaveStatus.Success)
            {
                Report(status, string.Empty, path);
                return (status, path);
            }

            first = first.Length == 0 ? path : first;
        }

        Report(PdfSaveStatus.Success, $"Đã xuất {pages.Count} ảnh", first);
        return (PdfSaveStatus.Success, first);
    }

    /// <param name="format">"xlsx" hoặc "txt". Chỉ có chữ, không có hình và đường kẻ bảng.</param>
    public async Task ExportTextAsync(IPdfDocument document, string name, string format)
    {
        var texts = await ReadAllTextAsync(document);
        if (texts.All(t => t.Lines.Count == 0))
        {
            Toast.Info("Không có chữ để xuất", "File này chỉ có ảnh, có thể là file scan. Hãy bấm “Nhận dạng chữ” ở thẻ Trang chủ trước.");
            return;
        }

        var (filter, done) = format switch
        {
            "xlsx" => ("Bảng tính Excel (*.xlsx)\0*.xlsx\0", "Đã xuất chữ ra Excel"),
            _ => ("File chữ (*.txt)\0*.txt\0", "Đã xuất chữ"),
        };
        if (await SavePdfDialog.ShowAsync(Path.GetDirectoryName(document.Path)!, $"{Path.GetFileNameWithoutExtension(name)}.{format}", filter, format) is not { } path)
        {
            return;
        }

        Report(await WriteAsync(path, await Task.Run(() => TextFile(texts, format))), done, path);
    }

    /// <summary>Nội dung file "xlsx" hoặc "txt".</summary>
    /// <param name="firstPage">Số của trang đầu trong <paramref name="texts"/>, để đặt tên sheet.</param>
    public static byte[] TextFile(IReadOnlyList<PdfPageText> texts, string format, int firstPage = 1)
    {
        using var output = new MemoryStream();
        switch (format)
        {
            case "xlsx":
                ExcelExport.WriteXlsx(output, texts, firstPage);
                break;
            default:
                output.Write([0xEF, 0xBB, 0xBF]);
                output.Write(Encoding.UTF8.GetBytes(TextExport.ToText(texts)));
                break;
        }

        return output.ToArray();
    }

    /// <summary>Mọi chữ đọc được, kể cả lớp chữ nhận dạng từ ảnh scan.</summary>
    public static async Task<IReadOnlyList<PdfPageText>> ReadAllTextAsync(IPdfDocument document) =>
        [.. (await ReadPagesAsync(document)).Select(t => t.WithHidden())];

    public static async Task<IReadOnlyList<PdfPageText>> ReadPagesAsync(IPdfDocument document)
    {
        var texts = new List<PdfPageText>();
        for (var i = 0; i < document.Pages.Count; i++)
        {
            texts.Add(await document.ReadTextAsync(i));
        }

        return texts;
    }

    /// <summary>Không bao giờ đè lên file có sẵn.</summary>
    public static string FreePath(string folder, string name, string extension)
    {
        var path = Path.Combine(folder, name + extension);
        for (var i = 2; File.Exists(path); i++)
        {
            path = Path.Combine(folder, $"{name} ({i}){extension}");
        }

        return path;
    }

    /// <summary>Báo đã ghi xong file ở <paramref name="path"/>, hoặc vì sao không ghi được.</summary>
    public void Report(PdfSaveStatus status, string done, string path)
    {
        if (status == PdfSaveStatus.Success)
        {
            Toast.Show(ToastKind.Success, done, Path.GetFileName(path), 8000, "Mở thư mục", () => ShowInFolder(path));
        }
        else
        {
            Toast.Error("Không ghi được file", Reason(status));
        }
    }

    /// <summary>Vì sao không ghi được file.</summary>
    public static string Reason(PdfSaveStatus status) => status switch
    {
        PdfSaveStatus.FileInUse => "File đang mở ở chương trình khác.",
        PdfSaveStatus.DiskFull => "Ổ đĩa đã đầy.",
        PdfSaveStatus.AccessDenied => "Bạn không có quyền ghi vào đây. Hãy chọn nơi khác.",
        _ => "Hãy chọn nơi khác rồi thử lại.",
    };

    public static void ShowInFolder(string path) =>
        System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{path}\"")?.Dispose();

    public static async Task<PdfSaveStatus> WriteAsync(string path, byte[] content)
    {
        try
        {
            await File.WriteAllBytesAsync(path, content);
            return PdfSaveStatus.Success;
        }
        catch (UnauthorizedAccessException)
        {
            return PdfSaveStatus.AccessDenied;
        }
        catch (IOException ex)
        {
            Log.Warning(ex, "Không ghi được file xuất ra");
            return (ex.HResult & 0xFFFF) switch
            {
                32 or 33 => PdfSaveStatus.FileInUse,
                39 or 112 => PdfSaveStatus.DiskFull,
                _ => PdfSaveStatus.Failed,
            };
        }
    }
}
