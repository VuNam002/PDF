using PdfTricc.Application.Common.Ai;
using PdfTricc.Infrastructure.Ai.Bridge;

namespace PdfTricc.Features.AiChat.Services;

/// <summary>Cho ứng dụng AI khác trên máy (Claude Desktop, Claude Code…) dùng công cụ PDF trên tab đang xem. Mặc định tắt.</summary>
public sealed class ExternalTools(ToolBridge bridge, AppTabs tabs, IServiceProvider services)
{
    private const string AllowKey = "ai.external.allow";

    private EditorPageViewModel? _empty;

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

    // Chưa mở file nào thì vẫn đưa ra đủ công cụ; chúng tự trả lời là chưa có file.
    private ToolSet? Find() => !IsAllowed ? null
        : (tabs.Active?.Editor ?? (_empty ??= services.GetRequiredService<EditorPageViewModel>())).ExternalToolSet();
}
