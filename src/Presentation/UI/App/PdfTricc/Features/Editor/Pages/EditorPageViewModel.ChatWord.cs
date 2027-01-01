using System.Text.Json;
using System.Text.Json.Nodes;
using PdfTricc.Features.AiChat.Pages;
using PdfTricc.Features.AiChat.Services;
using PdfTricc.Features.Editor.Services;

namespace PdfTricc.Features.Editor.Pages;

/// <summary>Trợ lý AI của màn Word: đọc, sửa tài liệu qua hàm ai() của editor.js; đổi loại file, mở file thì dùng chung công cụ với màn PDF.</summary>
public sealed partial class EditorPageViewModel
{
    private const string ParagraphHelp = "Số đoạn, lấy từ read_document";

    private WordPageViewModel? _word;

    /// <summary>Khung chat cho một tài liệu Word. Chỉ gọi trên một bộ còn trống, tạo riêng cho việc này.</summary>
    internal ChatViewModel WordChat(WordPageViewModel word)
    {
        _word = word;
        return _chat ??= new ChatViewModel(chatModels, cancel => WithMcpAsync(BuildWordTools(word), cancel), async _ => $"tên \"{word.FileName}\". {await word.AssistAsync("info", new JsonObject())}",
            ConfirmToolAsync, OpenAiSettings, services.GetRequiredService<ChatStore>(), services.GetRequiredService<ChatFiles>(), () => word.CurrentPath)
        {
            IsWord = true,
            Placeholder = "Hỏi, hoặc nhờ viết, sửa tài liệu…",
            OtherFiles = () => [.. tabs.Items.Select(tab => tab.Editor).OfType<EditorPageViewModel>().Where(editor => editor.HasDocument)
                .Select(editor => new OpenFile(editor.NameForChat, editor.CurrentPath, () => editor.Document))],
            OpenOutputAsync = OpenChatOutputAsync,
        };
    }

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
        .. BuildFileTools().Where(t => t.Spec.Name is "list_files" or "open_file" or "convert_files"),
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
}
