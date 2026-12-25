using System.Text;
using PdfTricc.Application.Common.Export;
using PdfTricc.Application.Common.Interfaces;
using PdfTricc.Application.Common.Models;
using PdfTricc.Features.Editor.Views;
using PdfTricc.UI.Controls;

namespace PdfTricc.Features.Editor.Services;

/// <summary>
/// Xuất ra Word, Excel, chữ, ảnh và tách file. Dùng chung cho trang chủ và màn chỉnh sửa; file nguồn không đổi.
/// <c>working</c> được gọi khi người dùng đã chọn xong và bắt đầu làm.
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
    public async Task SplitAsync(IPdfDocument document, string name, Action<string>? working = null)
    {
        if (document.Pages.Count < 2)
        {
            Toast.Info("Không tách được", "File chỉ có một trang.");
            return;
        }

        var each = new Input { Text = "1", Keyboard = Keyboard.Numeric };
        if (await FormDialog.ShowAsync("Tách file", $"“{name}” có {document.Pages.Count} trang. File gốc được giữ nguyên.", "Chọn thư mục", null, ("Mỗi file có bao nhiêu trang", each)) != FormAnswer.Accept)
        {
            return;
        }

        if (!int.TryParse(each.Text, out var count) || count < 1 || count >= document.Pages.Count)
        {
            Toast.Warning("Số trang chưa đúng", $"Nhập một số từ 1 đến {document.Pages.Count - 1}.");
            return;
        }

        if (await FolderDialog.ShowAsync() is not { } folder)
        {
            return;
        }

        working?.Invoke("Đang tách file…");
        var digits = document.Pages.Count.ToString().Length;
        var parts = Enumerable.Range(0, document.Pages.Count).Chunk(count)
            .Select(p => (Name($"{p[0] + 1}".PadLeft(digits, '0') + (p.Length > 1 ? $"-{p[^1] + 1}" : string.Empty)), (IReadOnlyList<int>)p)).ToList();
        Report(await document.ExportPagesAsync(parts), $"Đã tách thành {parts.Count} file", parts[0].Item1);

        string Name(string part) => FreePath(folder, $"{Path.GetFileNameWithoutExtension(name)}_trang-{part}", ".pdf");
    }

    public async Task ExportImagesAsync(IPdfDocument document, string name, Action<string>? working = null)
    {
        int[] sharpness = [96, 150, 300];
        var (format, dpi, pagesText) = (FormDialog.Choice(0, "PNG (nét, file to)", "JPG (file nhỏ)"), FormDialog.Choice(1, "Xem trên màn hình (96 dpi)", "Vừa (150 dpi)", "In ấn (300 dpi)"), PagesInput());
        if (await FormDialog.ShowAsync("Xuất ra ảnh", "Mỗi trang thành một ảnh.", "Chọn thư mục", null, ("Loại ảnh", format), ("Độ nét", dpi), ("Trang", pagesText)) != FormAnswer.Accept
            || ReadPages(pagesText.Text, document.Pages.Count) is not { } pages || await FolderDialog.ShowAsync() is not { } folder)
        {
            return;
        }

        var (jpeg, dots, first) = (format.SelectedIndex == 1, sharpness[dpi.SelectedIndex], string.Empty);
        for (var i = 0; i < pages.Count; i++)
        {
            var page = pages[i];
            working?.Invoke($"Đang xuất ảnh {i + 1}/{pages.Count}…");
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
                return;
            }

            first = first.Length == 0 ? path : first;
        }

        Report(PdfSaveStatus.Success, $"Đã xuất {pages.Count} ảnh", first);
    }

    /// <param name="format">"docx", "xlsx" hoặc "txt". Cả ba chỉ có chữ, không có hình và đường kẻ bảng.</param>
    public async Task ExportTextAsync(IPdfDocument document, string name, string format, Action<string>? working = null)
    {
        working?.Invoke("Đang đọc chữ trong file…");
        var texts = await ReadAllTextAsync(document);
        if (texts.All(t => t.Lines.Count == 0))
        {
            Toast.Info("Không có chữ để xuất", "File này chỉ có ảnh, có thể là file scan.");
            return;
        }

        var (filter, done) = format switch
        {
            "docx" => ("Tài liệu Word (*.docx)\0*.docx\0", "Đã xuất chữ ra Word"),
            "xlsx" => ("Bảng tính Excel (*.xlsx)\0*.xlsx\0", "Đã xuất chữ ra Excel"),
            _ => ("File chữ (*.txt)\0*.txt\0", "Đã xuất chữ"),
        };
        if (await SavePdfDialog.ShowAsync(Path.GetDirectoryName(document.Path)!, $"{Path.GetFileNameWithoutExtension(name)}.{format}", filter, format) is not { } path)
        {
            return;
        }

        var sizes = document.Pages;
        var content = await Task.Run(() =>
        {
            using var output = new MemoryStream();
            switch (format)
            {
                case "docx":
                    TextExport.WriteDocx(output, texts, sizes);
                    break;
                case "xlsx":
                    ExcelExport.WriteXlsx(output, texts);
                    break;
                default:
                    output.Write([0xEF, 0xBB, 0xBF]);
                    output.Write(Encoding.UTF8.GetBytes(TextExport.ToText(texts)));
                    break;
            }

            return output.ToArray();
        });
        Report(await WriteAsync(path, content), done, path);
    }

    public static async Task<IReadOnlyList<PdfPageText>> ReadAllTextAsync(IPdfDocument document)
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
            Toast.Error("Không ghi được file", status switch
            {
                PdfSaveStatus.FileInUse => "File đang mở ở chương trình khác.",
                PdfSaveStatus.DiskFull => "Ổ đĩa đã đầy.",
                PdfSaveStatus.AccessDenied => "Bạn không có quyền ghi vào đây. Hãy chọn nơi khác.",
                _ => "Hãy chọn nơi khác rồi thử lại.",
            });
        }
    }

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
