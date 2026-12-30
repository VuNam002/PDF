using PdfTricc.Application.Common.Ai;
using PdfTricc.Infrastructure.Ai.Antigravity;
using PdfTricc.Infrastructure.Ai.Bridge;
using PdfTricc.Infrastructure.Ai.ClaudeCode;

namespace PdfTricc.Infrastructure.Ai;

/// <summary>Tạo model trò chuyện đúng loại từ cấu hình: Claude, OpenAI, Ollama (chạy trên máy), Claude Code…</summary>
public sealed class ChatModelFactory(ToolBridge bridge) : IChatModelFactory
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
        AiProvider.Antigravity => new AntigravityModel(bridge, config),
        AiProvider.ClaudeCode => new ClaudeCodeModel(bridge, config),
        _ => throw new ChatModelException("Nhà cung cấp AI này chưa hỗ trợ."),
    };
}
