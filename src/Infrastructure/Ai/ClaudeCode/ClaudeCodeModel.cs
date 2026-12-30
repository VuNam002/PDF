using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using PdfTricc.Application.Common.Ai;
using PdfTricc.Infrastructure.Ai.Bridge;
using PdfTricc.Infrastructure.Ai.LocalCli;

namespace PdfTricc.Infrastructure.Ai.ClaudeCode;

/// <summary>
/// Trò chuyện qua Claude Code chạy ẩn trên máy, dùng gói Claude của người dùng. Claude Code chỉ thấy công cụ của app
/// (qua <see cref="McpStdioServer"/> và <see cref="ToolBridge"/>); công cụ file và lệnh có sẵn của nó đều tắt.
/// Mỗi câu hỏi là một lần chạy riêng, hội thoại trước gửi kèm, không để lại gì trong lịch sử của Claude Code.
/// </summary>
internal sealed class ClaudeCodeModel(ToolBridge bridge, AiConfig config) : IToolCallingModel
{
    private const string Server = "n-pdf";
    private const int MaxPictures = 10;

    public Func<ToolCall, CancellationToken, Task<ToolResult>>? RunTool { get; set; }

    public async IAsyncEnumerable<ChatEvent> StreamAsync(string system, IReadOnlyList<ChatMessage> messages, IReadOnlyList<ChatTool> tools, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var path = ClaudeCodeCli.Find() ?? throw new ChatModelException("Máy này chưa cài Claude Code. Mở Cài đặt Trợ lý AI để xem cách cài.");
        var run = RunTool ?? throw new InvalidOperationException("Chưa đặt RunTool.");
        var token = bridge.Open(new ToolSet(tools, run));
        var folder = Directory.CreateTempSubdirectory("n-pdf-ai-").FullName;
        System.Diagnostics.Process? process = null;
        try
        {
            var systemFile = Path.Combine(folder, "system.txt");
            var mcpFile = Path.Combine(folder, "mcp.json");
            await File.WriteAllTextAsync(systemFile, system, ToolBridge.Utf8, cancellationToken);
            await File.WriteAllTextAsync(mcpFile, McpConfig(token), ToolBridge.Utf8, cancellationToken);

            process = ClaudeCodeCli.Start(path,
            [
                "-p", "--input-format", "stream-json", "--output-format", "stream-json", "--verbose", "--include-partial-messages",
                "--strict-mcp-config", "--mcp-config", mcpFile, "--allowedTools", "mcp__" + Server,
                "--tools", string.Empty, "--setting-sources", string.Empty, "--permission-mode", "dontAsk",
                "--disable-slash-commands", "--no-session-persistence",
                "--system-prompt-file", systemFile, "--model", config.Model,
            ], folder);
            var errors = process.StandardError.ReadToEndAsync(CancellationToken.None);
            await process.StandardInput.WriteLineAsync(Question(messages).AsMemory(), cancellationToken);
            process.StandardInput.Close();

            var finished = false;
            while (await process.StandardOutput.ReadLineAsync(cancellationToken) is { } line)
            {
                if (line.Length == 0 || line[0] != '{')
                {
                    continue;
                }

                using var item = JsonDocument.Parse(line);
                var root = item.RootElement;
                switch (Text(root, "type"))
                {
                    case "system" when Text(root, "subtype") == "init" && !Connected(root):
                        throw new ChatModelException("Claude Code không nối được với công cụ PDF của app. Hãy cập nhật Claude Code (lệnh claude update) rồi thử lại.");
                    case "stream_event" when Delta(root) is { Length: > 0 } piece:
                        yield return new ChatTextDelta(piece);
                        break;
                    case "assistant" when Text(root, "error") == "authentication_failed":
                        throw new ChatModelException("Claude Code chưa đăng nhập hoặc phiên đã hết hạn. Mở Cài đặt Trợ lý AI rồi bấm Đăng nhập.");
                    case "result":
                        finished = true;
                        if (root.TryGetProperty("is_error", out var failed) && failed.ValueKind == JsonValueKind.True)
                        {
                            throw new ChatModelException("Claude Code báo lỗi: " + (Text(root, "result") is { Length: > 0 } why ? why : Text(root, "subtype")));
                        }

                        break;
                }
            }

            if (!finished)
            {
                var why = (await errors).Trim();
                throw new ChatModelException("Claude Code dừng giữa chừng" + (why.Length == 0 ? "." : ": " + why));
            }
        }
        finally
        {
            bridge.Close(token);
            if (process is not null)
            {
                CliProcess.Kill(process);
                await process.WaitForExitAsync(CancellationToken.None);
                process.Dispose();
            }

            CliProcess.DeleteFolder(folder); // trong đó có mã phiên
        }
    }

    /// <summary>Câu hỏi kèm vài hình gần nhất trong hội thoại.</summary>
    private static string Question(IReadOnlyList<ChatMessage> messages)
    {
        var content = new JsonArray();
        foreach (var (label, picture) in messages.SelectMany(message => message.Pictures).TakeLast(MaxPictures))
        {
            content.Add(new JsonObject { ["type"] = "text", ["text"] = label });
            content.Add(new JsonObject { ["type"] = "image", ["source"] = new JsonObject { ["type"] = "base64", ["media_type"] = "image/jpeg", ["data"] = Convert.ToBase64String(picture) } });
        }

        content.Add(new JsonObject { ["type"] = "text", ["text"] = CliProcess.Prompt(messages) });
        return new JsonObject { ["type"] = "user", ["message"] = new JsonObject { ["role"] = "user", ["content"] = content } }.ToJsonString(ToolBridge.Json);
    }

    private static string McpConfig(string token) => new JsonObject
    {
        ["mcpServers"] = new JsonObject
        {
            [Server] = new JsonObject
            {
                ["type"] = "stdio",
                ["alwaysLoad"] = true, // chờ nối xong rồi mới trả lời; không có thì Claude trả lời khi chưa thấy công cụ nào
                ["command"] = Environment.ProcessPath,
                ["args"] = new JsonArray(McpStdioServer.Argument),
                ["env"] = new JsonObject { [McpStdioServer.PipeVariable] = ToolBridge.PipeName, [McpStdioServer.TokenVariable] = token },
            },
        },
    }.ToJsonString(ToolBridge.Json);

    private static bool Connected(JsonElement root) =>
        root.TryGetProperty("mcp_servers", out var servers) && servers.ValueKind == JsonValueKind.Array
        && servers.EnumerateArray().Any(server => Text(server, "name") == Server && Text(server, "status") == "connected");

    private static string Delta(JsonElement root) =>
        root.TryGetProperty("event", out var part) && Text(part, "type") == "content_block_delta"
        && part.TryGetProperty("delta", out var delta) && Text(delta, "type") == "text_delta" ? Text(delta, "text") : string.Empty;

    private static string Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;
}
