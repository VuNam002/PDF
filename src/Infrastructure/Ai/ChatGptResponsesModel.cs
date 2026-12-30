using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PdfTricc.Application.Common.Ai;

namespace PdfTricc.Infrastructure.Ai;

/// <summary>
/// Gọi ChatGPT bằng tài khoản đăng nhập (gói Plus/Pro) qua Responses API của backend ChatGPT, như Codex CLI.
/// THỬ NGHIỆM: endpoint/định dạng có thể sai hoặc bị Anthropic—OpenAI đổi. <see cref="AiConfig.ApiKey"/> là access token; account id nằm trong <see cref="AiConfig.BaseUrl"/>.
/// </summary>
internal sealed class ChatGptResponsesModel(HttpClient http, AiConfig config) : IChatModel
{
    private const string Endpoint = "https://chatgpt.com/backend-api/codex/responses";

    public async IAsyncEnumerable<ChatEvent> StreamAsync(string system, IReadOnlyList<ChatMessage> messages, IReadOnlyList<ChatTool> tools, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var model = await ResolveModelAsync(cancellationToken);
        var root = new JsonObject
        {
            ["model"] = model,
            ["instructions"] = system,
            ["input"] = BuildInput(messages),
            ["stream"] = true,
            ["store"] = false,
        };
        if (tools.Count > 0)
        {
            root["tools"] = BuildTools(tools);
            root["tool_choice"] = "auto";
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint)
        {
            Content = new StringContent(root.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", config.ApiKey);
        request.Headers.TryAddWithoutValidation("OpenAI-Beta", "responses=experimental");
        request.Headers.TryAddWithoutValidation("originator", "codex_cli_rs");
        request.Headers.TryAddWithoutValidation("session_id", Guid.NewGuid().ToString());
        if (!string.IsNullOrEmpty(config.BaseUrl))
        {
            request.Headers.TryAddWithoutValidation("chatgpt-account-id", config.BaseUrl);
        }

        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));

        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        ChatGptQuota.Read(response.Headers); // có cả khi bị từ chối vì hết hạn mức
        if (!response.IsSuccessStatusCode)
        {
            var detail = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new ChatModelException($"Gọi ChatGPT (đăng nhập) thất bại ({(int)response.StatusCode}). {Trim(detail)}");
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(stream);
        var calls = new Dictionary<string, (string CallId, string Name, StringBuilder Args)>();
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
                value = Handle(data, calls, out error);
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

    private static ChatEvent? Handle(string data, Dictionary<string, (string CallId, string Name, StringBuilder Args)> calls, out string? error)
    {
        error = null;
        using var doc = JsonDocument.Parse(data);
        var root = doc.RootElement;
        var type = root.TryGetProperty("type", out var t) ? t.GetString() : null;
        switch (type)
        {
            case "response.output_text.delta" when root.TryGetProperty("delta", out var delta):
                return new ChatTextDelta(delta.GetString() ?? string.Empty);

            case "response.output_item.added" when root.TryGetProperty("item", out var item) && item.TryGetProperty("type", out var it) && it.GetString() == "function_call":
                var key = item.TryGetProperty("id", out var id) ? id.GetString() ?? string.Empty : string.Empty;
                var callId = item.TryGetProperty("call_id", out var c) ? c.GetString() ?? key : key;
                var name = item.TryGetProperty("name", out var n) ? n.GetString() ?? string.Empty : string.Empty;
                calls[key] = (callId, name, new StringBuilder());
                return null;

            case "response.function_call_arguments.delta" when root.TryGetProperty("item_id", out var itemId) && calls.TryGetValue(itemId.GetString() ?? string.Empty, out var slot):
                slot.Args.Append(root.TryGetProperty("delta", out var d) ? d.GetString() : null);
                return null;

            case "response.output_item.done" when root.TryGetProperty("item", out var done) && done.TryGetProperty("type", out var dt) && dt.GetString() == "function_call":
                var doneKey = done.TryGetProperty("id", out var di) ? di.GetString() ?? string.Empty : string.Empty;
                if (calls.Remove(doneKey, out var finished))
                {
                    var args = finished.Args.Length > 0 ? finished.Args.ToString() : (done.TryGetProperty("arguments", out var a) ? a.GetString() ?? "{}" : "{}");
                    return new ChatToolRequest(new ToolCall(finished.CallId, finished.Name, args));
                }

                return null;

            case "response.failed" when root.TryGetProperty("response", out var failed) && failed.TryGetProperty("error", out var err):
                error = err.TryGetProperty("message", out var m) ? m.GetString() ?? "Lỗi không rõ." : "Lỗi không rõ.";
                return null;

            case "error":
                error = root.TryGetProperty("message", out var em) ? em.GetString() ?? "Lỗi không rõ." : "Lỗi không rõ.";
                return null;

            default:
                return null;
        }
    }

    private static JsonArray BuildTools(IReadOnlyList<ChatTool> tools)
    {
        var array = new JsonArray();
        foreach (var tool in tools)
        {
            array.Add(new JsonObject
            {
                ["type"] = "function",
                ["name"] = tool.Name,
                ["description"] = tool.Description,
                ["parameters"] = Parse(tool.ParametersJson) ?? new JsonObject { ["type"] = "object" },
            });
        }

        return array;
    }

    private static JsonArray BuildInput(IReadOnlyList<ChatMessage> messages)
    {
        var array = new JsonArray();
        foreach (var message in messages)
        {
            if (message.Results is { Count: > 0 })
            {
                foreach (var result in message.Results)
                {
                    array.Add(new JsonObject { ["type"] = "function_call_output", ["call_id"] = result.Id, ["output"] = result.Content });
                }

                continue;
            }

            if (message.Role == ChatRole.Assistant)
            {
                if (message.Text.Length > 0)
                {
                    array.Add(Message("assistant", "output_text", message.Text));
                }

                if (message.Calls is { Count: > 0 })
                {
                    foreach (var call in message.Calls)
                    {
                        array.Add(new JsonObject
                        {
                            ["type"] = "function_call",
                            ["call_id"] = call.Id,
                            ["name"] = call.Name,
                            ["arguments"] = string.IsNullOrEmpty(call.ArgumentsJson) ? "{}" : call.ArgumentsJson,
                        });
                    }
                }

                continue;
            }

            var said = Message("user", "input_text", message.Content);
            foreach (var (label, picture) in message.Pictures)
            {
                said["content"]!.AsArray().Add(new JsonObject { ["type"] = "input_text", ["text"] = label });
                said["content"]!.AsArray().Add(new JsonObject { ["type"] = "input_image", ["image_url"] = "data:image/jpeg;base64," + Convert.ToBase64String(picture) });
            }

            array.Add(said);
        }

        return array;
    }

    private static JsonObject Message(string role, string contentType, string text) => new()
    {
        ["type"] = "message",
        ["role"] = role,
        ["content"] = new JsonArray { new JsonObject { ["type"] = contentType, ["text"] = text } },
    };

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

    // Tài khoản ChatGPT qua Codex chỉ chấp nhận model họ gpt-5/codex, KHÔNG dùng được gpt-4o.
    // Nếu model đang chọn không phải loại đó thì tự dùng gpt-5.
    // Model của tài khoản ChatGPT (qua Codex) là slug RIÊNG theo tài khoản và đổi theo thời gian,
    // nên không thể hard-code. Phải hỏi danh mục model của chính tài khoản rồi dùng slug mặc định.
    private const string ClientVersion = "1.0.0";
    private static readonly Dictionary<string, string> ResolvedModels = new();

    private async Task<string> ResolveModelAsync(CancellationToken cancel)
    {
        var account = config.BaseUrl ?? string.Empty;
        lock (ResolvedModels)
        {
            if (ResolvedModels.TryGetValue(account, out var cached))
            {
                return cached;
            }
        }

        var picked = await FetchModelAsync(account, cancel) ?? Fallback();
        lock (ResolvedModels)
        {
            ResolvedModels[account] = picked;
        }

        return picked;
    }

    private async Task<string?> FetchModelAsync(string account, CancellationToken cancel)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"https://chatgpt.com/backend-api/codex/models?client_version={ClientVersion}");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", config.ApiKey);
            request.Headers.TryAddWithoutValidation("originator", "codex_cli_rs");
            if (!string.IsNullOrEmpty(account))
            {
                request.Headers.TryAddWithoutValidation("chatgpt-account-id", account);
            }

            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            using var response = await http.SendAsync(request, cancel);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancel));
            if (!doc.RootElement.TryGetProperty("models", out var models) || models.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            string? first = null;
            string? preferred = null;
            foreach (var entry in models.EnumerateArray())
            {
                var slug = entry.TryGetProperty("slug", out var s) ? s.GetString()
                    : entry.TryGetProperty("id", out var i) ? i.GetString() : null;
                if (string.IsNullOrEmpty(slug))
                {
                    continue;
                }

                if (entry.TryGetProperty("visibility", out var v) && string.Equals(v.GetString(), "hide", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                first ??= slug;
                if (entry.TryGetProperty("is_default", out var d) && d.ValueKind == JsonValueKind.True)
                {
                    preferred = slug;
                }
            }

            return preferred ?? first;
        }
        catch
        {
            return null;
        }
    }

    private string Fallback()
    {
        var model = config.Model ?? string.Empty;
        return model.Contains("codex", StringComparison.OrdinalIgnoreCase) || model.StartsWith("gpt-5", StringComparison.OrdinalIgnoreCase)
            ? model
            : "gpt-5-codex";
    }

    private static string Trim(string text) => text.Length > 300 ? text[..300] : text;
}
