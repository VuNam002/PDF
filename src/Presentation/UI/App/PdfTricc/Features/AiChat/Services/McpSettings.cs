using System.Text.Json;
using PdfTricc.Application.Common.Ai;

namespace PdfTricc.Features.AiChat.Services;

/// <summary>Lưu cấu hình các máy chủ MCP dưới dạng JSON (giống claude_desktop_config.json), trong Preferences trên máy.</summary>
public static class McpSettings
{
    private const string Key = "McpConfigJson";

    public static event Action? Changed;

    public static string ConfigJson
    {
        get => Preferences.Default.Get(Key, string.Empty);
        set
        {
            Preferences.Default.Set(Key, value);
            Changed?.Invoke();
        }
    }

    /// <summary>Đọc danh sách máy chủ đã cấu hình; cấu hình hỏng thì trả về rỗng.</summary>
    public static IReadOnlyList<McpServerConfig> Load() => Parse(ConfigJson, out _);

    /// <summary>Phân tích JSON thành danh sách máy chủ. <paramref name="error"/> là lời báo lỗi thân thiện khi JSON sai.</summary>
    public static IReadOnlyList<McpServerConfig> Parse(string json, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        JsonElement servers;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                error = "Cần một đối tượng JSON.";
                return [];
            }

            if (root.TryGetProperty("mcpServers", out var byDesktop))
            {
                servers = byDesktop;
            }
            else if (root.TryGetProperty("servers", out var byName))
            {
                servers = byName;
            }
            else
            {
                servers = root; // cho phép đặt thẳng {"ten": {...}}
            }

            if (servers.ValueKind != JsonValueKind.Object)
            {
                error = "\"mcpServers\" phải là một đối tượng.";
                return [];
            }

            var list = new List<McpServerConfig>();
            foreach (var entry in servers.EnumerateObject())
            {
                if (entry.Value.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var command = entry.Value.TryGetProperty("command", out var c) ? c.GetString() ?? string.Empty : string.Empty;
                if (command.Length == 0)
                {
                    continue;
                }

                var args = new List<string>();
                if (entry.Value.TryGetProperty("args", out var a) && a.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in a.EnumerateArray())
                    {
                        if (item.ValueKind == JsonValueKind.String)
                        {
                            args.Add(item.GetString()!);
                        }
                    }
                }

                Dictionary<string, string>? env = null;
                if (entry.Value.TryGetProperty("env", out var e) && e.ValueKind == JsonValueKind.Object)
                {
                    env = new Dictionary<string, string>();
                    foreach (var variable in e.EnumerateObject())
                    {
                        if (variable.Value.ValueKind == JsonValueKind.String)
                        {
                            env[variable.Name] = variable.Value.GetString()!;
                        }
                    }
                }

                list.Add(new McpServerConfig(entry.Name, command, args, env));
            }

            return list;
        }
        catch (JsonException ex)
        {
            error = "JSON không hợp lệ: " + ex.Message;
            return [];
        }
    }
}
