using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PdfTricc.Application.Common.Ai;

namespace PdfTricc.Infrastructure.Ai.Mcp;

/// <summary>Nối tới một máy chủ MCP qua stdio bằng JSON-RPC 2.0 (mỗi tin một dòng JSON). Dùng để liệt kê và gọi công cụ.</summary>
internal sealed class McpClient(McpServerConfig config) : IAsyncDisposable
{
    private const string Protocol = "2024-11-05";

    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonElement>> _pending = new();
    private readonly SemaphoreSlim _write = new(1, 1);
    private Process? _process;
    private int _id;

    /// <summary>Chạy tiến trình máy chủ và bắt tay (initialize + initialized).</summary>
    public async Task ConnectAsync(CancellationToken cancel)
    {
        var start = new ProcessStartInfo
        {
            FileName = config.Command,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardInputEncoding = Encoding.UTF8,
        };
        foreach (var argument in config.Args)
        {
            start.ArgumentList.Add(argument);
        }

        if (config.Env is not null)
        {
            foreach (var pair in config.Env)
            {
                start.Environment[pair.Key] = pair.Value;
            }
        }

        try
        {
            _process = Process.Start(start) ?? throw new InvalidOperationException("tiến trình không khởi động");
        }
        catch (Exception error)
        {
            throw new ChatModelException($"Không chạy được máy chủ MCP '{config.Name}' (lệnh '{config.Command}'): {error.Message}");
        }

        _process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is { Length: > 0 } data)
            {
                Debug.WriteLine($"[MCP {config.Name}] {data}");
            }
        };
        _process.BeginErrorReadLine();
        _ = Task.Run(() => ReadLoopAsync(_process.StandardOutput));

        await RequestAsync("initialize", new JsonObject
        {
            ["protocolVersion"] = Protocol,
            ["capabilities"] = new JsonObject(),
            ["clientInfo"] = new JsonObject { ["name"] = "N_PDF", ["version"] = "1.0" },
        }, cancel);
        await WriteAsync(new JsonObject { ["jsonrpc"] = "2.0", ["method"] = "notifications/initialized" });
    }

    /// <summary>Hỏi danh sách công cụ của máy chủ.</summary>
    public async Task<IReadOnlyList<(string Tool, ChatTool Spec, bool ReadOnly)>> ListToolsAsync(CancellationToken cancel)
    {
        var result = await RequestAsync("tools/list", null, cancel);
        var list = new List<(string, ChatTool, bool)>();
        if (result.TryGetProperty("tools", out var tools) && tools.ValueKind == JsonValueKind.Array)
        {
            foreach (var tool in tools.EnumerateArray())
            {
                if (tool.TryGetProperty("name", out var nameNode) && nameNode.GetString() is { Length: > 0 } name)
                {
                    var description = tool.TryGetProperty("description", out var d) ? d.GetString() ?? string.Empty : string.Empty;
                    var schema = tool.TryGetProperty("inputSchema", out var s) && s.ValueKind == JsonValueKind.Object ? s.GetRawText() : "{\"type\":\"object\",\"properties\":{}}";
                    var readOnly = tool.TryGetProperty("annotations", out var an) && an.TryGetProperty("readOnlyHint", out var ro) && ro.ValueKind == JsonValueKind.True;
                    list.Add((name, new ChatTool(name, description, schema), readOnly));
                }
            }
        }

        return list;
    }

    /// <summary>Gọi một công cụ; gộp các khối chữ trong kết quả thành một chuỗi.</summary>
    public async Task<string> CallAsync(string tool, string argumentsJson, CancellationToken cancel)
    {
        var arguments = Parse(argumentsJson) ?? new JsonObject();
        var result = await RequestAsync("tools/call", new JsonObject { ["name"] = tool, ["arguments"] = arguments }, cancel);
        return Render(result);
    }

    private async Task ReadLoopAsync(StreamReader output)
    {
        try
        {
            while (await output.ReadLineAsync() is { } line)
            {
                if (line.Length == 0)
                {
                    continue;
                }

                JsonElement root;
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    root = doc.RootElement.Clone();
                }
                catch (JsonException)
                {
                    continue;
                }

                if (root.TryGetProperty("id", out var idNode) && idNode.ValueKind == JsonValueKind.Number && idNode.TryGetInt32(out var id) && _pending.TryRemove(id, out var waiter))
                {
                    if (root.TryGetProperty("error", out var error))
                    {
                        waiter.TrySetException(new ChatModelException(ErrorText(error)));
                    }
                    else
                    {
                        waiter.TrySetResult(root.TryGetProperty("result", out var value) ? value : default);
                    }
                }
            }
        }
        catch
        {
            // tiến trình đã kết thúc
        }

        foreach (var waiter in _pending.Values)
        {
            waiter.TrySetException(new ChatModelException($"Máy chủ MCP '{config.Name}' đã ngắt kết nối."));
        }

        _pending.Clear();
    }

    private async Task<JsonElement> RequestAsync(string method, JsonNode? parameters, CancellationToken cancel)
    {
        var id = Interlocked.Increment(ref _id);
        var waiter = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = waiter;
        var message = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method };
        if (parameters is not null)
        {
            message["params"] = parameters;
        }

        await WriteAsync(message);
        using var registration = cancel.Register(() =>
        {
            if (_pending.TryRemove(id, out var cancelled))
            {
                cancelled.TrySetCanceled(cancel);
            }
        });
        return await waiter.Task;
    }

    private async Task WriteAsync(JsonNode message)
    {
        var line = message.ToJsonString();
        await _write.WaitAsync();
        try
        {
            if (_process is { HasExited: false })
            {
                await _process.StandardInput.WriteAsync(line + "\n");
                await _process.StandardInput.FlushAsync();
            }
        }
        finally
        {
            _write.Release();
        }
    }

    private static string Render(JsonElement result)
    {
        var builder = new StringBuilder();
        if (result.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array)
        {
            foreach (var block in content.EnumerateArray())
            {
                var type = block.TryGetProperty("type", out var ty) ? ty.GetString() : null;
                if (type == "text" && block.TryGetProperty("text", out var text))
                {
                    builder.AppendLine(text.GetString());
                }
                else
                {
                    builder.AppendLine($"[{type ?? "nội dung"}]");
                }
            }
        }

        var rendered = builder.ToString().Trim();
        if (result.TryGetProperty("isError", out var isError) && isError.ValueKind == JsonValueKind.True)
        {
            return "Lỗi từ công cụ: " + rendered;
        }

        return rendered.Length == 0 ? "Xong." : rendered;
    }

    private static string ErrorText(JsonElement error) =>
        error.TryGetProperty("message", out var message) ? message.GetString() ?? "lỗi không rõ" : "lỗi không rõ";

    private static JsonNode? Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonNode.Parse(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_process is { HasExited: false })
            {
                _process.Kill(entireProcessTree: true);
                await _process.WaitForExitAsync();
            }
        }
        catch
        {
            // kệ: đang dọn dẹp
        }

        _process?.Dispose();
    }
}
