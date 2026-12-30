namespace PdfTricc.Application.Common.Ai;

/// <summary>Một mẩu model gửi về khi đang trả lời: hoặc chữ, hoặc một yêu cầu chạy công cụ.</summary>
public abstract record ChatEvent;

/// <summary>Một mẩu chữ của câu trả lời.</summary>
public sealed record ChatTextDelta(string Text) : ChatEvent;

/// <summary>Model xin chạy một công cụ.</summary>
public sealed record ChatToolRequest(ToolCall Call) : ChatEvent;

/// <summary>Một model trò chuyện. Che đi sự khác nhau giữa Claude, OpenAI, Ollama.</summary>
public interface IChatModel
{
    /// <summary>Gửi lời nhắc hệ thống, lịch sử và danh sách công cụ; nhận câu trả lời theo luồng gồm chữ và yêu cầu công cụ.</summary>
    IAsyncEnumerable<ChatEvent> StreamAsync(string system, IReadOnlyList<ChatMessage> messages, IReadOnlyList<ChatTool> tools, CancellationToken cancellationToken = default);
}

/// <summary>Model tự gọi công cụ trong lúc trả lời, thay vì gửi <see cref="ChatToolRequest"/> về cho khung chat chạy.</summary>
public interface IToolCallingModel : IChatModel
{
    /// <summary>Khung chat đặt trước khi gọi <see cref="IChatModel.StreamAsync"/>: chạy một công cụ, có hỏi người dùng khi cần.</summary>
    Func<ToolCall, CancellationToken, Task<ToolResult>>? RunTool { get; set; }
}

/// <summary>Tạo <see cref="IChatModel"/> đúng loại từ cấu hình người dùng chọn.</summary>
public interface IChatModelFactory
{
    IChatModel Create(AiConfig config);
}

/// <summary>Lỗi khi gọi model trò chuyện; thông điệp đã thân thiện để hiện cho người dùng.</summary>
public sealed class ChatModelException(string message) : Exception(message);
