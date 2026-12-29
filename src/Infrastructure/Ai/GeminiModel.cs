using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PdfTricc.Application.Common.Ai;

namespace PdfTricc.Infrastructure.Ai;

/// <summary>
/// Gọi Gemini bằng giao thức generateContent. Hai đường: bằng khóa (API chính thức) hoặc bằng đăng nhập Google (Code Assist, như Gemini CLI).
/// Đường đăng nhập là THỬ NGHIỆM: endpoint/onboarding có thể sai hoặc bị đổi.
/// </summary>
internal sealed class GeminiModel(HttpClient http, AiConfig config) : IChatModel
{
    private const string KeyBase = "https://generativelanguage.googleapis.com/v1beta";
    private const string CodeAssist = "https://cloudcode-pa.googleapis.com/v1internal";

    private static readonly ConcurrentDictionary<string, string> Projects = new();

    private readonly string sessionId = Guid.NewGuid().ToString();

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

        using var request = await BuildRequestAsync(requestBody, cancellationToken);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));

        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var detail = await response.Content.ReadAsStringAsync(cancellationToken);
            var hint = config.OAuth && (int)response.StatusCode is 401 or 403
                ? " — Tài khoản Google này chưa dùng được Gemini Code Assist. Cách chắc ăn: lấy khóa miễn phí ở aistudio.google.com rồi chọn Gemini (bằng khóa) trong Cài đặt."
                : string.Empty;
            throw new ChatModelException($"Gọi Gemini thất bại ({(int)response.StatusCode}).{hint} {Trim(detail)}");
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

    private async Task<HttpRequestMessage> BuildRequestAsync(JsonObject requestBody, CancellationToken cancel)
    {
        if (config.OAuth)
        {
            var project = await EnsureProjectAsync(cancel);
            requestBody["session_id"] = sessionId; // khớp Gemini CLI (nằm trong request)
            var body = new JsonObject
            {
                ["model"] = config.Model,
                ["user_prompt_id"] = Guid.NewGuid().ToString(), // Gemini CLI luôn gửi, bắt buộc với Code Assist
                ["request"] = requestBody,
            };
            if (!string.IsNullOrEmpty(project))
            {
                body["project"] = project;
            }

            return new HttpRequestMessage(HttpMethod.Post, $"{CodeAssist}:streamGenerateContent?alt=sse")
            {
                Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
                Headers = { Authorization = new AuthenticationHeaderValue("Bearer", config.ApiKey) },
            };
        }

        var url = $"{KeyBase}/models/{config.Model}:streamGenerateContent?alt=sse&key={Uri.EscapeDataString(config.ApiKey)}";
        return new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(requestBody.ToJsonString(), Encoding.UTF8, "application/json"),
        };
    }

    /// <summary>Hỏi Code Assist xem tài khoản gắn với dự án nào; nếu chưa có thì tự đăng ký gói miễn phí (onboard). Best-effort như Gemini CLI.</summary>
    private async Task<string?> EnsureProjectAsync(CancellationToken cancel)
    {
        if (Projects.TryGetValue(config.ApiKey, out var cached))
        {
            return cached;
        }

        var load = await PostCodeAssistAsync("loadCodeAssist", new JsonObject { ["metadata"] = Meta() }, cancel);
        var project = ProjectOf(load, "cloudaicompanionProject");
        if (project is null)
        {
            string? tier = load.TryGetProperty("currentTier", out var ct) ? ProjectOf(ct, "id") : null;
            if (tier is null && load.TryGetProperty("allowedTiers", out var tiers) && tiers.ValueKind == JsonValueKind.Array)
            {
                foreach (var t in tiers.EnumerateArray())
                {
                    if (t.TryGetProperty("isDefault", out var def) && def.ValueKind == JsonValueKind.True)
                    {
                        tier = t.TryGetProperty("id", out var tid) ? tid.GetString() : null;
                        break;
                    }
                }
            }

            project = await OnboardAsync(tier ?? "free-tier", cancel);
        }

        if (!string.IsNullOrEmpty(project))
        {
            Projects[config.ApiKey] = project!;
            return project;
        }

        return null;
    }

    private async Task<string?> OnboardAsync(string tier, CancellationToken cancel)
    {
        for (var attempt = 0; attempt < 6; attempt++)
        {
            var op = await PostCodeAssistAsync("onboardUser", new JsonObject { ["tierId"] = tier, ["metadata"] = Meta() }, cancel);
            if (op.TryGetProperty("done", out var done) && done.ValueKind == JsonValueKind.True)
            {
                return op.TryGetProperty("response", out var resp) ? ProjectOf(resp, "cloudaicompanionProject") : null;
            }

            await Task.Delay(2000, cancel);
        }

        return null;
    }

    private async Task<JsonElement> PostCodeAssistAsync(string method, JsonNode body, CancellationToken cancel)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{CodeAssist}:{method}")
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", config.ApiKey) },
        };
        using var response = await http.SendAsync(request, cancel);
        var text = await response.Content.ReadAsStringAsync(cancel);
        if (!response.IsSuccessStatusCode)
        {
            throw new ChatModelException($"Code Assist {method} lỗi ({(int)response.StatusCode}). {TrimLong(text)}");
        }

        using var doc = JsonDocument.Parse(text);
        return doc.RootElement.Clone();
    }

    private static JsonObject Meta() => new() { ["ideType"] = "IDE_UNSPECIFIED", ["platform"] = "PLATFORM_UNSPECIFIED", ["pluginType"] = "GEMINI" };

    private static string? ProjectOf(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Object => value.TryGetProperty("id", out var id) ? id.GetString() : null,
            _ => null,
        };
    }

    private List<ChatEvent> Handle(string data)
    {
        var events = new List<ChatEvent>();
        using var doc = JsonDocument.Parse(data);
        var root = doc.RootElement;
        if (root.TryGetProperty("response", out var wrapped))
        {
            root = wrapped; // Code Assist bọc kết quả trong "response"
        }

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
            if (part.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String)
            {
                events.Add(new ChatTextDelta(text.GetString() ?? string.Empty));
            }
            else if (part.TryGetProperty("functionCall", out var call) && call.TryGetProperty("name", out var name))
            {
                var arguments = call.TryGetProperty("args", out var args) ? args.GetRawText() : "{}";
                var toolName = name.GetString() ?? string.Empty;
                events.Add(new ChatToolRequest(new ToolCall(toolName, toolName, arguments))); // Gemini không có call id: dùng tên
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
                        parts.Add(new JsonObject
                        {
                            ["functionCall"] = new JsonObject { ["name"] = call.Name, ["args"] = Parse(call.ArgumentsJson) ?? new JsonObject() },
                        });
                    }
                }

                array.Add(new JsonObject { ["role"] = "model", ["parts"] = parts });
                continue;
            }

            array.Add(new JsonObject { ["role"] = "user", ["parts"] = new JsonArray { new JsonObject { ["text"] = message.Text } } });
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

    private static string TrimLong(string text) => text.Length > 1500 ? text[..1500] : text;
}
