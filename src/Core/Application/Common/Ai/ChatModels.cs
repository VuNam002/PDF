namespace PdfTricc.Application.Common.Ai;

/// <summary>Ai nói trong một tin nhắn.</summary>
public enum ChatRole
{
    User,
    Assistant,
}

/// <summary>Model xin chạy một công cụ. <paramref name="ArgumentsJson"/> là tham số dạng JSON.</summary>
public sealed record ToolCall(string Id, string Name, string ArgumentsJson);

/// <summary>Kết quả chạy một công cụ, trả lại cho model.</summary>
public sealed record ToolResult(string Id, string Content, bool IsError = false);

/// <summary>Một tin nhắn trong hội thoại. Lượt trợ lý có thể kèm <paramref name="Calls"/>; lượt người dùng có thể kèm <paramref name="Results"/> của công cụ.</summary>
public sealed record ChatMessage(ChatRole Role, string Text, IReadOnlyList<ToolCall>? Calls = null, IReadOnlyList<ToolResult>? Results = null);

/// <summary>Mô tả một công cụ cho model. <paramref name="ParametersJson"/> là JSON Schema của tham số.</summary>
public sealed record ChatTool(string Name, string Description, string ParametersJson);

/// <summary>Nhà cung cấp AI. Claude, OpenAI cần mạng và khóa; Ollama chạy ngay trên máy (offline).</summary>
public enum AiProvider
{
    Claude,
    OpenAi,
    Ollama,
    Gemini,
    DeepSeek,
}

/// <summary>Đủ thông tin để tạo một model: nhà cung cấp, khóa (hoặc token), tên model, địa chỉ. <paramref name="OAuth"/> true nghĩa là <paramref name="ApiKey"/> là token đăng nhập (Bearer), không phải khóa API.</summary>
public sealed record AiConfig(AiProvider Provider, string ApiKey, string Model, string? BaseUrl = null, bool OAuth = false);
