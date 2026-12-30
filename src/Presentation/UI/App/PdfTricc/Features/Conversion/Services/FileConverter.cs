#if WINDOWS
using System.Text;
using PdfTricc.Application.Common.Export;
using PdfTricc.Application.Common.Interfaces;
using PdfTricc.Application.Common.Models;
using PdfTricc.Application.Common.Ocr;
using PdfTricc.Features.Editor.Services;
using PdfTricc.Features.Home.Services;

namespace PdfTricc.Features.Conversion.Services;

/// <summary>Lỗi đã có sẵn câu giải thích cho người dùng.</summary>
/// <param name="isLocked">Nhập đúng mật khẩu thì chuyển được.</param>
public sealed class ConvertException(string message, bool isLocked = false) : Exception(message)
{
    public bool IsLocked { get; } = isLocked;
}

/// <param name="Office">Phần mềm dùng để chuyển sang PDF; null là lấy nội dung từ PDF ra.</param>
/// <param name="Extension">Loại file ra, có dấu chấm.</param>
/// <param name="Folder">null là cùng thư mục với file gốc.</param>
/// <param name="Ocr">Nhận dạng chữ khi chuyển ảnh sang PDF; null là không.</param>
public sealed record ConvertOptions(OfficeApp? Office, string Extension, int Dpi, string? Folder, OcrLanguage? Ocr = null, bool Flatten = false);

/// <summary>Chuyển một file mà không hỏi gì giữa chừng, để chạy được cả danh sách. Không bao giờ đè lên file có sẵn.</summary>
public sealed class FileConverter(IPdfEngine engine, IOcrEngine ocr)
{
    /// <summary>Mở file để lấy nội dung. Sai hoặc thiếu mật khẩu thì là <see cref="ConvertException.IsLocked"/>.</summary>
    public async Task<IPdfDocument> OpenAsync(string path, string? password)
    {
        var result = await engine.OpenAsync(path, password);
        if (result is not { Status: PdfOpenStatus.Success, Document: { } document })
        {
            throw result.Status switch
            {
                PdfOpenStatus.PasswordRequired => new ConvertException("Có mật khẩu, bấm ổ khoá để nhập", isLocked: true),
                PdfOpenStatus.UnsupportedSecurity => new ConvertException("Kiểu bảo vệ chưa được hỗ trợ"),
                PdfOpenStatus.Unreadable => new ConvertException("Không đọc được, file đã bị xoá, chuyển chỗ hoặc không có quyền mở"),
                _ => new ConvertException("File hỏng hoặc không phải PDF"),
            };
        }

        if (!document.CanCopy) // BR02
        {
            await document.DisposeAsync();
            throw new ConvertException("Cấm sao chép, bấm ổ khoá để nhập mật khẩu chủ sở hữu", isLocked: true);
        }

        return document;
    }

    /// <param name="from">Trang đầu, để trống là trang 1.</param>
    /// <param name="to">Trang cuối, để trống là trang cuối file.</param>
    /// <returns>File vừa tạo, hoặc thư mục nếu ra nhiều ảnh.</returns>
    public async Task<string> ConvertAsync(string source, string? password, string from, string to, ConvertOptions options, Action<string> progress, CancellationToken cancel)
    {
        var folder = options.Folder ?? Path.GetDirectoryName(source)!;
        var name = Path.GetFileNameWithoutExtension(source);
        if (options.Office is { } app)
        {
            progress($"Microsoft {app} đang chuyển…");
            return await OfficeAsync(app, source, folder, name);
        }

        await using var document = await OpenAsync(source, password);
        var (first, last) = ReadRange(from, to, document.Pages.Count);
        if (options.Extension == ".pdf") // PDF scan -> PDF: Flatten là biến ảnh thành chữ sửa được, còn lại là thêm lớp chữ ẩn đọc được
        {
            return options.Flatten
                ? await EditableAsync(document, first, last, options, folder, name, progress, cancel)
                : await SearchableAsync(document, first, last, options, folder, name, progress, cancel);
        }

        if (options.Extension is ".png" or ".jpg")
        {
            return await ImagesAsync(document, first, last, options, folder, name, progress, cancel);
        }

        var content = options.Extension == ".docx"
            ? await WordAsync(document, first, last, options.Ocr, progress, cancel)
            : await TextAsync(document, first, last, options.Extension, progress, cancel);
        cancel.ThrowIfCancellationRequested();
        return await WriteAsync(folder, name, options.Extension, content);
    }

    /// <summary>Đặt lớp chữ ẩn đọc được lên file scan (OCR), giữ nguyên hình trang; ghi ra một file PDF mới.</summary>
    private async Task<string> SearchableAsync(IPdfDocument document, int first, int last, ConvertOptions options, string folder, string name, Action<string> progress, CancellationToken cancel)
    {
        var language = options.Ocr ?? OcrLanguage.Vietnamese;
        var pages = Enumerable.Range(first, last - first + 1).ToList();
        var count = pages.Count;
        progress(count == 1 ? "Đang nhận dạng chữ…" : $"Đang nhận dạng chữ 0/{count}");
        var read = await OcrPages.ReadAsync(document, pages, ocr, language,
            n => MainThread.BeginInvokeOnMainThread(() => progress($"Đang nhận dạng chữ {n}/{count}")), cancel);
        var found = read.Where(p => p.Lines.Count > 0).ToList();
        if (found.Count == 0)
        {
            throw new ConvertException("Không thấy chữ nào để nhận dạng. File có thể không phải ảnh scan, ảnh quá mờ, hoặc là chữ viết tay.");
        }

        progress("Đang tạo file PDF…");
        await document.SetHiddenTextAsync(found, cancellationToken: cancel);
        cancel.ThrowIfCancellationRequested();
        CreateFolder(folder);
        var path = PdfExporter.FreePath(folder, $"{name} (đọc được)", ".pdf");
        var status = await document.SaveAsync(path);
        return status == PdfSaveStatus.Success ? path : throw new ConvertException($"Không ghi được file. {PdfExporter.Reason(status)}");
    }

    /// <summary>Biến trang ảnh scan thành chữ thật sửa được (OCR + xoá ảnh); ghi ra một file PDF mới. Mất con dấu, chữ ký; bố cục gần đúng.</summary>
    private async Task<string> EditableAsync(IPdfDocument document, int first, int last, ConvertOptions options, string folder, string name, Action<string> progress, CancellationToken cancel)
    {
        var language = options.Ocr ?? OcrLanguage.Vietnamese;
        var pages = Enumerable.Range(first, last - first + 1).ToList();
        var count = pages.Count;
        progress(count == 1 ? "Đang nhận dạng chữ…" : $"Đang nhận dạng chữ 0/{count}");
        var read = await OcrPages.ReadAsync(document, pages, ocr, language,
            n => MainThread.BeginInvokeOnMainThread(() => progress($"Đang nhận dạng chữ {n}/{count}")), cancel);
        var found = read.Where(p => p.Lines.Count > 0).ToList();
        if (found.Count == 0)
        {
            throw new ConvertException("Không thấy chữ nào để nhận dạng. File có thể không phải ảnh scan, ảnh quá mờ, hoặc là chữ viết tay.");
        }

        progress("Đang tạo file PDF…");
        await document.FlattenScanToTextAsync(found, cancellationToken: cancel);
        cancel.ThrowIfCancellationRequested();
        CreateFolder(folder);
        var path = PdfExporter.FreePath(folder, $"{name} (chữ sửa được)", ".pdf");
        var status = await document.SaveAsync(path);
        return status == PdfSaveStatus.Success ? path : throw new ConvertException($"Không ghi được file. {PdfExporter.Reason(status)}");
    }

    private static (int First, int Last) ReadRange(string from, string to, int count)
    {
        var (first, last) = (1, count);
        if ((from.Trim().Length > 0 && !int.TryParse(from, out first)) || (to.Trim().Length > 0 && !int.TryParse(to, out last)) || first < 1 || last > count || first > last)
        {
            throw new ConvertException($"Khoảng trang chưa đúng, file có {count} trang");
        }

        return (first - 1, last - 1);
    }

    private async Task<byte[]> WordAsync(IPdfDocument document, int first, int last, OcrLanguage? language, Action<string> progress, CancellationToken cancel)
    {
        // Đọc cả file dù chỉ lấy vài trang: lề, cỡ chữ thân bài và đầu trang, chân trang phải nhìn nhiều trang mới biết.
        var count = document.Pages.Count;
        var draft = await WordDraft.ReadAsync(document, n => progress($"Đang đọc trang {n}/{count}"), cancel,
            language is null ? null : ocr, language, s => MainThread.BeginInvokeOnMainThread(() => progress(s)));
        draft.Skipped.UnionWith(Enumerable.Range(0, count).Where(i => i < first || i > last));
        progress("Đang tạo file Word…");
        return await draft.ToDocxAsync();
    }

    private static async Task<byte[]> TextAsync(IPdfDocument document, int first, int last, string extension, Action<string> progress, CancellationToken cancel)
    {
        var texts = new List<PdfPageText>();
        for (var i = first; i <= last; i++)
        {
            cancel.ThrowIfCancellationRequested();
            progress($"Đang đọc trang {i - first + 1}/{last - first + 1}");
            texts.Add((await document.ReadTextAsync(i)).WithHidden());
        }

        if (texts.All(t => t.Lines.Count == 0))
        {
            throw new ConvertException("Không có chữ để lấy, có thể là file scan. Mở file rồi bấm Nhận dạng chữ ở thẻ Trang chủ");
        }

        return await Task.Run(() => PdfExporter.TextFile(texts, extension.TrimStart('.'), first + 1), cancel);
    }

    private static async Task<string> ImagesAsync(IPdfDocument document, int first, int last, ConvertOptions options, string folder, string name, Action<string> progress, CancellationToken cancel)
    {
        // Nhiều trang thì gom vào một thư mục riêng, kẻo chuyển cả loạt file thì ảnh nằm lẫn nhau.
        var single = first == last;
        var target = single ? folder : FreeFolder(folder, $"{name}_anh");
        var digits = document.Pages.Count.ToString().Length;
        var written = new List<string>();
        try
        {
            for (var i = first; i <= last; i++)
            {
                cancel.ThrowIfCancellationRequested();
                progress($"Đang xuất ảnh {i - first + 1}/{last - first + 1}");
                var bmp = await document.RenderAsync(i, (int)Math.Round(document.Pages[i].Width / 72 * options.Dpi), cancel)
                    ?? throw new ConvertException($"Trang {i + 1} bị hỏng, không vẽ được");
                var image = await Task.Run(() => ImageFiles.FromBmpAsync(bmp, options.Extension == ".jpg", options.Dpi), cancel);
                if (!single)
                {
                    CreateFolder(target);
                }

                written.Add(await WriteAsync(target, $"{name}_trang-{(i + 1).ToString().PadLeft(digits, '0')}", options.Extension, image));
            }

            return single ? written[0] : target;
        }
        catch
        {
            // Dở dang thì dọn đi, chỉ những gì vừa tạo.
            written.ForEach(Delete);
            if (!single && Directory.Exists(target) && !Directory.EnumerateFileSystemEntries(target).Any())
            {
                Directory.Delete(target);
            }

            throw;
        }
    }

    /// <summary>Ghép các ảnh theo thứ tự thành một file PDF, mỗi ảnh một trang; ảnh TIFF nhiều trang thì ra đủ các trang.</summary>
    /// <param name="reading">Bắt đầu đọc ảnh thứ mấy.</param>
    /// <returns>File vừa tạo, đặt tên theo ảnh đầu tiên.</returns>
    public async Task<string> PicturesToPdfAsync(IReadOnlyList<string> sources, ConvertOptions options, Action<int> reading, Action<string> progress, CancellationToken cancel)
    {
        var pictures = new List<PdfPicture>();
        for (var i = 0; i < sources.Count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            reading(i);
            pictures.AddRange(await Task.Run(() => ReadPicturesAsync(sources[i]), cancel));
        }

        var folder = options.Folder ?? Path.GetDirectoryName(sources[0])!;
        var name = Path.GetFileNameWithoutExtension(sources[0]);
        progress("Đang tạo file PDF…");
        await using var document = await engine.CreateAsync(Path.Combine(folder, name + ".pdf"), pictures);
        if (options.Ocr is { } language)
        {
            var count = document.Pages.Count;
            progress(count == 1 ? "Đang nhận dạng chữ…" : $"Đang nhận dạng chữ 0/{count}");
            var read = await OcrPages.ReadAsync(document, [.. Enumerable.Range(0, count)], ocr, language, n => MainThread.BeginInvokeOnMainThread(() => progress($"Đang nhận dạng chữ {n}/{count}")), cancel);
            await document.SetHiddenTextAsync([.. read.Where(p => p.Lines.Count > 0)], cancellationToken: cancel);
        }

        cancel.ThrowIfCancellationRequested();
        CreateFolder(folder);
        var path = PdfExporter.FreePath(folder, name, ".pdf");
        var status = await document.SaveAsync(path);
        return status == PdfSaveStatus.Success ? path : throw new ConvertException($"Không ghi được file. {PdfExporter.Reason(status)}");
    }

    private static async Task<IReadOnlyList<PdfPicture>> ReadPicturesAsync(string path)
    {
        try
        {
            return await ImageFiles.LoadPagesAsync(path);
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or ArgumentException)
        {
            Log.Warning(ex, "Không đọc được ảnh");
            throw new ConvertException($"“{Path.GetFileName(path)}” hỏng hoặc máy không đọc được loại ảnh này");
        }
    }

    private static async Task<string> OfficeAsync(OfficeApp app, string source, string folder, string name)
    {
        // Ghi ra chỗ tạm trước: chuyển hỏng giữa chừng thì nơi lưu không có file dở.
        var temp = Path.Combine(Path.GetTempPath(), $"pdftricc-{Guid.NewGuid():N}.pdf");
        try
        {
            await OfficeToPdf.ConvertAsync(app, source, temp);
            return await WriteAsync(folder, name, ".pdf", await File.ReadAllBytesAsync(temp));
        }
        catch (OfficeException ex)
        {
            Log.Warning(ex, "Không chuyển được {App} ra PDF", app);
            throw new ConvertException(ex.Message);
        }
        finally
        {
            Delete(temp);
        }
    }

    private static async Task<string> WriteAsync(string folder, string name, string extension, byte[] content)
    {
        CreateFolder(folder);
        var path = PdfExporter.FreePath(folder, name, extension);
        var status = await PdfExporter.WriteAsync(path, content);
        if (status != PdfSaveStatus.Success)
        {
            Delete(path); // vừa chọn tên chưa có ai dùng, nên có gì ở đó cũng là file dở của mình
            throw new ConvertException($"Không ghi được file. {PdfExporter.Reason(status)}");
        }

        return path;
    }

    private static void CreateFolder(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warning(ex, "Không tạo được thư mục xuất");
            throw new ConvertException("Không ghi được vào thư mục xuất. Hãy chọn nơi khác.");
        }
    }

    internal static string FreeFolder(string folder, string name)
    {
        var path = Path.Combine(folder, name);
        for (var i = 2; Path.Exists(path); i++)
        {
            path = Path.Combine(folder, $"{name} ({i})");
        }

        return path;
    }

    private static void Delete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warning(ex, "Không xoá được file dở");
        }
    }
}
#endif
