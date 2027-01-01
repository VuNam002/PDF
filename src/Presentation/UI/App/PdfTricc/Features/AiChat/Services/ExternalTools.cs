using PdfTricc.Application.Common.Ai;
using PdfTricc.Infrastructure.Ai.Bridge;

namespace PdfTricc.Features.AiChat.Services;

/// <summary>Cho ứng dụng AI khác trên máy (Claude Desktop, Claude Code…) xem, mở và đổi loại file bằng phần mềm này. Mặc định tắt.</summary>
public sealed class ExternalTools(ToolBridge bridge, IServiceProvider services)
{
    private const string AllowKey = "ai.external.allow";

    private Assistant? _assistant;

    public bool IsAllowed
    {
        get => Preferences.Default.Get(AllowKey, false);
        set
        {
            Preferences.Default.Set(AllowKey, value);
            StartIfAllowed();
        }
    }

    /// <summary>Cấu hình để dán vào ứng dụng AI khác (dạng claude_desktop_config.json).</summary>
    public static string ConfigJson =>
        $$"""
        {
          "mcpServers": {
            "n-pdf": {
              "command": {{System.Text.Json.JsonSerializer.Serialize(Environment.ProcessPath)}},
              "args": ["{{McpStdioServer.Argument}}"]
            }
          }
        }
        """;

    public void StartIfAllowed()
    {
        bridge.External = () => MainThread.InvokeOnMainThreadAsync(Find);
        if (IsAllowed)
        {
            bridge.Start();
        }
    }

    private ToolSet? Find() => !IsAllowed ? null
        : (_assistant ??= services.GetRequiredService<Assistant>()).ExternalToolSet();
}
