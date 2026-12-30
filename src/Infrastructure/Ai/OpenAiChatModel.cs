using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PdfTricc.Application.Common.Ai;

namespace PdfTricc.Infrastructure.Ai;

/// <summary>Trò chuyện theo giao thức OpenAI Chat Completions. Dùng cho OpenAI và cho Ollama (endpoint tương thích /v1). Có gọi công cụ.</summary>
internal sealed class OpenAiChatModel(HttpClient http, AiConfig config) : IChatModel
{
    public async IAsyncEnumerable<ChatEvent> StreamAsync(string system, IReadOnlyList<ChatMessage> messages, IReadOnlyList<ChatTool> tools, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var baseUrl = string.IsNullOrWhiteSpace(config.BaseUrl) ? "https://api.openai.com/v1" : config.BaseUrl!.TrimEnd('/');
        var root = new JsonObject
        {
            ["model"] = config.Model,
            ["stream"] = true,
            ["messages"] = BuildMessages(system, messages),
        };
        if (tools.Count > 0)
        {
            root["tools"] = BuildTools(tools);
            root["tool_choice"] = "auto";
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/chat/completions")
        {
            Content = new StringContent(root.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        if (!string.IsNullOrEmpty(config.ApiKey))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", config.ApiKey);
        }

        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));

        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var detail = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new ChatModelException(Explain(response.StatusCode, detail));
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(stream);
        var calls = new SortedDictionary<int, (StringBuilder Id, StringBuilder Name, StringBuilder Args)>();
        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            if (!line.StartsWith("data:", StringComparison.Ordinal))
            {
                continue;
            }

            var data = line[5..].Trim();
            if (data.Length == 0)
            {
                continue;
            }

            if (data == "[DONE]")
            {
                break;
            }

            string? text = null;
            string? error = null;
            try
            {
                text = Handle(data, calls, out error);
            }
            catch (JsonException)
            {
                text = null;
            }

            if (error is not null)
            {
                throw new ChatModelException(error);
            }

            if (text is not null)
            {
                yield return new ChatTextDelta(text);
            }
        }

        foreach (var (_, call) in calls)
        {
            var arguments = call.Args.Length > 0 ? call.Args.ToString() : "{}";
            yield return new ChatToolRequest(new ToolCall(call.Id.ToString(), call.Name.ToString(), arguments));
        }
    }

    private static string? Handle(string data, SortedDictionary<int, (StringBuilder Id, StringBuilder Name, StringBuilder Args)> calls, out string? error)
    {
        error = null;
        using var doc = JsonDocument.Parse(data);
        var root = doc.RootElement;
        if (root.TryGetProperty("error", out var err))
        {
            error = err.ValueKind == JsonValueKind.String ? err.GetString() : err.TryGetProperty("message", out var m) ? m.GetString() : "Lỗi không rõ.";
            return null;
        }

        if (!root.TryGetProperty("choices", out var choices) || choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() == 0)
        {
            return null;
        }

        var choice = choices[0];
        if (!choice.TryGetProperty("delta", out var delta))
        {
            return null;
        }

        if (delta.TryGetProperty("tool_calls", out var toolCalls) && toolCalls.ValueKind == JsonValueKind.Array)
        {
            foreach (var call in toolCalls.EnumerateArray())
            {
                var index = call.TryGetProperty("index", out var i) && i.TryGetInt32(out var n) ? n : 0;
                if (!calls.TryGetValue(index, out var slot))
                {
                    slot = (new StringBuilder(), new StringBuilder(), new StringBuilder());
                    calls[index] = slot;
                }

                if (call.TryGetProperty("id", out var id) && id.GetString() is { Length: > 0 } idText && slot.Id.Length == 0)
                {
                    slot.Id.Append(idText);
                }

                if (call.TryGetProperty("function", out var function))
                {
                    if (function.TryGetProperty("name", out var name) && name.GetString() is { Length: > 0 } nameText)
                    {
                        slot.Name.Append(nameText);
                    }

                    if (function.TryGetProperty("arguments", out var args) && args.GetString() is { } argsText)
                    {
                        slot.Args.Append(argsText);
                    }
                }
            }
        }

        return delta.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.String ? content.GetString() : null;
    }

    private static JsonArray BuildTools(IReadOnlyList<ChatTool> tools)
    {
        var array = new JsonArray();
        foreach (var tool in tools)
        {
            array.Add(new JsonObject
            {
                ["type"] = "function",
                ["function"] = new JsonObject
                {
                    ["name"] = tool.Name,
                    ["description"] = tool.Description,
                    ["parameters"] = Parse(tool.ParametersJson) ?? new JsonObject { ["type"] = "object" },
                },
            });
        }

        return array;
    }

    private JsonArray BuildMessages(string system, IReadOnlyList<ChatMessage> messages)
    {
        var array = new JsonArray { new JsonObject { ["role"] = "system", ["content"] = system } };
        foreach (var message in messages)
        {
            if (message.Results is { Count: > 0 })
            {
                foreach (var result in message.Results)
                {
                    array.Add(new JsonObject { ["role"] = "tool", ["tool_call_id"] = result.Id, ["content"] = result.Content });
                }

                continue;
            }

            if (message.Role == ChatRole.Assistant)
            {
                var assistant = new JsonObject { ["role"] = "assistant", ["content"] = message.Text.Length > 0 ? message.Text : null };
                if (message.Calls is { Count: > 0 })
                {
                    var toolCalls = new JsonArray();
                    foreach (var call in message.Calls)
                    {
                        toolCalls.Add(new JsonObject
                        {
                            ["id"] = call.Id,
                            ["type"] = "function",
                            ["function"] = new JsonObject { ["name"] = call.Name, ["arguments"] = string.IsNullOrEmpty(call.ArgumentsJson) ? "{}" : call.ArgumentsJson },
                        });
                    }

                    assistant["tool_calls"] = toolCalls;
                }

                array.Add(assistant);
                continue;
            }

            if (config.Provider != AiProvider.OpenAi || !message.Pictures.Any())
            {
                array.Add(new JsonObject { ["role"] = "user", ["content"] = message.Content }); // DeepSeek, Ollama chỉ nhận chữ
                continue;
            }

            var said = new JsonArray { new JsonObject { ["type"] = "text", ["text"] = message.Content } };
            foreach (var (label, picture) in message.Pictures)
            {
                said.Add(new JsonObject { ["type"] = "text", ["text"] = label });
                said.Add(new JsonObject { ["type"] = "image_url", ["image_url"] = new JsonObject { ["url"] = "data:image/jpeg;base64," + Convert.ToBase64String(picture) } });
            }

            array.Add(new JsonObject { ["role"] = "user", ["content"] = said });
        }

        return array;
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
            404 => "Không tìm thấy model, hoặc địa chỉ máy chủ sai. Kiểm tra tên model trong Cài đặt (với Ollama: đã tải model đó và Ollama đang chạy chưa).",
            429 => "Gửi quá nhiều, hoặc hết hạn mức. Thử lại sau.",
            >= 500 => "Máy chủ đang lỗi. Thử lại sau.",
            _ => $"Gọi model thất bại ({(int)code}).",
        };

        var reason = Reason(detail);
        return reason is null ? message : $"{message} ({reason})";
    }

    private static string? Reason(string detail)
    {
        try
        {
            using var doc = JsonDocument.Parse(detail);
            var error = doc.RootElement.TryGetProperty("error", out var e) ? e : default;
            return error.ValueKind switch
            {
                JsonValueKind.String => error.GetString(),
                JsonValueKind.Object => error.TryGetProperty("message", out var m) ? m.GetString() : null,
                _ => null,
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
