using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using PdfTricc.Application.Common.Ai;

namespace PdfTricc.Infrastructure.Ai.Bridge;

/// <summary>Bộ công cụ cho một bên gọi, và cách chạy chúng.</summary>
public sealed record ToolSet(IReadOnlyList<ChatTool> Tools, Func<ToolCall, CancellationToken, Task<ToolResult>> RunAsync);

/// <summary>
/// Cho tiến trình khác trên máy (Claude Code, Claude Desktop…) gọi công cụ PDF của app đang mở, qua named pipe.
/// Đầu kia là <see cref="McpStdioServer"/>. Mỗi kết nối một yêu cầu: một dòng JSON hỏi, một dòng JSON trả lời.
/// </summary>
public sealed class ToolBridge
{
    internal const string Prefix = "n-pdf-";

    internal static readonly UTF8Encoding Utf8 = new(false);

    // Tiếng Việt giữ nguyên chữ, không thành \uXXXX: đỡ tốn token của AI.
    internal static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly ConcurrentDictionary<string, ToolSet> _sessions = new();
    private int _started;

    public static string PipeName { get; } = Prefix + Environment.ProcessId;

    /// <summary>Công cụ cho ứng dụng ngoài (không có mã phiên). Trả về null là người dùng chưa cho phép.</summary>
    public Func<Task<ToolSet?>>? External { get; set; }

    /// <summary>Mở một phiên cho AI do app tự chạy; trả về mã phiên. Nhớ <see cref="Close"/> khi xong.</summary>
    public string Open(ToolSet tools)
    {
        Start();
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        _sessions[token] = tools;
        return token;
    }

    public void Close(string token) => _sessions.TryRemove(token, out _);

    /// <summary>Bắt đầu nhận kết nối; gọi nhiều lần cũng được.</summary>
    public void Start()
    {
        if (Interlocked.Exchange(ref _started, 1) == 0)
        {
            Task.Run(AcceptAsync);
        }
    }

    private async Task AcceptAsync()
    {
        while (true)
        {
            NamedPipeServerStream? pipe = null;
            try
            {
                pipe = new NamedPipeServerStream(PipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync();
                var connected = pipe;
                pipe = null;
                _ = Task.Run(() => ServeAsync(connected));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                pipe?.Dispose();
                await Task.Delay(2000);
            }
        }
    }

    private async Task ServeAsync(NamedPipeServerStream pipe)
    {
        await using (pipe)
        {
            try
            {
                using var reader = new StreamReader(pipe, Utf8, false, 4096, leaveOpen: true);
                if (await reader.ReadLineAsync() is not { Length: > 0 } line)
                {
                    return;
                }

                // Đầu kia ngắt giữa chừng (người dùng bấm Dừng) thì công cụ đang chạy cũng dừng.
                using var gone = new CancellationTokenSource();
                var watch = WatchAsync(reader, gone);
                var answer = await AnswerAsync(line, gone.Token);
                await pipe.WriteAsync(Utf8.GetBytes(answer.ToJsonString(Json) + "\n"));
                await pipe.FlushAsync();
                await watch; // đầu kia đọc xong rồi mới đóng
            }
            catch (Exception error) when (error is IOException or ObjectDisposedException)
            {
                // đầu kia đã ngắt
            }
        }
    }

    private static async Task WatchAsync(StreamReader reader, CancellationTokenSource gone)
    {
        try
        {
            await reader.ReadLineAsync();
        }
        catch (Exception error) when (error is IOException or ObjectDisposedException)
        {
            // đầu kia đã ngắt
        }

        await gone.CancelAsync();
    }

    private async Task<JsonObject> AnswerAsync(string line, CancellationToken cancel)
    {
        try
        {
            using var request = JsonDocument.Parse(line);
            var root = request.RootElement;
            var token = root.TryGetProperty("token", out var t) ? t.GetString() : null;
            if (await FindAsync(token) is not { } set)
            {
                return Failure("N_PDF chưa cho ứng dụng khác kết nối. Nhờ người dùng bật \"Cho ứng dụng khác dùng\" trong Cài đặt Trợ lý AI của N_PDF.");
            }

            if (root.GetProperty("op").GetString() == "list")
            {
                var list = new JsonArray();
                foreach (var tool in set.Tools)
                {
                    list.Add(new JsonObject
                    {
                        ["name"] = tool.Name,
                        ["description"] = tool.Description,
                        ["inputSchema"] = JsonNode.Parse(tool.ParametersJson),
                        ["annotations"] = new JsonObject { ["readOnlyHint"] = tool.ReadOnly },
                    });
                }

                return new JsonObject { ["ok"] = true, ["tools"] = list };
            }

            var arguments = root.TryGetProperty("arguments", out var a) && a.ValueKind == JsonValueKind.Object ? a.GetRawText() : "{}";
            var call = new ToolCall(Guid.NewGuid().ToString("N"), root.GetProperty("name").GetString() ?? string.Empty, arguments);
            var result = await set.RunAsync(call, cancel);
            return new JsonObject { ["ok"] = !result.IsError, ["text"] = result.Content };
        }
        catch (OperationCanceledException)
        {
            return Failure("Đã dừng theo yêu cầu của người dùng.");
        }
        catch (Exception error)
        {
            return Failure("Lỗi: " + error.Message);
        }
    }

    private async Task<ToolSet?> FindAsync(string? token) =>
        !string.IsNullOrEmpty(token) ? _sessions.GetValueOrDefault(token) : External is { } external ? await external() : null;

    private static JsonObject Failure(string text) => new() { ["ok"] = false, ["text"] = text };
}
