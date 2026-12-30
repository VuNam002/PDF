using System.Text.Json;
using PdfTricc.Application.Common.Interfaces;
using PdfTricc.Application.Common.Models;
using PdfTricc.Application.Common.Ocr;
using PdfTricc.Features.AiChat.Pages;
using PdfTricc.Features.AiChat.Services;
using PdfTricc.Features.Conversion.Services;
using PdfTricc.Features.Editor.Services;
using PdfTricc.Features.Home.Services;

namespace PdfTricc.Features.Editor.Pages;

/// <summary>Công cụ của trợ lý AI trên file và trên hình: ghép, tách, nén, xuất, đổi loại file, chèn hình, bảng, liên kết, căn đoạn. File mới không bao giờ đè lên file có sẵn.</summary>
public sealed partial class EditorPageViewModel
{
    private const string PathHelp = "Đường dẫn đầy đủ, hoặc chỉ tên file nếu là file người dùng đính kèm hay nằm cùng thư mục với file đang mở";
    private const string PathsHelp = PathHelp + ". Nhiều file thì cách nhau bằng dấu |";
    private static readonly string[] PictureTypes = [".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff", ".webp"];

    private IReadOnlyList<ChatToolDef> BuildFileTools() =>
    [
        // ---- File ----
        Define("list_files", "Xem tên các file PDF, Word, Excel, PowerPoint, ảnh trong một thư mục. Dùng khi chưa biết đúng tên file.", false, a => "Xem file trong thư mục " + FolderName(a), ListFilesAsync,
            ("folder", "string", "current (thư mục của file đang mở, mặc định), downloads, desktop hoặc documents")),
        Define("open_file", "Mở một file PDF hoặc Word (.docx) khác ở tab mới. Khung chat ở tab này vẫn làm việc với file cũ.", true, a => "Mở file " + Shown(a, "path"), OpenFileToolAsync,
            ("path!", "string", PathHelp)) with { CheckAsync = (a, _) => CheckFiles(a, "path", ".pdf", ".docx") },
        Define("merge_files", "Ghép thêm các file PDF khác vào file đang mở.", true, a => $"Ghép {Shown(a, "paths")} vào " + (Whole(a, "before") is { } at ? $"trước trang {at}" : "cuối file"), MergeFilesToolAsync,
            ("paths!", "string", PathsHelp), ("before", "integer", "Đặt trước trang số mấy. Bỏ trống là cuối file")) with { CheckAsync = (a, _) => CheckFiles(a, "paths", ".pdf") },
        Define("split_file", "Tách file đang mở thành nhiều file, để trong một thư mục mới cạnh file này. File đang mở giữ nguyên.", true, a => Whole(a, "every") is { } n ? $"Tách file, cứ {n} trang một file" : $"Tách file, cắt trước trang {Said(a, "at")}", SplitToolAsync,
            ("every", "integer", "Cứ mấy trang thì thành một file"), ("at", "string", "Hoặc cắt trước các trang này, ví dụ \"5, 12\"")),
        Define("extract_pages", "Lưu một số trang ra một file PDF riêng, cạnh file đang mở. File đang mở giữ nguyên.", true, a => $"Lưu trang {Said(a, "pages")} ra file riêng", ExtractToolAsync, ("pages!", "string", PagesHelp)),
        Define("compress_file", "Tạo một bản nhẹ hơn của file đang mở. File đang mở giữ nguyên.", true, _ => "Tạo bản nhẹ hơn của file", CompressToolAsync,
            ("level", "string", "balanced (vừa, mặc định), smallest (nhỏ nhất, chỉ xem trên màn hình), print (in đẹp) hoặc lossless (giữ nguyên chất lượng ảnh)")),
        Define("export_file", "Xuất nội dung file đang mở ra Excel, file chữ hoặc ảnh, để cạnh file này. Ra Word thì dùng export_word.", true, a => $"Xuất ra {Said(a, "format")}" + OnPages(a), ExportToolAsync,
            ("format!", "string", "xlsx, txt, png hoặc jpg"), ("pages", "string", PagesHelp), ("dpi", "integer", "Độ nét của ảnh: 96, 150 (mặc định) hoặc 300")),
        Define("convert_files", "Đổi loại các file có sẵn trên máy: Word, Excel, PowerPoint, ảnh sang PDF; hoặc PDF sang loại khác. File gốc giữ nguyên, file mới nằm cạnh file gốc. Với file đang mở thì dùng export_file hoặc export_word.", true,
            a => $"Đổi {Shown(a, "paths")} sang {Said(a, "to")}", ConvertToolAsync,
            ("paths!", "string", PathsHelp), ("to!", "string", "pdf, docx, xlsx, txt, png, jpg, searchable_pdf (PDF scan thành PDF tìm và chép được chữ) hoặc editable_pdf (PDF scan thành PDF chữ sửa được, mất con dấu và chữ ký)"),
            ("merge", "boolean", "Chỉ cho ảnh sang PDF: true (mặc định) là gộp mọi ảnh thành một file, false là mỗi ảnh một file")) with { CheckAsync = (a, _) => CheckFiles(a, "paths") },

        // ---- Trên trang ----
        Define("insert_picture", "Chèn một hình từ máy vào trang.", true, a => $"Chèn hình {Shown(a, "path")} vào trang {Said(a, "page")}", InsertPictureToolAsync,
            ("path!", "string", PathHelp), ("page!", "integer", "Số trang"), ("x", "number", "Mép trái. Bỏ trống là giữa trang"), ("y", "number", "Mép trên. Bỏ trống là giữa trang"), ("width", "number", "Bề ngang, chiều cao tự theo tỷ lệ")) with { CheckAsync = (a, _) => CheckFiles(a, "path", PictureTypes) },
        Define("insert_table", "Kẻ một bảng trống. Công cụ trả về vị trí các cột, các hàng để gõ chữ vào ô bằng add_text.", true, a => $"Kẻ bảng {Said(a, "rows")} hàng, {Said(a, "columns")} cột ở trang {Said(a, "page")}", InsertTableToolAsync,
            ("page!", "integer", "Số trang"), ("rows!", "integer", "Số hàng"), ("columns!", "integer", "Số cột"), ("x!", "number", "Mép trái"), ("y!", "number", "Mép trên"), ("width!", "number", "Bề ngang"), ("height!", "number", "Chiều cao"), ("color", "string", ColorHelp + ", mặc định đen")),
        Define("draw_shape", "Vẽ khung chữ nhật, hình tròn, đường thẳng hoặc mũi tên.", true, a => $"Vẽ hình ở trang {Said(a, "page")}", DrawShapeToolAsync,
            ("page!", "integer", "Số trang"), ("shape!", "string", "rectangle, ellipse, line hoặc arrow"), ("x1!", "number", "Ngang, điểm đầu hoặc góc trên trái"), ("y1!", "number", "Dọc, điểm đầu"), ("x2!", "number", "Ngang, điểm cuối (đầu mũi tên) hoặc góc dưới phải"), ("y2!", "number", "Dọc, điểm cuối"),
            ("color", "string", ColorHelp + ", mặc định đỏ"), ("line_width", "number", "Độ dày nét, mặc định 1.5")),
        Define("page_border", "Đặt viền quanh trang, hoặc bỏ viền đã đặt.", true, a => Flag(a, "remove") == true ? "Bỏ viền trang" : "Đặt viền trang" + OnPages(a), PageBorderToolAsync,
            ("pages", "string", PagesHelp), ("color", "string", ColorHelp + ", mặc định đen"), ("line_width", "number", "Độ dày nét, mặc định 1"), ("margin", "number", "Cách mép giấy, mặc định 14 điểm (0,5 cm)"), ("double", "boolean", "Viền đôi"), ("remove", "boolean", "true là bỏ viền")),
        Define("add_link", "Gắn địa chỉ web hoặc email lên một đoạn chữ.", true, a => $"Gắn liên kết {Said(a, "address")} vào \"{Said(a, "find")}\"" + OnPages(a), AddLinkToolAsync,
            ("find!", "string", "Đoạn chữ cần gắn"), ("address!", "string", "Địa chỉ web hoặc email"), ("pages", "string", PagesHelp)),
        Define("format_paragraph", "Căn lề, giãn dòng, thêm hoặc bỏ dấu đầu dòng cho đoạn chứa một đoạn chữ. Chỉ với chữ thật, không với ảnh scan.", true, a => $"Căn chỉnh đoạn chứa \"{Said(a, "find")}\" ở trang {Said(a, "page")}", FormatParagraphToolAsync,
            ("page!", "integer", "Số trang"), ("find!", "string", "Chữ có trong đoạn"), ("align", "string", "left, center, right hoặc justify"), ("spacing", "number", "Giãn dòng, ví dụ 1, 1.15, 1.5, 2"), ("list", "string", "none, bullet hoặc number")),
        Define("page_items", "Xem các hình, nét vẽ và dòng chữ trên một trang, kèm số thứ tự để dùng với delete_items, move_item. Sửa xong thì số đổi, phải xem lại.", false, a => $"Xem các hình ở trang {Said(a, "page")}", PageItemsAsync, ("page!", "integer", "Số trang")),
        Define("delete_items", "Xoá hình, nét vẽ hoặc dòng chữ trên trang, theo số lấy từ page_items.", true, a => $"Xoá mục {Said(a, "items")} ở trang {Said(a, "page")}", DeleteItemsToolAsync, ("page!", "integer", "Số trang"), ("items!", "string", "Các số, ví dụ \"1, 3-5\"")),
        Define("move_item", "Dời hoặc đổi cỡ một hình, theo số lấy từ page_items.", true, a => $"Dời mục {Said(a, "item")} ở trang {Said(a, "page")}", MoveItemToolAsync,
            ("page!", "integer", "Số trang"), ("item!", "integer", "Số của mục"), ("x!", "number", "Mép trái mới"), ("y!", "number", "Mép trên mới"), ("width", "number", "Bề ngang mới, chiều cao tự theo tỷ lệ")),
    ];

    // ---- Đường dẫn ----

    private string HomeFolder => (_word is null ? CurrentPath : _word.CurrentPath) is { } path && Path.GetDirectoryName(path) is { Length: > 0 } folder ? folder : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

    private string PathOf(string text)
    {
        string path;
        try
        {
            text = text.Trim().Trim('"');
            path = Path.GetFullPath(_chat?.PathOfAttached(text) ?? text, HomeFolder);
        }
        catch (ArgumentException)
        {
            throw new ToolProblem($"Đường dẫn chưa đúng: {text}");
        }

        return path.StartsWith(@"\\", StringComparison.Ordinal) && !string.Equals(Path.GetPathRoot(path), Path.GetPathRoot(HomeFolder), StringComparison.OrdinalIgnoreCase)
            ? throw new ToolProblem("Không lấy file từ máy khác trong mạng. Nhờ người dùng tự mở file đó.") : path;
    }

    private IReadOnlyList<string> PathsOf(JsonElement a, string name) => Str(a, name).Split(['|', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) is { Length: > 0 } parts
        ? [.. parts.Select(PathOf).Distinct(StringComparer.OrdinalIgnoreCase)] : throw new ToolProblem("Thiếu đường dẫn file.");

    /// <summary>Đường dẫn thật để người dùng thấy đúng file nào trước khi cho phép.</summary>
    private string Shown(JsonElement a, string name)
    {
        try
        {
            return string.Join(", ", PathsOf(a, name).Select(p => $"“{p}”"));
        }
        catch (ToolProblem)
        {
            return $"“{Str(a, name)}”";
        }
    }

    private Task<string?> CheckFiles(JsonElement a, string name, params string[] types)
    {
        var paths = PathsOf(a, name);
        return Task.FromResult(
            paths.FirstOrDefault(p => !File.Exists(p)) is { } missing ? $"Không có file {missing}. Xem đúng tên bằng list_files, hoặc hỏi người dùng đường dẫn."
            : types.Length > 0 && paths.FirstOrDefault(p => !types.Contains(Path.GetExtension(p), StringComparer.OrdinalIgnoreCase)) is { } wrong ? $"{wrong} không đúng loại file. Công cụ này cần: {string.Join(", ", types)}."
            : null);
    }

    private static string FolderName(JsonElement a) => Str(a, "folder") switch { "downloads" => "Downloads", "desktop" => "Desktop", "documents" => "Documents", _ => "của file đang mở" };

    private Task<string> ListFilesAsync(JsonElement a, CancellationToken cancel)
    {
        var folder = Str(a, "folder") switch
        {
            "downloads" => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
            "desktop" => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            "documents" => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "" or "current" => HomeFolder,
            _ => throw new ToolProblem("Chỉ xem được current, downloads, desktop, documents. File ở chỗ khác thì hỏi người dùng đường dẫn đầy đủ."),
        };
        return Task.Run(() =>
        {
            if (!Directory.Exists(folder))
            {
                return $"Không có thư mục {folder}.";
            }

            var files = new DirectoryInfo(folder).EnumerateFiles().Where(f => f.Extension.Equals(".pdf", StringComparison.OrdinalIgnoreCase) || PictureTypes.Contains(f.Extension, StringComparer.OrdinalIgnoreCase) || OfficeFor(f.Extension) is not null)
                .Where(f => !f.Name.StartsWith("~$", StringComparison.Ordinal)).OrderByDescending(f => f.LastWriteTime).ToList();
            return files.Count == 0 ? $"Thư mục {folder} không có file nào dùng được."
                : $"Thư mục {folder}, {files.Count} file, mới nhất trước:\n" + string.Join("\n", files.Take(100).Select(f => $"{f.Name} ({SizeText(f.Length)})")) + (files.Count > 100 ? "\n…" : string.Empty);
        }, cancel);
    }

    // ---- File ----

    private async Task<string> OpenFileToolAsync(JsonElement a, CancellationToken cancel)
    {
        var path = PathOf(Str(a, "path"));
        return await tabs.OpenFilesAsync([path]) ? $"Đã mở {Path.GetFileName(path)} ở tab riêng. Muốn làm việc với file đó thì người dùng mở khung chat ở tab của nó." : throw new ToolProblem("Không mở được file đó.");
    }

    private Task<string> MergeFilesToolAsync(JsonElement a, CancellationToken cancel) => EditByToolAsync(async document =>
    {
        var before = document.Pages.Count;
        if (Whole(a, "before") is { } at && (at < 1 || at > before + 1))
        {
            throw new ToolProblem($"Chỗ đặt phải từ 1 đến {before + 1}.");
        }

        InsertAt = Whole(a, "before") is { } place && place <= before ? place - 1 : null;
        try
        {
            await InsertFilesAsync(PathsOf(a, "paths"));
        }
        finally
        {
            InsertAt = null;
        }

        var added = document.Pages.Count - before;
        return added == 0 ? "Chưa ghép được file nào." : $"Đã ghép thêm {added} trang, file giờ có {document.Pages.Count} trang. Mỗi file ghép vào là một bước hoàn tác. Chưa lưu.";
    });

    /// <summary>Chạy một việc lấy nội dung ra file khác, theo đúng điều kiện của các nút xuất.</summary>
    private async Task<string> ExportByToolAsync(Func<IPdfDocument, Task<string>> export)
    {
        if (!await licenseDialog.AllowAsync())
        {
            throw new ToolProblem(licenseDialog.Summary + ".");
        }

        return Document is { CanCopy: false } ? throw new ToolProblem("File này cấm sao chép nội dung. Người dùng phải nhập mật khẩu chủ sở hữu trước.") : await WorkByToolAsync(export);
    }

    /// <summary>Bấm thẻ file trong khung chat: PDF mở ở tab mới, loại khác mở bằng phần mềm của máy.</summary>
    private async Task OpenChatOutputAsync(string path)
    {
        if (!File.Exists(path))
        {
            Toast.Warning("Không tìm thấy file", "File đã bị xoá, đổi tên hoặc chuyển chỗ.");
        }
        else if (Path.GetExtension(path).ToLowerInvariant() is ".pdf" or ".docx")
        {
            await tabs.OpenFilesAsync([path]);
        }
        else
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                Log.Warning(ex, "Không mở được file trợ lý AI xuất ra");
                Toast.Warning("Không mở được file", "Máy chưa có phần mềm mở loại file này. Bấm hình thư mục để xem file.");
            }
        }
    }

    private static string WrittenFile(PdfSaveStatus status, string done, string path)
    {
        var said = Written(status, done);
        ChatOutputs.Add(path);
        return said;
    }

    private static string Written(PdfSaveStatus status, string done) => status == PdfSaveStatus.Success ? done : throw new ToolProblem("Không ghi được file. " + PdfExporter.Reason(status));

    private Task<string> SplitToolAsync(JsonElement a, CancellationToken cancel) => ExportByToolAsync(async document =>
    {
        var count = document.Pages.Count;
        IReadOnlyList<int> cuts = Whole(a, "every") is { } every ? every > 0 ? EvenCuts(count, every) : throw new ToolProblem("Số trang mỗi file phải từ 1.")
            : [.. (PageList.Parse(Str(a, "at"), count) ?? throw new ToolProblem($"Chỗ cắt chưa đúng. File có {count} trang.")).Where(p => p > 0)];
        if (cuts.Count == 0)
        {
            throw new ToolProblem("Cắt như vậy thì vẫn chỉ có một file. Cần every nhỏ hơn số trang, hoặc at.");
        }

        int[] edges = [0, .. cuts, count];
        var folder = FileConverter.FreeFolder(HomeFolder, Path.GetFileNameWithoutExtension(FileName) + "_tach");
        CreateFolder(folder);
        var (status, _) = await exporter.SplitAsync(document, FileName, [.. edges.Zip(edges.Skip(1), (from, to) => (from, to - from))], folder);
        ChatOutputs.AddFolder(folder);
        return Written(status, $"Đã tách thành {cuts.Count + 1} file trong thư mục {folder}");
    });

    private static void CreateFolder(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ToolProblem("Không ghi được vào thư mục của file này.");
        }
    }

    private Task<string> ExtractToolAsync(JsonElement a, CancellationToken cancel) => ExportByToolAsync(async document =>
    {
        var pages = NeededPages(a, document.Pages.Count);
        var name = pages.Count == 1 ? $"trang-{pages[0] + 1}" : $"trang-{pages[0] + 1}-{pages[^1] + 1}";
        var path = PdfExporter.FreePath(HomeFolder, $"{Path.GetFileNameWithoutExtension(FileName)}_{name}", ".pdf");
        var status = await document.ExportPagesAsync([(path, pages)]);
        exporter.Report(status, $"Đã lưu {pages.Count} trang ra file riêng", path);
        return WrittenFile(status, $"Đã lưu {pages.Count} trang ra {path}", path);
    });

    private Task<string> CompressToolAsync(JsonElement a, CancellationToken cancel) => ExportByToolAsync(async document =>
    {
        if (!document.CanChangeProtection)
        {
            throw new ToolProblem("File đang được bảo vệ. Người dùng phải nhập mật khẩu chủ sở hữu trước.");
        }

        if (!await AllowPlainCopyAsync(document))
        {
            return "Người dùng thôi không làm.";
        }

        var level = Str(a, "level") switch { "smallest" => PdfCompression.Smallest, "print" => PdfCompression.Print, "lossless" => PdfCompression.Lossless, _ => PdfCompression.Balanced };
        var result = await document.CompressAsync(level, Jpeg, null, cancel);
        cancel.ThrowIfCancellationRequested();
        if (!result.IsWorthwhile)
        {
            return "File đã gọn sẵn, không giảm thêm được đáng kể nên không tạo file mới.";
        }

        var path = PdfExporter.FreePath(HomeFolder, Path.GetFileNameWithoutExtension(FileName) + "_nhe", ".pdf");
        var status = await engine.WriteAsync(path, result.Content);
        exporter.Report(status, "Đã lưu bản nhẹ hơn", path);
        return WrittenFile(status, $"Từ {SizeText(result.Before)} còn {SizeText(result.Content.Length)}. File mới: {path}", path);
    });

    private Task<string> ExportToolAsync(JsonElement a, CancellationToken cancel) => ExportByToolAsync(async document =>
    {
        var (format, pages, name) = (Str(a, "format").Trim().TrimStart('.').ToLowerInvariant(), PagesOf(a, document.Pages.Count), Path.GetFileNameWithoutExtension(FileName));
        if (format is "png" or "jpg")
        {
            var folder = pages.Count == 1 ? HomeFolder : FileConverter.FreeFolder(HomeFolder, name + "_anh");
            CreateFolder(folder);
            var (saved, first) = await exporter.ExportImagesAsync(document, FileName, pages, format == "jpg", Math.Clamp(Whole(a, "dpi") ?? 150, 50, 400), folder, cancel);
            if (pages.Count > 1)
            {
                ChatOutputs.AddFolder(folder);
            }
            else if (saved == PdfSaveStatus.Success)
            {
                ChatOutputs.Add(first);
            }

            return Written(saved, $"Đã xuất {pages.Count} ảnh: {(pages.Count == 1 ? first : folder)}");
        }

        if (format is not ("xlsx" or "txt"))
        {
            throw new ToolProblem("Loại file phải là xlsx, txt, png hoặc jpg.");
        }

        var texts = new List<PdfPageText>();
        foreach (var page in pages)
        {
            cancel.ThrowIfCancellationRequested();
            texts.Add((await document.ReadTextAsync(page)).WithHidden());
        }

        if (texts.All(t => t.Lines.Count == 0))
        {
            throw new ToolProblem("Các trang này chỉ có ảnh. Chạy ocr_scan trước rồi xuất lại.");
        }

        var path = PdfExporter.FreePath(HomeFolder, name, "." + format);
        var status = await PdfExporter.WriteAsync(path, await Task.Run(() => PdfExporter.TextFile(texts, format, pages[0] + 1), cancel));
        exporter.Report(status, "Đã xuất chữ", path);
        return WrittenFile(status, $"Đã xuất: {path}", path);
    });

    private static OfficeApp? OfficeFor(string extension) => extension.ToLowerInvariant() switch
    {
        ".docx" or ".doc" or ".docm" or ".rtf" => OfficeApp.Word,
        ".xlsx" or ".xls" or ".xlsm" or ".xlsb" => OfficeApp.Excel,
        ".pptx" or ".ppt" or ".pptm" or ".ppsx" => OfficeApp.PowerPoint,
        _ => null,
    };

    private async Task<string> ConvertToolAsync(JsonElement a, CancellationToken cancel)
    {
        var (paths, to) = (PathsOf(a, "paths"), Str(a, "to").Trim().TrimStart('.').ToLowerInvariant());
        if (to is not ("pdf" or "docx" or "xlsx" or "txt" or "png" or "jpg" or "searchable_pdf" or "editable_pdf"))
        {
            throw new ToolProblem("Loại cần đổi sang phải là pdf, docx, xlsx, txt, png, jpg, searchable_pdf hoặc editable_pdf.");
        }

        if (!await licenseDialog.AllowAsync())
        {
            throw new ToolProblem(licenseDialog.Summary + ".");
        }

        if (IsBusy)
        {
            throw new ToolProblem("Phần mềm đang bận việc khác. Chờ xong rồi làm lại.");
        }

        IsBusy = true;
        try
        {
            var (converter, done, failed) = (services.GetRequiredService<FileConverter>(), new List<string>(), new List<string>());
            var extension = to.EndsWith("pdf", StringComparison.Ordinal) ? ".pdf" : "." + to;
            var read = to is "pdf" or "docx" or "searchable_pdf" or "editable_pdf" ? OcrLanguage.Vietnamese : (OcrLanguage?)null;
            var options = new ConvertOptions(null, extension, 150, null, read, Flatten: to == "editable_pdf");
            var pictures = to == "pdf" ? paths.Where(p => PictureTypes.Contains(Path.GetExtension(p), StringComparer.OrdinalIgnoreCase)).ToList() : [];
            var together = pictures.Count > 1 && Flag(a, "merge") != false;
            if (together)
            {
                await TryAsync($"{pictures.Count} ảnh", () => converter.PicturesToPdfAsync(pictures, options, _ => { }, _ => { }, cancel));
            }

            foreach (var path in paths.Where(p => !together || !pictures.Contains(p)))
            {
                cancel.ThrowIfCancellationRequested();
                await TryAsync(Path.GetFileName(path), () => ConvertOneAsync(path));
            }

            return (done.Count > 0 ? "Đã tạo:\n" + string.Join("\n", done) : "Chưa đổi được file nào.") + (failed.Count > 0 ? "\nKhông làm được:\n" + string.Join("\n", failed) : string.Empty);

            Task<string> ConvertOneAsync(string path)
            {
                var type = Path.GetExtension(path).ToLowerInvariant();
                return (type == ".pdf", to) switch
                {
                    (true, "pdf") => throw new ConvertException("Đã là PDF rồi"),
                    (true, _) => converter.ConvertAsync(path, null, string.Empty, string.Empty, options, _ => { }, cancel),
                    (false, "pdf") when pictures.Contains(path) => converter.PicturesToPdfAsync([path], options, _ => { }, _ => { }, cancel),
                    (false, "pdf") when OfficeFor(type) is { } app => converter.ConvertAsync(path, null, string.Empty, string.Empty, options with { Office = app }, _ => { }, cancel),
                    _ => throw new ConvertException($"Không đổi được {type} sang {to}; muốn vậy thì đổi sang PDF trước"),
                };
            }

            async Task TryAsync(string what, Func<Task<string>> convert)
            {
                try
                {
                    var made = await convert();
                    done.Add($"{what} → {made}");
                    ChatOutputs.Add(made);
                    if (extension == ".pdf")
                    {
                        recent.Add(made); // mở lại được từ trang chủ
                    }
                }
                catch (ConvertException ex)
                {
                    failed.Add($"{what}: " + (ex.IsLocked ? "file có mật khẩu hoặc cấm sao chép, người dùng phải đổi ở màn chuyển đổi trên trang chủ" : ex.Message));
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Log.Error(ex, "Trợ lý AI không đổi được loại file");
                    failed.Add($"{what}: lỗi khi đổi");
                }
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    // ---- Trên trang ----

    private static PdfRect AreaOf(JsonElement a, PdfPageSize size) =>
        (Num(a, "x"), Num(a, "y"), Num(a, "width"), Num(a, "height")) is ({ } x and >= 0, { } y and >= 0, > 0 and var width, > 0 and var height) && x + width <= size.Width + 1 && y + height <= size.Height + 1
            ? new PdfRect(x, y, width, height) : throw new ToolProblem(FormattableString.Invariant($"Vùng đó nằm ngoài trang. Trang rộng {size.Width:0}, cao {size.Height:0}."));

    private static ToolProblem Unsafe() => new("Trang có nội dung mà phần mềm chưa ghi lại đúng được nên giữ nguyên.");

    private Task<string> InsertPictureToolAsync(JsonElement a, CancellationToken cancel) => EditByToolAsync(async document =>
    {
        var page = PageOf(a, document.Pages.Count);
        PdfPicture picture;
        try
        {
            picture = await ImageFiles.LoadAsync(PathOf(Str(a, "path")));
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or ArgumentException or IOException or UnauthorizedAccessException)
        {
            Log.Warning(ex, "Trợ lý AI không đọc được ảnh");
            throw new ToolProblem("Ảnh hỏng hoặc máy không đọc được loại ảnh này.");
        }

        var (size, own) = (document.Pages[page], picture.Bounds);
        var scale = Num(a, "width") is > 0 and var wide ? wide / own.Width : Math.Min(1, Math.Min(size.Width * 0.7 / own.Width, size.Height * 0.7 / own.Height));
        var (width, height) = (own.Width * scale, own.Height * scale);
        var at = new PdfRect(Num(a, "x") ?? (size.Width - width) / 2, Num(a, "y") ?? (size.Height - height) / 2, width, height).FitInside(size);
        if (await document.PasteAsync([page], await document.CopyPictureAsync(page, picture), at) is null)
        {
            throw Unsafe();
        }

        Edited(document, page);
        return FormattableString.Invariant($"Đã chèn hình vào trang {page + 1}, ở {at.X:0}, {at.Y:0}, rộng {at.Width:0}, cao {at.Height:0}. Chưa lưu.");
    });

    private Task<string> DrawByToolAsync(JsonElement a, Func<PdfPageSize, PdfShape> shape, string done) => EditByToolAsync(async document =>
    {
        var page = PageOf(a, document.Pages.Count);
        if (!await document.AddShapesAsync(page, [shape(document.Pages[page])]))
        {
            throw Unsafe();
        }

        Edited(document, page);
        return done + " Chưa lưu.";
    });

    private Task<string> InsertTableToolAsync(JsonElement a, CancellationToken cancel)
    {
        if ((Whole(a, "rows"), Whole(a, "columns")) is not (>= 1 and <= 100 and var rows, >= 1 and <= 50 and var columns))
        {
            throw new ToolProblem("Số hàng từ 1 đến 100, số cột từ 1 đến 50.");
        }

        var (x, y, width, height) = (Num(a, "x") ?? 0, Num(a, "y") ?? 0, Num(a, "width") ?? 0, Num(a, "height") ?? 0);
        string Edges(double from, double length, int parts) => string.Join(", ", Enumerable.Range(0, parts).Select(i => FormattableString.Invariant($"{from + length * i / parts:0}")));
        return DrawByToolAsync(a, size => PdfShape.Box(PdfShapeKind.Table, AreaOf(a, size)) with { Rows = rows, Columns = columns, Stroke = ColorOf(a) ?? 0, Width = 0.75 },
            $"Đã kẻ bảng. Mép trái các cột: {Edges(x, width, columns)}. Mép trên các hàng: {Edges(y, height, rows)}. Gõ chữ thì cách mép ô khoảng 3 điểm.");
    }

    private Task<string> DrawShapeToolAsync(JsonElement a, CancellationToken cancel) => DrawByToolAsync(a, size =>
    {
        PdfShapeKind kind = Str(a, "shape") switch { "rectangle" => PdfShapeKind.Rectangle, "ellipse" => PdfShapeKind.Ellipse, "line" => PdfShapeKind.Line, "arrow" => PdfShapeKind.Arrow, _ => throw new ToolProblem("Hình phải là rectangle, ellipse, line hoặc arrow.") };
        if ((Num(a, "x1"), Num(a, "y1"), Num(a, "x2"), Num(a, "y2")) is not ({ } x1, { } y1, { } x2, { } y2) || Math.Min(Math.Min(x1, y1), Math.Min(x2, y2)) < 0 || Math.Max(x1, x2) > size.Width || Math.Max(y1, y2) > size.Height)
        {
            throw new ToolProblem(FormattableString.Invariant($"Hình nằm ngoài trang. Trang rộng {size.Width:0}, cao {size.Height:0}."));
        }

        return new PdfShape(kind, [new PdfPoint(x1, y1), new PdfPoint(x2, y2)]) { Stroke = ColorOf(a) ?? 0xFF0000, Width = Math.Clamp(Num(a, "line_width") ?? 1.5, 0.25, 20) };
    }, "Đã vẽ.");

    private Task<string> PageBorderToolAsync(JsonElement a, CancellationToken cancel)
    {
        if (Flag(a, "remove") == true)
        {
            return MarkByToolAsync(PdfMarkKind.Border, null, (_, _) => null);
        }

        var (color, line, margin, twice) = (ColorOf(a) ?? 0, Math.Clamp(Num(a, "line_width") ?? 1, 0.25, 10), Math.Clamp(Num(a, "margin") ?? 14, 0, 100), Flag(a, "double") == true);
        return MarkByToolAsync(PdfMarkKind.Border, PagesOf(a, PageCount), (_, size) => Frame(size, margin, color, line, twice));
    }

    private Task<string> AddLinkToolAsync(JsonElement a, CancellationToken cancel) => EditByToolAsync(async document =>
    {
        var (find, named) = (Str(a, "find"), Str(a, "pages").Length > 0);
        var address = ToAddress(Str(a, "address").Trim()) ?? throw new ToolProblem("Địa chỉ chưa đúng. Cần địa chỉ web như https://example.com, hoặc email.");
        var spots = await LocateAsync(document, find, PagesOf(a, document.Pages.Count), named, cancel);
        if (spots.Count == 0)
        {
            return NotFound(find, named);
        }

        var (done, skipped) = (0, new List<int>());
        foreach (var group in spots.GroupBy(s => s.Page))
        {
            if (await document.AddLinkAsync(group.Key, [.. group.Select(s => s.Box)], address, [.. group.Select(s => LineAt(s.Box, UnderlineAt(s.Box), 0x0563C1))]))
            {
                done += group.Count();
            }
            else
            {
                skipped.Add(group.Key + 1);
            }
        }

        if (done > 0)
        {
            Edited(document, spots[0].Page);
        }

        return $"Đã gắn liên kết vào {done} chỗ." + (skipped.Count > 0 ? $" Trang {string.Join(", ", skipped)} được giữ nguyên vì chưa ghi lại đúng được." : string.Empty) + " Chưa lưu.";
    });

    private Task<string> FormatParagraphToolAsync(JsonElement a, CancellationToken cancel) => EditByToolAsync(async document =>
    {
        var page = PageOf(a, document.Pages.Count);
        PdfAlign? align = Str(a, "align") switch { "" => null, "left" => PdfAlign.Left, "center" => PdfAlign.Center, "right" => PdfAlign.Right, "justify" => PdfAlign.Justify, _ => throw new ToolProblem("align phải là left, center, right hoặc justify.") };
        PdfList? list = Str(a, "list") switch { "" => null, "none" => PdfList.None, "bullet" => PdfList.Bullet, "number" => PdfList.Number, _ => throw new ToolProblem("list phải là none, bullet hoặc number.") };
        var change = new PdfParagraphFormat(align, Num(a, "spacing") is { } spacing ? Math.Clamp(spacing, 0.8, 4) : null, list);
        if (change == NoParagraph)
        {
            throw new ToolProblem("Cần ít nhất một trong align, spacing, list.");
        }

        var spots = (await LocateAsync(document, Str(a, "find"), [page], true, cancel)).Where(s => !s.IsPicture).ToList();
        var items = (await document.ReadItemsAsync(page)).Where(i => i.Kind == PdfItemKind.Text && spots.Exists(s => i.Bounds.Contains(s.Box.X + s.Box.Width / 2, s.Box.Y + s.Box.Height / 2))).ToList();
        if (items.Count == 0)
        {
            return $"Trang {page + 1} không có chữ thật nào chứa \"{Str(a, "find")}\" (chữ trong ảnh scan thì không căn lề được).";
        }

        var (before, result) = (document.Pages.Count, await document.FormatParagraphsAsync(page, items, change));
        if (result.Changed == 0)
        {
            throw new ToolProblem("Không đổi được đoạn: " + (result.Problem is { } problem ? Problem(new PdfTextResult(problem, result.Detail)) : null) + ".");
        }

        Edited(document, page);
        return "Đã căn chỉnh đoạn." + (document.Pages.Count > before ? " Trang hết chỗ nên phần cuối sang một trang mới ngay sau." : string.Empty) + " Chưa lưu.";
    });

    private async Task<string> PageItemsAsync(JsonElement a, CancellationToken cancel)
    {
        var document = Document ?? throw new ToolProblem("Chưa có file PDF nào mở.");
        var page = PageOf(a, document.Pages.Count);
        var (items, lines) = (await document.ReadItemsAsync(page), (await document.ReadTextAsync(page)).Lines);
        return items.Count == 0 ? $"Trang {page + 1} không có mục nào chọn được (ảnh scan phủ cả trang không tính)."
            : FormattableString.Invariant($"Trang {page + 1}: rộng {document.Pages[page].Width:0}, cao {document.Pages[page].Height:0}. Mỗi mục: số. loại: x, y, rộng, cao\n")
            + string.Join("\n", items.Select((item, i) => (Item: item, Number: i + 1)).OrderBy(p => p.Item.Kind == PdfItemKind.Text).ThenBy(p => p.Number).Take(300).Select(p =>
                FormattableString.Invariant($"{p.Number}. {Kind(p.Item)}: {p.Item.Bounds.X:0}, {p.Item.Bounds.Y:0}, {p.Item.Bounds.Width:0}, {p.Item.Bounds.Height:0}")))
            + (items.Count > 300 ? "\n…" : string.Empty);

        string Kind(PdfPageItem item) => item.Kind switch
        {
            PdfItemKind.Image => "hình",
            PdfItemKind.Shape => "nét vẽ",
            _ => $"chữ \"{lines.FirstOrDefault(l => item.Bounds.Contains(l.X + l.Width / 2, l.Y + l.Height / 2))?.Text}\"",
        };
    }

    private Task<string> DeleteItemsToolAsync(JsonElement a, CancellationToken cancel) => EditByToolAsync(async document =>
    {
        var page = PageOf(a, document.Pages.Count);
        var items = await document.ReadItemsAsync(page);
        if (PageList.Parse(Str(a, "items"), items.Count) is not { Count: > 0 } chosen)
        {
            throw new ToolProblem($"Số chưa đúng. Trang có {items.Count} mục, xem lại bằng page_items.");
        }

        if (!await document.DeleteItemsAsync(page, [.. chosen.Select(i => items[i])]))
        {
            throw Unsafe();
        }

        Edited(document, page);
        return $"Đã xoá {chosen.Count} mục. Số của các mục còn lại đã đổi. Chưa lưu.";
    });

    private Task<string> MoveItemToolAsync(JsonElement a, CancellationToken cancel) => EditByToolAsync(async document =>
    {
        var (page, items) = (PageOf(a, document.Pages.Count), await document.ReadItemsAsync(PageOf(a, document.Pages.Count)));
        if (Whole(a, "item") is not { } number || number < 1 || number > items.Count)
        {
            throw new ToolProblem($"Số chưa đúng. Trang có {items.Count} mục, xem lại bằng page_items.");
        }

        var (item, from) = (items[number - 1], items[number - 1].Bounds);
        var scale = Num(a, "width") is > 0 and var width && from.Width > 0 ? width / from.Width : 1;
        var to = new PdfRect(Num(a, "x") ?? from.X, Num(a, "y") ?? from.Y, from.Width * scale, from.Height * scale).FitInside(document.Pages[page]);
        if (!await document.TransformItemsAsync(page, [item], from, to))
        {
            throw Unsafe();
        }

        Edited(document, page);
        return FormattableString.Invariant($"Đã dời tới {to.X:0}, {to.Y:0}, rộng {to.Width:0}, cao {to.Height:0}. Chưa lưu.");
    });
}
