using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PdfTricc.Application.Common.Ai;

namespace PdfTricc.Infrastructure.Ai;

/// <summary>Gọi Gemini bằng khóa API (giao thức generateContent).</summary>
internal sealed class GeminiModel(HttpClient http, AiConfig config) : IChatModel
{
    private const string KeyBase = "https://generativelanguage.googleapis.com/v1beta";

    public async IAsyncEnumerable<ChatEvent> StreamAsync(string system, IReadOnlyList<ChatMessage> messages, IReadOnlyList<ChatTool> tools, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var requestBody = new JsonObject
        {
            ["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray { new JsonObject { ["text"] = system } } },
            ["contents"] = BuildContents(messages),
        };
        if (tools.Count > 0)
        {
            requestBody["tools"] = new JsonArray { new JsonObject { ["functionDeclarations"] = BuildFunctions(tools) } };
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, $"{KeyBase}/models/{config.Model}:streamGenerateContent?alt=sse")
        {
            Content = new StringContent(requestBody.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("x-goog-api-key", config.ApiKey);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));

        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var detail = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new ChatModelException(Explain((int)response.StatusCode, detail));
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(stream);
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

            List<ChatEvent>? events = null;
            try
            {
                events = Handle(data);
            }
            catch (JsonException)
            {
                events = null;
            }

            if (events is not null)
            {
                foreach (var value in events)
                {
                    yield return value;
                }
            }
        }
    }

    /// <summary>Đổi lỗi của Google thành lời dễ hiểu.</summary>
    private string Explain(int status, string detail)
    {
        var message = detail;
        try
        {
            using var doc = JsonDocument.Parse(detail);
            message = doc.RootElement.GetProperty("error").GetProperty("message").GetString() ?? detail;
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            // không phải JSON lỗi quen thuộc: hiện nguyên văn
        }

        return status switch
        {
            400 when message.Contains("API key", StringComparison.OrdinalIgnoreCase) => "Khóa API Gemini không đúng. Lấy khóa ở aistudio.google.com rồi dán lại trong Cài đặt.",
            401 or 403 => "Google từ chối khóa API Gemini này. Kiểm tra lại khóa ở aistudio.google.com. " + Trim(message),
            404 => $"Google không còn model {config.Model}. Chọn model khác trong Cài đặt.",
            429 => "Đã hết lượt dùng Gemini của khóa này. Chờ một lúc hoặc chọn model khác. " + Trim(message),
            _ => $"Gọi Gemini thất bại ({status}). {Trim(message)}",
        };
    }

    private static List<ChatEvent> Handle(string data)
    {
        var events = new List<ChatEvent>();
        using var doc = JsonDocument.Parse(data);
        var root = doc.RootElement;
        if (!root.TryGetProperty("candidates", out var candidates) || candidates.ValueKind != JsonValueKind.Array || candidates.GetArrayLength() == 0)
        {
            return events;
        }

        if (!candidates[0].TryGetProperty("content", out var content) || !content.TryGetProperty("parts", out var parts) || parts.ValueKind != JsonValueKind.Array)
        {
            return events;
        }

        foreach (var part in parts.EnumerateArray())
        {
            if (part.TryGetProperty("thought", out var thought) && thought.ValueKind == JsonValueKind.True)
            {
                continue; // phần suy nghĩ, không phải câu trả lời
            }

            if (part.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String)
            {
                events.Add(new ChatTextDelta(text.GetString() ?? string.Empty));
            }
            else if (part.TryGetProperty("functionCall", out var call) && call.TryGetProperty("name", out var name))
            {
                var arguments = call.TryGetProperty("args", out var args) ? args.GetRawText() : "{}";
                var toolName = name.GetString() ?? string.Empty;
                var signature = part.TryGetProperty("thoughtSignature", out var sign) ? sign.GetString() : null;
                events.Add(new ChatToolRequest(new ToolCall(toolName, toolName, arguments, signature))); // Gemini không có call id: dùng tên
            }
        }

        return events;
    }

    private static JsonArray BuildFunctions(IReadOnlyList<ChatTool> tools)
    {
        var array = new JsonArray();
        foreach (var tool in tools)
        {
            array.Add(new JsonObject
            {
                ["name"] = tool.Name,
                ["description"] = tool.Description,
                ["parameters"] = Parse(tool.ParametersJson) ?? new JsonObject { ["type"] = "object" },
            });
        }

        return array;
    }

    private static JsonArray BuildContents(IReadOnlyList<ChatMessage> messages)
    {
        var array = new JsonArray();
        foreach (var message in messages)
        {
            if (message.Results is { Count: > 0 })
            {
                var parts = new JsonArray();
                foreach (var result in message.Results)
                {
                    parts.Add(new JsonObject
                    {
                        ["functionResponse"] = new JsonObject
                        {
                            ["name"] = result.Id, // với Gemini, Id chính là tên hàm
                            ["response"] = new JsonObject { ["result"] = result.Content },
                        },
                    });
                }

                array.Add(new JsonObject { ["role"] = "user", ["parts"] = parts });
                continue;
            }

            if (message.Role == ChatRole.Assistant)
            {
                var parts = new JsonArray();
                if (message.Text.Length > 0)
                {
                    parts.Add(new JsonObject { ["text"] = message.Text });
                }

                if (message.Calls is { Count: > 0 })
                {
                    foreach (var call in message.Calls)
                    {
                        var part = new JsonObject
                        {
                            ["functionCall"] = new JsonObject { ["name"] = call.Name, ["args"] = Parse(call.ArgumentsJson) ?? new JsonObject() },
                        };
                        if (call.Signature is not null)
                        {
                            part["thoughtSignature"] = call.Signature; // Gemini 3 trở lên báo lỗi nếu thiếu
                        }

                        parts.Add(part);
                    }
                }

                array.Add(new JsonObject { ["role"] = "model", ["parts"] = parts });
                continue;
            }

            var said = new JsonArray();
            foreach (var (label, picture) in message.Pictures)
            {
                said.Add(new JsonObject { ["text"] = label });
                said.Add(new JsonObject { ["inlineData"] = new JsonObject { ["mimeType"] = "image/jpeg", ["data"] = Convert.ToBase64String(picture) } });
            }

            said.Add(new JsonObject { ["text"] = message.Content });
            array.Add(new JsonObject { ["role"] = "user", ["parts"] = said });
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

    private static string Trim(string text) => text.Length > 300 ? text[..300] : text;
}
