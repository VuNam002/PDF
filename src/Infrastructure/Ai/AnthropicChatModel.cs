using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PdfTricc.Application.Common.Ai;

namespace PdfTricc.Infrastructure.Ai;

internal sealed class AnthropicChatModel(HttpClient http, AiConfig config) : IChatModel
{
    private const string Version = "2023-06-01";

    public async IAsyncEnumerable<ChatEvent> StreamAsync(string system, IReadOnlyList<ChatMessage> messages, IReadOnlyList<ChatTool> tools, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var baseUrl = string.IsNullOrWhiteSpace(config.BaseUrl) ? "https://api.anthropic.com" : config.BaseUrl!.TrimEnd('/');
        var root = new JsonObject
        {
            ["model"] = config.Model,
            ["max_tokens"] = 4096,
            ["stream"] = true,
            ["system"] = config.OAuth ? "You are Claude Code, Anthropic's official CLI for Claude.\n\n" + system : system,
            ["messages"] = BuildMessages(messages),
        };
        if (tools.Count > 0)
        {
            root["tools"] = BuildTools(tools);
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/v1/messages")
        {
            Content = new StringContent(root.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        if (config.OAuth)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", config.ApiKey);
            request.Headers.TryAddWithoutValidation("anthropic-beta", "oauth-2025-04-20");
        }
        else
        {
            request.Headers.TryAddWithoutValidation("x-api-key", config.ApiKey);
        }

        request.Headers.TryAddWithoutValidation("anthropic-version", Version);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));

        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var detail = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new ChatModelException(Explain(response.StatusCode, detail));
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(stream);
        var pending = new Dictionary<int, (string Id, string Name, StringBuilder Json)>();
        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            if (!line.StartsWith("data:", StringComparison.Ordinal))
            {
                continue;
            }

            var data = line[5..].Trim();
            if (data.Length == 0 || data == "[DONE]")
            {
                continue;
            }

            ChatEvent? value = null;
            string? error = null;
            try
            {
                value = Handle(data, pending, out error);
            }
            catch (JsonException)
            {
                value = null;
            }

            if (error is not null)
            {
                throw new ChatModelException(error);
            }

            if (value is not null)
            {
                yield return value;
            }
        }
    }

    private static ChatEvent? Handle(string data, Dictionary<int, (string Id, string Name, StringBuilder Json)> pending, out string? error)
    {
        error = null;
        using var doc = JsonDocument.Parse(data);
        var root = doc.RootElement;
        var type = root.TryGetProperty("type", out var t) ? t.GetString() : null;
        switch (type)
        {
            case "content_block_start" when root.TryGetProperty("content_block", out var block) && block.TryGetProperty("type", out var bt) && bt.GetString() == "tool_use":
                pending[Index(root)] = (block.GetProperty("id").GetString() ?? string.Empty, block.GetProperty("name").GetString() ?? string.Empty, new StringBuilder());
                return null;

            case "content_block_delta" when root.TryGetProperty("delta", out var delta):
                var kind = delta.TryGetProperty("type", out var dt) ? dt.GetString() : null;
                if (kind == "text_delta" && delta.TryGetProperty("text", out var text))
                {
                    return new ChatTextDelta(text.GetString() ?? string.Empty);
                }

                if (kind == "input_json_delta" && delta.TryGetProperty("partial_json", out var part) && pending.TryGetValue(Index(root), out var acc))
                {
                    acc.Json.Append(part.GetString());
                }

                return null;

            case "content_block_stop" when pending.Remove(Index(root), out var call):
                var json = call.Json.Length > 0 ? call.Json.ToString() : "{}";
                return new ChatToolRequest(new ToolCall(call.Id, call.Name, json));

            case "error" when root.TryGetProperty("error", out var err):
                error = err.TryGetProperty("message", out var message) ? message.GetString() ?? "Lỗi không rõ." : "Lỗi không rõ.";
                return null;

            default:
                return null;
        }
    }

    private static int Index(JsonElement root) => root.TryGetProperty("index", out var i) ? i.GetInt32() : 0;

    private static JsonArray BuildTools(IReadOnlyList<ChatTool> tools)
    {
        var array = new JsonArray();
        foreach (var tool in tools)
        {
            array.Add(new JsonObject
            {
                ["name"] = tool.Name,
                ["description"] = tool.Description,
                ["input_schema"] = Parse(tool.ParametersJson) ?? new JsonObject { ["type"] = "object" },
            });
        }

        return array;
    }

    private static JsonArray BuildMessages(IReadOnlyList<ChatMessage> messages)
    {
        var array = new JsonArray();
        foreach (var message in messages)
        {
            array.Add(new JsonObject
            {
                ["role"] = message.Role == ChatRole.Assistant ? "assistant" : "user",
                ["content"] = Content(message),
            });
        }

        return array;
    }

    private static JsonNode Content(ChatMessage message)
    {
        if (message.Results is { Count: > 0 })
        {
            var blocks = new JsonArray();
            foreach (var result in message.Results)
            {
                var block = new JsonObject { ["type"] = "tool_result", ["tool_use_id"] = result.Id, ["content"] = result.Content };
                if (result.IsError)
                {
                    block["is_error"] = true;
                }

                blocks.Add(block);
            }

            return blocks;
        }

        if (message.Role == ChatRole.Assistant && message.Calls is { Count: > 0 })
        {
            var blocks = new JsonArray();
            if (!string.IsNullOrEmpty(message.Text))
            {
                blocks.Add(new JsonObject { ["type"] = "text", ["text"] = message.Text });
            }

            foreach (var call in message.Calls)
            {
                blocks.Add(new JsonObject { ["type"] = "tool_use", ["id"] = call.Id, ["name"] = call.Name, ["input"] = Parse(call.ArgumentsJson) ?? new JsonObject() });
            }

            return blocks;
        }

        if (message.Files.Count == 0)
        {
            return message.Text;
        }

        var parts = new JsonArray();
        foreach (var (label, picture) in message.Pictures)
        {
            parts.Add(new JsonObject { ["type"] = "text", ["text"] = label });
            parts.Add(new JsonObject { ["type"] = "image", ["source"] = new JsonObject { ["type"] = "base64", ["media_type"] = "image/jpeg", ["data"] = Convert.ToBase64String(picture) } });
        }

        parts.Add(new JsonObject { ["type"] = "text", ["text"] = message.Content });
        return parts;
    }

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

    private static string Explain(System.Net.HttpStatusCode code, string detail)
    {
        var message = (int)code switch
        {
            401 => "Khóa API không đúng. Kiểm tra lại trong Cài đặt.",
            404 => "Không tìm thấy model. Kiểm tra tên model trong Cài đặt.",
            429 => "Gửi quá nhiều, hoặc hết hạn mức. Thử lại sau.",
            >= 500 => "Máy chủ Anthropic đang lỗi. Thử lại sau.",
            _ => $"Gọi Claude thất bại ({(int)code}).",
        };

        var reason = Reason(detail);
        return reason is null ? message : $"{message} ({reason})";
    }

    private static string? Reason(string detail)
    {
        try
        {
            using var doc = JsonDocument.Parse(detail);
            return doc.RootElement.TryGetProperty("error", out var err) && err.TryGetProperty("message", out var msg) ? msg.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
