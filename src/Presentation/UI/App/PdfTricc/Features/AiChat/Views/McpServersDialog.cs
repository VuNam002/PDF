using PdfTricc.Application.Common.Ai;
using PdfTricc.Features.AiChat.Services;
using PdfTricc.UI.Controls;
using PdfTricc.UI.Themes;

namespace PdfTricc.Features.AiChat.Views;

/// <summary>Quản lý máy chủ MCP bằng cấu hình JSON, giống VS Code / Claude Desktop.</summary>
public sealed class McpServersDialog(IMcpHost mcpHost)
{
    private const string Example =
        "{\n  \"mcpServers\": {\n    \"filesystem\": {\n      \"command\": \"npx\",\n      \"args\": [\"-y\", \"@modelcontextprotocol/server-filesystem\", \"C:\\\\Users\"]\n    }\n  }\n}";

    public async Task ShowAsync()
    {
        await Task.CompletedTask;
        var editor = new Textarea
        {
            Text = string.IsNullOrWhiteSpace(McpSettings.ConfigJson) ? Example : McpSettings.ConfigJson,
            HeightRequest = 240,
            AutoSize = EditorAutoSizeOption.Disabled,
            FontSize = 13,
        };

        var status = new Label { FontSize = 12, LineBreakMode = LineBreakMode.WordWrap };
        status.SetToken(Label.TextColorProperty, ShadToken.MutedForeground);

        var test = new ShadButton { Text = "Kiểm tra kết nối", Variant = ButtonVariant.Outline, Size = ButtonSize.Sm, HorizontalOptions = LayoutOptions.Start };
        test.Clicked += async (_, _) =>
        {
            var servers = McpSettings.Parse(editor.Text ?? string.Empty, out var error);
            if (error is not null)
            {
                status.Text = "⚠ " + error;
                return;
            }

            if (servers.Count == 0)
            {
                status.Text = "Chưa cấu hình máy chủ nào.";
                return;
            }

            status.Text = "Đang kết nối…";
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(40));
                var tools = await mcpHost.ListToolsAsync(servers, timeout.Token);
                status.Text = tools.Count == 0
                    ? $"Đã thử {servers.Count} máy chủ nhưng không lấy được công cụ nào. Kiểm tra lệnh và đường dẫn."
                    : $"✓ {servers.Count} máy chủ, {tools.Count} công cụ: {string.Join(", ", tools.Take(8).Select(t => t.Spec.Name))}{(tools.Count > 8 ? "…" : string.Empty)}";
            }
            catch (Exception ex)
            {
                status.Text = "⚠ Lỗi: " + ex.Message;
            }
        };

        var help = new Label
        {
            Text = "Mỗi máy chủ là một lệnh chạy trên máy (thường cần Node/npx). Công cụ của chúng sẽ hiện trong chat; khi AI gọi, bạn được hỏi trước khi chạy.",
            FontSize = 12,
            LineBreakMode = LineBreakMode.WordWrap,
        };
        help.SetToken(Label.TextColorProperty, ShadToken.MutedForeground);

        var body = new Card
        {
            Content = new VerticalStackLayout
            {
                Spacing = 10,
                Children = { help, editor, test, status },
            },
        };

        OverlayHandle? handle = null;
        var save = new ShadButton { Text = "Lưu" };
        save.Clicked += (_, _) =>
        {
            _ = McpSettings.Parse(editor.Text ?? string.Empty, out var error);
            if (error is not null)
            {
                status.Text = "⚠ " + error + " — chưa lưu.";
                return;
            }

            McpSettings.ConfigJson = editor.Text ?? string.Empty;
            handle?.Close();
        };

        handle = ShadDialog.Show(body, "Máy chủ MCP", "Dán cấu hình JSON (giống claude_desktop_config.json).", save, width: 560);
    }
}
