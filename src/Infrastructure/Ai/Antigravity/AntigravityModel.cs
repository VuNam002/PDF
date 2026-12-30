using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using PdfTricc.Application.Common.Ai;
using PdfTricc.Infrastructure.Ai.Bridge;
using PdfTricc.Infrastructure.Ai.LocalCli;

namespace PdfTricc.Infrastructure.Ai.Antigravity;

/// <summary>
/// Trò chuyện với Gemini qua Antigravity CLI chạy ẩn, dùng tài khoản Google người dùng đã đăng nhập trong đó.
/// Gemini chỉ được dùng công cụ của app: quyền đọc file, chạy lệnh, mở mạng đều bị cấm, gọi công cụ lạ thì dừng ngay.
/// Mỗi câu hỏi là một lần chạy riêng; hội thoại Antigravity lưu lại thì xoá sau khi trả lời.
/// </summary>
internal sealed class AntigravityModel(ToolBridge bridge, AiConfig config) : IToolCallingModel
{
    private const string Agent = "npdf";
    private const string Server = "n-pdf";
    private const string ToolPrefix = "mcp_" + Server + "_";

    // Công cụ quản lý nội bộ của Antigravity, không chạm tới máy.
    private static readonly string[] Harmless = ["manage_task", "list_resources", "read_resource", "call_mcp_tool"];

    public Func<ToolCall, CancellationToken, Task<ToolResult>>? RunTool { get; set; }

    public async IAsyncEnumerable<ChatEvent> StreamAsync(string system, IReadOnlyList<ChatMessage> messages, IReadOnlyList<ChatTool> tools, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var run = RunTool ?? throw new InvalidOperationException("Chưa đặt RunTool.");
        var token = bridge.Open(new ToolSet(tools, run));
        var folder = Directory.CreateTempSubdirectory("n-pdf-ai-").FullName;
        System.Diagnostics.Process? process = null;
        var conversation = string.Empty;
        try
        {
            await WriteFilesAsync(folder, system, tools, token, cancellationToken);
            List<string> arguments =
            [
                "--input-format", "stream-json", "--output-format", "stream-json", "--agent", Agent,
                "--disable-slash-commands", "--no-server", "--settings", Path.Combine(folder, "settings.json"),
            ];
            if (config.Model.Length > 0)
            {
                arguments.AddRange(["--model", config.Model]);
            }

            process = AntigravityCli.Start(arguments, folder);
            var errors = process.StandardError.ReadToEndAsync(CancellationToken.None);
            var question = new JsonObject { ["event"] = "user", ["message"] = new JsonObject { ["content"] = CliProcess.Prompt(messages) } };
            await process.StandardInput.WriteLineAsync(question.ToJsonString(ToolBridge.Json).AsMemory(), cancellationToken);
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
                switch (Text(root, "event"))
                {
                    case "init":
                        conversation = Text(root, "conversation_id");
                        if (!root.TryGetProperty("init", out var init) || Text(init, "agent") != Agent)
                        {
                            throw new ChatModelException("Antigravity không nhận cấu hình giới hạn quyền của app nên đã dừng. Hãy cập nhật Antigravity (lệnh agy update) rồi thử lại.");
                        }

                        break;
                    case "step_update" when root.TryGetProperty("step_update", out var step):
                        if (Text(step, "step_type") == "tool" && Text(step, "tool_name") is var name
                            && !name.StartsWith(ToolPrefix, StringComparison.Ordinal) && !Harmless.Contains(name))
                        {
                            throw new ChatModelException($"Đã chặn Gemini dùng công cụ ngoài app ({name}).");
                        }

                        if (Text(step, "step_type") == "agent_response" && Text(step, "text_delta") is { Length: > 0 } piece)
                        {
                            yield return new ChatTextDelta(piece);
                        }

                        break;
                    case "result" when root.TryGetProperty("result", out var result):
                        finished = true;
                        if (Text(result, "status") != "SUCCESS")
                        {
                            throw new ChatModelException(Explain(Text(result, "error")));
                        }

                        break;
                }
            }

            if (!finished)
            {
                throw new ChatModelException(Explain((await errors).Trim()));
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
            if (Guid.TryParse(conversation, out _))
            {
                _ = ForgetAsync(conversation);
            }
        }
    }

    /// <summary>Xoá đúng hội thoại vừa tạo, vì trong đó có nội dung PDF.</summary>
    private static async Task ForgetAsync(string conversation)
    {
        try
        {
            await AntigravityCli.RunAsync(["conversations", "clean", "--yes", conversation], TimeSpan.FromSeconds(30), CancellationToken.None);
        }
        catch (Exception error) when (error is ChatModelException or IOException or InvalidOperationException)
        {
            // không xoá được thì nó nằm trong danh sách hội thoại của Antigravity, không ảnh hưởng gì
        }
    }

    private static async Task WriteFilesAsync(string folder, string system, IReadOnlyList<ChatTool> tools, string token, CancellationToken cancel)
    {
        var agents = Directory.CreateDirectory(Path.Combine(folder, ".agents", "agents")).FullName;
        await File.WriteAllTextAsync(Path.Combine(agents, Agent + ".md"),
            $"---\nname: {Agent}\ndescription: Tro ly N_PDF\ntools: []\nexcludeDefaultComponents: true\nmainAgent: true\nsubagent: false\ncommandExecutionPolicy: \"off\"\n---\n# System Prompt\n{system}\n", ToolBridge.Utf8, cancel);

        var settings = new JsonObject
        {
            ["permissions"] = new JsonObject
            {
                ["deny"] = new JsonArray("command(*)", "read_file(*)", "write_file(*)", "read_url(*)", "execute_url(*)", "download_url(*)"),
                ["allow"] = new JsonArray($"mcp({Server}/*)"),
            },
        };
        await File.WriteAllTextAsync(Path.Combine(folder, "settings.json"), settings.ToJsonString(ToolBridge.Json), ToolBridge.Utf8, cancel);

        var eager = new JsonObject();
        foreach (var tool in tools)
        {
            eager[tool.Name] = new JsonObject { ["eager"] = true };
        }

        var mcp = new JsonObject
        {
            ["mcpServers"] = new JsonObject
            {
                [Server] = new JsonObject
                {
                    ["command"] = Environment.ProcessPath,
                    ["args"] = new JsonArray(McpStdioServer.Argument),
                    ["env"] = new JsonObject { [McpStdioServer.PipeVariable] = ToolBridge.PipeName, [McpStdioServer.TokenVariable] = token },
                    ["timeoutSeconds"] = -1, // chờ người dùng bấm Cho phép, chờ nhận dạng chữ xong
                    ["background"] = "off",
                    ["tools"] = eager,
                },
            },
        };
        await File.WriteAllTextAsync(Path.Combine(folder, ".agents", "mcp_config.json"), mcp.ToJsonString(ToolBridge.Json), ToolBridge.Utf8, cancel);
    }

    private static string Explain(string error) =>
        error.Contains("authentication required", StringComparison.OrdinalIgnoreCase) ? "Antigravity chưa đăng nhập Google. Mở Cài đặt Trợ lý AI rồi bấm Đăng nhập."
        : error.Length == 0 ? "Antigravity dừng giữa chừng."
        : "Antigravity báo lỗi: " + (error.Length > 400 ? error[..400] + "…" : error);

    private static string Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;
}
