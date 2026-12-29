using PdfTricc.Application.Common.Ai;

namespace PdfTricc.Infrastructure.Ai;

/// <summary>Tạo model trò chuyện đúng loại từ cấu hình: Claude, OpenAI, hoặc Ollama (chạy trên máy).</summary>
public sealed class ChatModelFactory : IChatModelFactory
{
    // Chờ cả câu trả lời dài theo luồng: không đặt hạn giờ, dừng bằng CancellationToken.
    private static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };

    public IChatModel Create(AiConfig config) => config.Provider switch
    {
        AiProvider.Claude => new AnthropicChatModel(Http, config),
        AiProvider.OpenAi => config.OAuth ? new ChatGptResponsesModel(Http, config) : new OpenAiChatModel(Http, config),
        AiProvider.Ollama => new OpenAiChatModel(Http, config), // Ollama có endpoint tương thích OpenAI ở /v1
        AiProvider.Gemini => new GeminiModel(Http, config),
        AiProvider.DeepSeek => new OpenAiChatModel(Http, config), // DeepSeek theo chuẩn OpenAI
        _ => throw new ChatModelException("Nhà cung cấp AI này chưa hỗ trợ."),
    };
}
