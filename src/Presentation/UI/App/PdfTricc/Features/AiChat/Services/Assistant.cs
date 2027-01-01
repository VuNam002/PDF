using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using PdfTricc.Application.Common.Ai;
using PdfTricc.Application.Common.Models;
using PdfTricc.Features.AiChat.Pages;
using PdfTricc.Features.AiChat.Views;
using PdfTricc.Features.Conversion.Services;
using PdfTricc.Features.Home.Services;
using PdfTricc.Infrastructure.Ai.Bridge;
using PdfTricc.UI.Controls;
using PdfTricc.UI.Themes;

namespace PdfTricc.Features.AiChat.Services;

/// <summary>
/// Trợ lý AI của màn Word, trang chủ và màn chuyển đổi; mỗi khung chat một bộ. Màn PDF không có trợ lý.
/// Trong Word thì đọc, sửa tài liệu qua hàm assistant của editor.js; ở mọi nơi thì xem, mở và đổi loại file trên máy, không bao giờ đè lên file có sẵn.
/// </summary>
public sealed class Assistant(
    AppTabs tabs, IChatModelFactory chatModels, IMcpHost mcpHost, FileConverter converter, RecentFiles recent, LicenseDialog licenseDialog, ChatStore store, ChatFiles chatFiles, IServiceProvider services)
{
    private const string ParagraphHelp = "Số đoạn, lấy từ read_document";
    private const string PathHelp = "Đường dẫn đầy đủ, hoặc chỉ tên file nếu là file người dùng đính kèm hay nằm cùng thư mục với file đang mở";
    private const string PathsHelp = PathHelp + ". Nhiều file thì cách nhau bằng dấu |";
    private static readonly string[] PictureTypes = [".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff", ".webp"];
    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");

    private ChatViewModel? _chat;
    private WordPageViewModel? _word;
    private bool _isConverting;

    /// <summary>Khung chat ở trang chủ và màn chuyển đổi: hỏi đáp và làm việc với file trên máy.</summary>
    public ChatViewModel FileChat() => _chat ??= new ChatViewModel(chatModels, cancel => WithMcpAsync(BuildFileTools(), cancel), _ => Task.FromResult<string?>(null),
        ConfirmToolAsync, OpenAiSettings, store, chatFiles, () => null)
    {
        Placeholder = "Hỏi, hoặc nhờ đổi loại file…",
        OtherFiles = OpenPdfs,
        OpenOutputAsync = OpenChatOutputAsync,
    };

    /// <summary>Khung chat cho một tài liệu Word.</summary>
    public ChatViewModel WordChat(WordPageViewModel word)
    {
        _word = word;
        return _chat ??= new ChatViewModel(chatModels, cancel => WithMcpAsync(BuildWordTools(word), cancel), async _ => $"tên \"{word.FileName}\". {await word.AssistAsync("info", new JsonObject())}",
            ConfirmToolAsync, OpenAiSettings, store, chatFiles, () => word.CurrentPath)
        {
            IsWord = true,
            Placeholder = "Hỏi, hoặc nhờ viết, sửa tài liệu…",
            OtherFiles = OpenPdfs,
            OpenOutputAsync = OpenChatOutputAsync,
        };
    }

    /// <summary>Công cụ cho ứng dụng AI khác trên máy: vẫn hỏi người dùng trước khi làm.</summary>
    internal ToolSet ExternalToolSet()
    {
        var tools = BuildFileTools();
        return new ToolSet(ChatViewModel.Specs(tools), (call, cancel) => MainThread.InvokeOnMainThreadAsync(
            () => ChatViewModel.RunToolAsync(tools, call, ConfirmExternalAsync, null, cancel)));
    }

    private IReadOnlyList<OpenFile> OpenPdfs() => [.. tabs.Items.Select(tab => tab.Editor).OfType<EditorPageViewModel>().Where(editor => editor.HasDocument)
        .Select(editor => new OpenFile(editor.FileName.Length > 0 ? editor.FileName : "File mới chưa lưu", editor.CurrentPath, () => editor.Document))];

    private void OpenAiSettings() => new AiSettingsDialog(mcpHost, services.GetRequiredService<ExternalTools>()).ShowAsync().FireAndForget();

    private static Task<bool> ConfirmToolAsync(string what) =>
        ShadDialog.AllowAsync("Trợ lý AI muốn thao tác", what, (LucideIcons.Sparkles, ShadcnColors.AccentPurple));

    private static Task<bool> ConfirmExternalAsync(string what)
    {
#if WINDOWS
        // N_PDF thường đang nằm sau ứng dụng kia: đưa lên (hoặc nháy dưới taskbar) để người dùng thấy câu hỏi.
        (Microsoft.Maui.Controls.Application.Current?.Windows.FirstOrDefault()?.Handler?.PlatformView as Microsoft.UI.Xaml.Window)?.Activate();
#endif
        return ShadDialog.AllowAsync("Ứng dụng AI khác muốn thao tác", what, (LucideIcons.Bot, ShadcnColors.AccentPurple));
    }

    /// <summary>Gộp công cụ của phần mềm với công cụ từ các máy chủ MCP đã cấu hình (nếu nối được).</summary>
    private async Task<IReadOnlyList<ChatToolDef>> WithMcpAsync(IReadOnlyList<ChatToolDef> own, CancellationToken cancel)
    {
        var tools = new List<ChatToolDef>(own);
        try
        {
            foreach (var info in await mcpHost.ListToolsAsync(McpSettings.Load(), cancel))
            {
                var id = info.Id;
                tools.Add(new ChatToolDef
                {
                    Spec = info.Spec,
                    Mutates = !info.ReadOnly,
                    Describe = _ => $"Chạy công cụ MCP \"{id}\"",
                    RunAsync = (arguments, token) => mcpHost.CallAsync(id, arguments.GetRawText(), token),
                });
            }
        }
        catch (Exception error)
        {
            Log.Error(error, "Không nối được máy chủ MCP cho trợ lý AI");
        }

        return tools;
    }

    // ---- Word ----

    private IReadOnlyList<ChatToolDef> BuildWordTools(WordPageViewModel word) =>
    [
        Define("doc_info", "Xem thông tin tài liệu Word đang mở: số trang, số từ, khổ giấy, lề, đầu trang, chân trang, và phần chữ người dùng đang chọn.", false, _ => "Xem thông tin tài liệu", (_, _) => word.AssistAsync("info", new JsonObject())),
        Define("read_document", "Đọc tài liệu: từng đoạn kèm số thứ tự, đoạn nào là tiêu đề, đoạn nào nằm trong ô bảng. Tài liệu dài thì đọc tiếp bằng from.", false,
            a => Whole(a, "from") is { } start ? $"Đọc từ đoạn {start}" : "Đọc tài liệu", (a, _) => word.AssistAsync("read", Pick(a, "from", "to")),
            ("from", "integer", "Từ đoạn số mấy, mặc định 1"), ("to", "integer", "Tới đoạn số mấy")),
        Define("find_text", "Tìm một đoạn chữ, trả về số các đoạn có chữ đó.", false, a => $"Tìm \"{Said(a, "text")}\"", (a, _) => word.AssistAsync("find", Pick(a, "text")), ("text!", "string", "Chữ cần tìm")),
        Define("replace_text", "Thay chữ, giữ nguyên định dạng. Không ghi paragraph là thay mọi chỗ trong tài liệu. Để text rỗng là xoá chữ đó.", true,
            a => (Str(a, "text").Length == 0 ? $"Xoá \"{Said(a, "find")}\"" : $"Thay \"{Said(a, "find")}\" bằng \"{Str(a, "text")}\"") + (Whole(a, "paragraph") is { } n ? $" ở đoạn {n}" : ", mọi chỗ"), (a, _) => word.AssistAsync("replace", Pick(a, "find", "text", "exact", "paragraph")),
            ("find!", "string", "Chữ đang có, nằm trong một đoạn"), ("text!", "string", "Chữ mới"), ("paragraph", "integer", ParagraphHelp), ("exact", "boolean", "Phân biệt chữ hoa, thường; mặc định true")),
        Define("write_paragraph", "Viết lại toàn bộ chữ của một đoạn, giữ kiểu của đoạn.", true, a => $"Viết lại đoạn {Said(a, "paragraph")}: \"{Short(Str(a, "text"))}\"", (a, _) => word.AssistAsync("write", Pick(a, "paragraph", "text")),
            ("paragraph!", "integer", ParagraphHelp), ("text!", "string", "Chữ mới của đoạn")),
        Define("insert_content", "Viết thêm nội dung vào tài liệu: tiêu đề, đoạn văn, danh sách, bảng.", true,
            a => (Whole(a, "after") is { } n ? n == 0 ? "Viết thêm vào đầu tài liệu: " : $"Viết thêm sau đoạn {n}: " : "Viết thêm vào cuối tài liệu: ") + $"\"{Short(System.Text.RegularExpressions.Regex.Replace(Str(a, "html"), "<[^>]*>", " "))}\"", (a, _) => word.AssistAsync("insert", Pick(a, "after", "html")),
            ("html!", "string", "Nội dung dạng HTML đơn giản: h1, h2, h3, p, b, i, u, a, ul, ol, li, table, tr, td, br; căn lề bằng style text-align. Không có ảnh"), ("after", "integer", "Chèn sau đoạn số mấy; 0 là đầu tài liệu, bỏ trống là cuối")),
        Define("delete_paragraphs", "Xoá các đoạn.", true, a => $"Xoá đoạn {Said(a, "from")}" + (Whole(a, "to") is { } to ? $" tới {to}" : string.Empty), (a, _) => word.AssistAsync("remove", Pick(a, "from", "to")),
            ("from!", "integer", ParagraphHelp), ("to", "integer", "Tới đoạn số mấy; bỏ trống là một đoạn")),
        Define("format_text", "Định dạng chữ và đoạn. Ghi find thì chỉ đổi đúng đoạn chữ đó; chỉ ghi from, to thì đổi cả các đoạn ấy; không ghi gì là cả tài liệu.", true,
            a => "Định dạng " + (Str(a, "find") is { Length: > 0 } find ? $"\"{find}\"" : Whole(a, "from") is { } start ? $"đoạn {start}" + (Whole(a, "to") is { } to ? $" tới {to}" : string.Empty) : "cả tài liệu"),
            (a, _) => word.AssistAsync("format", Pick(a, "find", "from", "to", "bold", "italic", "underline", "font", "size", "color", "highlight", "style", "align", "line", "before", "after", "first", "list")),
            ("find", "string", "Đoạn chữ cần định dạng"), ("from", "integer", ParagraphHelp), ("to", "integer", ParagraphHelp), ("bold", "boolean", "Đậm"), ("italic", "boolean", "Nghiêng"), ("underline", "boolean", "Gạch chân"), ("font", "string", "Tên phông"), ("size", "number", "Cỡ chữ"),
            ("color", "string", "Màu chữ, dạng #RRGGBB"), ("highlight", "string", "Màu tô sáng, dạng #RRGGBB, hoặc none"), ("style", "string", "normal, heading1, heading2 hoặc heading3"), ("align", "string", "left, center, right hoặc justify"), ("line", "number", "Giãn dòng, ví dụ 1, 1.15, 1.5"),
            ("before", "number", "Khoảng cách trước đoạn, tính bằng pt"), ("after", "number", "Khoảng cách sau đoạn, tính bằng pt"), ("first", "number", "Thụt dòng đầu, tính bằng cm"), ("list", "string", "bullet, number hoặc none")),
        Define("page_setup", "Đổi khổ giấy, hướng, lề, số cột, đầu trang, chân trang, hình mờ. Chỉ ghi thứ cần đổi.", true, _ => "Đổi thiết lập trang", (a, _) => word.AssistAsync("page", Pick(a, "paper", "landscape", "top", "right", "bottom", "left", "columns", "header", "footer", "watermark")),
            ("paper", "string", "A4, A3, A5, B5, Letter hoặc Legal"), ("landscape", "boolean", "true là giấy ngang"), ("top", "number", "Lề trên, cm"), ("right", "number", "Lề phải, cm"), ("bottom", "number", "Lề dưới, cm"), ("left", "number", "Lề trái, cm"), ("columns", "integer", "1, 2 hoặc 3 cột"),
            ("header", "string", "Chữ đầu trang; rỗng là bỏ. {PAGE} là số trang, {PAGES} là tổng số trang"), ("footer", "string", "Chữ chân trang, ghi như header"), ("watermark", "string", "Chữ in mờ sau nội dung; rỗng là bỏ")),
        Define("table_of_contents", "Chèn mục lục tại con trỏ, hoặc cập nhật mục lục đang có. Cần có đoạn kiểu heading1, heading2, heading3.", true, _ => "Chèn hoặc cập nhật mục lục", (_, _) => word.AssistAsync("toc", new JsonObject())),
        Define("undo", "Hoàn tác một bước sửa gần nhất.", true, _ => "Hoàn tác một bước", (_, _) => word.AssistAsync("undo", new JsonObject())),
        Define("save_file", "Lưu tài liệu. App tự hỏi nơi lưu nếu là lần đầu.", true, _ => "Lưu tài liệu", async (_, _) =>
        {
            await word.SaveCommand.ExecuteAsync(null);
            return word.HasUnsavedChanges || word.CurrentPath is null ? throw new ToolProblem("Chưa lưu được, hoặc người dùng đã huỷ.") : $"Đã lưu {word.FileName}.";
        }),
        Define("export_pdf", "Mở hộp thoại xuất tài liệu này ra PDF để người dùng chọn chỗ lưu.", true, _ => "Xuất ra PDF", async (_, _) =>
        {
            await word.ExportPdfCommand.ExecuteAsync(null);
            return "Đã mở phần xuất PDF; phần mềm tự báo cho người dùng kết quả.";
        }),
        .. BuildFileTools(),
    ];

    private static string Short(string text) => text.Trim() is { Length: > 120 } t ? t[..120] + "…" : text.Trim();

    /// <summary>Các tham số AI có ghi, số và đúng sai đổi về đúng loại vì có mô hình ghi chúng trong ngoặc kép.</summary>
    private static JsonObject Pick(JsonElement a, params string[] names)
    {
        var picked = new JsonObject();
        foreach (var name in names.Where(n => a.TryGetProperty(n, out var v) && v.ValueKind != JsonValueKind.Null))
        {
            picked[name] = name switch
            {
                "text" or "find" or "html" or "font" or "color" or "highlight" or "style" or "align" or "list" or "paper" or "header" or "footer" or "watermark" => Str(a, name),
                "bold" or "italic" or "underline" or "exact" or "landscape" => Flag(a, name),
                _ => Num(a, name),
            };
        }

        return picked;
    }

    // ---- File trên máy ----

    private IReadOnlyList<ChatToolDef> BuildFileTools() =>
    [
        Define("list_files", "Xem tên các file PDF, Word, Excel, PowerPoint, ảnh trong một thư mục. Dùng khi chưa biết đúng tên file.", false, a => "Xem file trong thư mục " + FolderName(a), ListFilesAsync,
            ("folder", "string", "current (thư mục của file đang mở, mặc định), downloads, desktop hoặc documents")),
        Define("open_file", "Mở một file PDF hoặc Word (.docx) khác ở tab mới. Khung chat ở tab này vẫn làm việc với file cũ.", true, a => "Mở file " + Shown(a, "path"), OpenFileToolAsync,
            ("path!", "string", PathHelp)) with { CheckAsync = (a, _) => CheckFiles(a, "path", ".pdf", ".docx") },
        Define("convert_files", "Đổi loại các file có sẵn trên máy: Word, Excel, PowerPoint, ảnh sang PDF; hoặc PDF sang loại khác. File gốc giữ nguyên, file mới nằm cạnh file gốc.", true,
            a => $"Đổi {Shown(a, "paths")} sang {Said(a, "to")}", ConvertToolAsync,
            ("paths!", "string", PathsHelp), ("to!", "string", "pdf, docx, xlsx, txt, png, jpg, searchable_pdf (PDF scan thành PDF tìm và chép được chữ) hoặc editable_pdf (PDF scan thành PDF chữ sửa được, mất con dấu và chữ ký)"),
            ("merge", "boolean", "Chỉ cho ảnh sang PDF: true (mặc định) là gộp mọi ảnh thành một file, false là mỗi ảnh một file")) with { CheckAsync = (a, _) => CheckFiles(a, "paths") },
    ];

    private string HomeFolder => _word?.CurrentPath is { } path && Path.GetDirectoryName(path) is { Length: > 0 } folder ? folder : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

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

    private async Task<string> OpenFileToolAsync(JsonElement a, CancellationToken cancel)
    {
        var path = PathOf(Str(a, "path"));
        return await tabs.OpenFilesAsync([path]) ? $"Đã mở {Path.GetFileName(path)} ở tab riêng. Muốn làm việc với file đó thì người dùng mở khung chat ở tab của nó." : throw new ToolProblem("Không mở được file đó.");
    }

    /// <summary>Bấm thẻ file trong khung chat: PDF mở ở tab mới, loại khác mở bằng phần mềm của máy.</summary>
    private async Task OpenChatOutputAsync(string path)
    {
        if (!File.Exists(path))
        {
            Toaster.Warning("Không tìm thấy file", "File đã bị xoá, đổi tên hoặc chuyển chỗ.");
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
                Toaster.Warning("Không mở được file", "Máy chưa có phần mềm mở loại file này. Bấm hình thư mục để xem file.");
            }
        }
    }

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

        if (_isConverting)
        {
            throw new ToolProblem("Phần mềm đang bận việc khác. Chờ xong rồi làm lại.");
        }

        _isConverting = true;
        try
        {
            var (done, failed) = (new List<string>(), new List<string>());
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
            _isConverting = false;
        }
    }

    private static string SizeText(long bytes) =>
        bytes < 1_000_000 ? (bytes / 1000.0).ToString("0.# KB", Vietnamese) : (bytes / 1_000_000.0).ToString("0.## MB", Vietnamese);

    // ---- Khai báo công cụ, đọc tham số ----

    private static ChatToolDef Define(string name, string about, bool mutates, Func<JsonElement, string> describe, Func<JsonElement, CancellationToken, Task<string>> run, params (string Name, string Type, string About)[] arguments) => new()
    {
        Spec = new ChatTool(name, about, new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject(arguments.Select(a => KeyValuePair.Create<string, JsonNode?>(a.Name.TrimEnd('!'), new JsonObject { ["type"] = a.Type, ["description"] = a.About }))),
            ["required"] = new JsonArray([.. arguments.Where(a => a.Name.EndsWith('!')).Select(a => (JsonNode)a.Name.TrimEnd('!'))]),
        }.ToJsonString()),
        Mutates = mutates,
        Describe = describe,
        RunAsync = run,
    };

    // ---- Đọc tham số ----

    private static string Str(JsonElement a, string name) => a.TryGetProperty(name, out var v) ? v.ValueKind switch { JsonValueKind.String => v.GetString()!, JsonValueKind.Null => string.Empty, _ => v.ToString() } : string.Empty;

    private static double? Num(JsonElement a, string name) => double.TryParse(Str(a, name), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number) ? number : null;

    private static int? Whole(JsonElement a, string name) => Num(a, name) is { } n && Math.Abs(n) < 1_000_000 ? (int)Math.Round(n) : null;

    private static bool? Flag(JsonElement a, string name) => bool.TryParse(Str(a, name), out var on) ? on : null;

    private static string Said(JsonElement arguments, string name) => arguments.TryGetProperty(name, out var value) ? value.ToString() : "?";

    /// <summary>Việc không làm được vì lý do cần nói lại cho AI, không phải lỗi phần mềm.</summary>
    private sealed class ToolProblem(string message) : Exception(message);
}
