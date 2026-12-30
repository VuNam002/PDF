using System.Text;
using System.Text.Json;
using PdfTricc.Application.Common.Ai;
using PdfTricc.Application.Common.Models;
using PdfTricc.Application.Common.Ocr;
using PdfTricc.Features.AiChat.Pages;
using PdfTricc.Features.AiChat.Services;
using PdfTricc.Features.AiChat.Views;
using PdfTricc.Features.Editor.Services;
using PdfTricc.Infrastructure.Ai.Bridge;
using PdfTricc.UI.Controls;
using PdfTricc.UI.Themes;

namespace PdfTricc.Features.Editor.Pages;

/// <summary>Khung chat AI của tab này: hỏi đáp và nhờ AI thao tác file PDF đang mở.</summary>
public sealed partial class EditorPageViewModel
{
    private ChatViewModel? _chat;

    /// <summary>Tạo khi lần đầu mở khung chat; mỗi tab một bộ hội thoại riêng.</summary>
    public ChatViewModel Chat => _chat ??= new ChatViewModel(chatModels, BuildToolsAsync, DescribeDocumentAsync, ConfirmToolAsync, OpenAiSettings, services.GetRequiredService<ChatStore>(), services.GetRequiredService<ChatFiles>(), () => CurrentPath)
    {
        OtherFiles = () => [.. tabs.Items.Select(tab => tab.Editor).OfType<EditorPageViewModel>().Where(editor => editor != this && editor.HasDocument)
            .Select(editor => new OpenFile(editor.NameForChat, editor.CurrentPath, () => editor.Document))],
        OpenOutputAsync = OpenChatOutputAsync,
    };

    private string NameForChat => FileName.Length > 0 ? FileName : "File mới chưa lưu";

    private void OpenAiSettings() => new AiSettingsDialog(mcpHost, services.GetRequiredService<ExternalTools>()).ShowAsync().FireAndForget();

    /// <summary>Công cụ PDF cho ứng dụng AI khác trên máy: vẫn hỏi người dùng trước khi đổi file.</summary>
    internal ToolSet ExternalToolSet()
    {
        var tools = BuildChatTools();
        return new ToolSet(ChatViewModel.Specs(tools), (call, cancel) => MainThread.InvokeOnMainThreadAsync(
            () => ChatViewModel.RunToolAsync(tools, call, ConfirmExternalAsync, null, cancel)));
    }

    private static Task<bool> ConfirmExternalAsync(string what)
    {
#if WINDOWS
        // N_PDF thường đang nằm sau ứng dụng kia: đưa lên (hoặc nháy dưới taskbar) để người dùng thấy câu hỏi.
        (Microsoft.Maui.Controls.Application.Current?.Windows.FirstOrDefault()?.Handler?.PlatformView as Microsoft.UI.Xaml.Window)?.Activate();
#endif
        return ShadDialog.AllowAsync("Ứng dụng AI khác muốn thao tác", what, (LucideIcons.Bot, ShadcnColors.AccentPurple));
    }

    /// <summary>Gộp công cụ PDF nội bộ với công cụ từ các máy chủ MCP đã cấu hình (nếu nối được).</summary>
    private Task<IReadOnlyList<ChatToolDef>> BuildToolsAsync(CancellationToken cancel) => WithMcpAsync(BuildChatTools(), cancel);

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

    private static Task<bool> ConfirmToolAsync(string what) =>
        ShadDialog.AllowAsync("Trợ lý AI muốn thao tác", what, (LucideIcons.Sparkles, ShadcnColors.AccentPurple));

    /// <summary>Một dòng ngắn giới thiệu file đang mở cho AI (không kèm toàn bộ chữ; AI tự dùng công cụ đọc).</summary>
    private async Task<string?> DescribeDocumentAsync(CancellationToken cancel)
    {
        if (Document is not { } document)
        {
            return null;
        }

        try
        {
            var pages = await PdfExporter.ReadPagesAsync(document);
            var scans = Enumerable.Range(0, pages.Count).Count(i => IsScan(pages[i]));
            return $"tên \"{Path.GetFileName(document.Path)}\", {pages.Count} trang"
                + (scans > 0 ? $", trong đó {scans} trang là ảnh scan" : string.Empty)
                + $", đang xem trang {CurrentPage + 1}.";
        }
        catch (Exception error)
        {
            Log.Error(error, "Không đọc được thông tin file cho trợ lý AI");
            return $"tên \"{Path.GetFileName(document.Path)}\", {document.Pages.Count} trang.";
        }
    }

    private static bool IsScan(PdfPageText page) => page.IsPicture || page.Kind is PdfPageTextKind.Scan or PdfPageTextKind.Empty;

    private IReadOnlyList<ChatToolDef> BuildChatTools() =>
    [
        new ChatToolDef
        {
            Spec = new ChatTool("doc_info", "Xem thông tin file PDF đang mở: tên, số trang, trang đang xem, trang nào là ảnh scan.", Empty),
            RunAsync = (_, cancel) => DocInfoAsync(cancel),
        },
        new ChatToolDef
        {
            Spec = new ChatTool("read_page", "Đọc toàn bộ chữ của một trang (kể cả chữ đã nhận dạng). Trang đánh số từ 1.", IntArg("page", "Số trang, bắt đầu từ 1")),
            Describe = a => $"Đọc trang {Said(a, "page")}",
            RunAsync = ReadPageAsync,
        },
        new ChatToolDef
        {
            Spec = new ChatTool("find_text", "Tìm một đoạn chữ trong cả file, kể cả chữ trong ảnh scan; trả về từng chỗ. File nhiều trang scan thì lần đầu mất khoảng nửa phút.", StringArg("query", "Đoạn chữ cần tìm")),
            Describe = a => $"Tìm \"{Said(a, "query")}\"",
            RunAsync = FindTextToolAsync,
        },
        new ChatToolDef
        {
            Spec = new ChatTool("go_to_page", "Chuyển màn hình tới một trang. Trang đánh số từ 1.", IntArg("page", "Số trang, bắt đầu từ 1")),
            Describe = a => $"Chuyển tới trang {Said(a, "page")}",
            RunAsync = GoToPageAsync,
        },
        new ChatToolDef
        {
            Spec = new ChatTool("ocr_scan", "Nhận dạng chữ (OCR) cho các trang scan chưa có chữ, để tìm và chép được. Hình trang giữ nguyên. Chạy trên máy, không cần mạng.", Empty),
            Mutates = true,
            Describe = _ => "Nhận dạng chữ (OCR) cho các trang scan",
            RunAsync = (_, cancel) => OcrScanAsync(cancel),
        },
        new ChatToolDef
        {
            Spec = new ChatTool("export_word", "Xuất file PDF hiện tại ra file Word (.docx) cùng thư mục. Trang scan nên nhận dạng chữ trước để Word có chữ sửa được.", Empty),
            Mutates = true,
            Describe = _ => "Xuất ra file Word (.docx)",
            RunAsync = (_, cancel) => ExportWordAsync(cancel),
        },
        .. BuildEditTools(),
        .. BuildFileTools(),
    ];

    private static string Said(JsonElement arguments, string name) => arguments.TryGetProperty(name, out var value) ? value.ToString() : "?";

    private const string Empty = "{\"type\":\"object\",\"properties\":{}}";

    private static string IntArg(string name, string description) =>
        $"{{\"type\":\"object\",\"properties\":{{\"{name}\":{{\"type\":\"integer\",\"description\":\"{description}\"}}}},\"required\":[\"{name}\"]}}";

    private static string StringArg(string name, string description) =>
        $"{{\"type\":\"object\",\"properties\":{{\"{name}\":{{\"type\":\"string\",\"description\":\"{description}\"}}}},\"required\":[\"{name}\"]}}";

    private async Task<string> DocInfoAsync(CancellationToken cancel)
    {
        if (Document is not { } document)
        {
            return "Chưa có file PDF nào mở.";
        }

        var pages = await PdfExporter.ReadPagesAsync(document);
        var scans = Enumerable.Range(0, pages.Count).Where(i => IsScan(pages[i])).Select(i => i + 1).ToList();
        var builder = new StringBuilder();
        builder.AppendLine($"Tên file: {Path.GetFileName(document.Path)}");
        builder.AppendLine($"Số trang: {pages.Count}");
        builder.AppendLine($"Đang xem: trang {CurrentPage + 1}");
        builder.AppendLine(scans.Count == 0
            ? "Không có trang scan: chữ đều là chữ thật, đọc và chép được."
            : $"Trang là ảnh scan: {string.Join(", ", scans.Take(50))}{(scans.Count > 50 ? "…" : string.Empty)}");
        return builder.ToString();
    }

    private async Task<string> ReadPageAsync(JsonElement arguments, CancellationToken cancel)
    {
        if (Document is not { } document)
        {
            return "Chưa có file PDF nào mở.";
        }

        var page = PageArg(arguments, document.Pages.Count);
        if (page < 0)
        {
            return $"Số trang không hợp lệ. File có {document.Pages.Count} trang.";
        }

        var text = (await document.ReadTextAsync(page)).WithHidden();
        var body = string.Join("\n", text.Lines.Select(line => line.Text));
        if (IsScan(text) && (body.Length == 0 || !text.IsHiddenThorough)
            && string.Join("\n", (await OcrPages.ReadAsync(document, [page], ocr, OcrLanguage.Vietnamese, null, cancel))[0].Lines.Select(line => line.Text)) is { Length: > 0 } seen) // đọc tạm, file không đổi
        {
            body = seen;
        }

        return body.Length == 0
            ? $"Trang {page + 1} không có chữ nào đọc được (trang trống, ảnh quá mờ hoặc chữ viết tay)."
            : $"--- Trang {page + 1} ---\n{body}";
    }

    private async Task<string> FindTextToolAsync(JsonElement arguments, CancellationToken cancel)
    {
        if (Document is not { } document)
        {
            return "Chưa có file PDF nào mở.";
        }

        if (!arguments.TryGetProperty("query", out var raw) || raw.GetString() is not { Length: > 0 } query)
        {
            return "Thiếu đoạn chữ cần tìm.";
        }

        if (await LocateAsync(document, query, PagesOf(arguments, document.Pages.Count), false, cancel) is { Count: > 0 } spots)
        {
            return $"Tìm thấy {spots.Count} chỗ ở {spots.Select(s => s.Page).Distinct().Count()} trang:\n" + string.Join("\n", spots.Take(60).Select(s => $"Trang {s.Page + 1}: {s.Line}")) + (spots.Count > 60 ? "\n…" : string.Empty);
        }

        // Đoạn chữ vắt qua nhiều dòng; các trang scan đã đọc ở trên.
        var (find, scans, hits) = (new PdfFind(query.Trim()), ScansOf(document), new List<string>());
        for (var i = 0; i < document.Pages.Count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            if (scans.Add(i, find, await document.FindTextAsync(i, find)).Count(m => m.IsWrapped) is > 0 and var count)
            {
                hits.Add($"Trang {i + 1}: {count} chỗ, chữ nằm trên nhiều dòng (muốn thay thì thay từng dòng)");
            }
        }

        return hits.Count == 0
            ? $"Không tìm thấy \"{query}\" trong file."
            : $"Tìm thấy ở {hits.Count} trang:\n" + string.Join("\n", hits.Take(40));
    }

    private async Task<string> GoToPageAsync(JsonElement arguments, CancellationToken cancel)
    {
        if (Document is not { } document)
        {
            return "Chưa có file PDF nào mở.";
        }

        var page = PageArg(arguments, document.Pages.Count);
        if (page < 0)
        {
            return $"Số trang không hợp lệ. File có {document.Pages.Count} trang.";
        }

        await JumpToAsync(page);
        return $"Đã chuyển tới trang {page + 1}.";
    }

    private async Task<string> OcrScanAsync(CancellationToken cancel)
    {
        if (Document is not { } document)
        {
            return "Chưa có file PDF nào mở.";
        }

        var texts = await PdfExporter.ReadPagesAsync(document);
        var scans = Enumerable.Range(0, texts.Count).Where(i => IsScan(texts[i]) && texts[i].Hidden.Count == 0).ToList();
        if (scans.Count == 0)
        {
            return "Không có trang scan nào cần nhận dạng (các trang scan đã có chữ, hoặc file không có trang scan).";
        }

        var read = await OcrPages.ReadAsync(document, scans, ocr, OcrLanguage.Vietnamese, null, cancel);
        var found = read.Where(page => page.Lines.Count > 0).ToList();
        if (found.Count == 0)
        {
            return "Không nhận ra chữ nào: ảnh quá mờ hoặc là chữ viết tay.";
        }

        var failed = await document.SetHiddenTextAsync(found, null, cancel);
        var done = found.Where(page => failed is null || !failed.Contains(page.Page)).ToList();
        AfterEdit(document, null);
        var words = done.Sum(page => page.Lines.Sum(line => line.Words.Count));
        return $"Đã nhận dạng {done.Count} trang (khoảng {words} từ). Giờ tìm và chép được chữ. Nhắc người dùng bấm Lưu để giữ kết quả. Máy có thể đọc sai vài chữ.";
    }

    private async Task<string> ExportWordAsync(CancellationToken cancel)
    {
        if (Document is not { } document)
        {
            return "Chưa có file PDF nào mở.";
        }

        var draft = await WordDraft.ReadAsync(document, _ => { }, cancel);
        var bytes = await draft.ToDocxAsync();
        var folder = Path.GetDirectoryName(document.Path) is { Length: > 0 } dir ? dir : Directory.GetCurrentDirectory();
        var path = PdfExporter.FreePath(folder, Path.GetFileNameWithoutExtension(document.Path), ".docx");
        await File.WriteAllBytesAsync(path, bytes, cancel);
        ChatOutputs.Add(path);
        return $"Đã xuất file Word: {path}";
    }

    private static int PageArg(JsonElement arguments, int count)
    {
        if (!arguments.TryGetProperty("page", out var value))
        {
            return -1;
        }

        int number;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out number))
        {
            // số JSON bình thường
        }
        else if (value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString(), out number))
        {
            // model gửi số dưới dạng chuỗi
        }
        else
        {
            return -1;
        }

        return number >= 1 && number <= count ? number - 1 : -1;
    }
}
