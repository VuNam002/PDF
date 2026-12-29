using System.Text;
using PdfTricc.Application.Common.Ai;

namespace PdfTricc.Infrastructure.Ai.Mcp;

/// <summary>App làm host MCP: giữ kết nối tới các máy chủ ngoài, gom công cụ và định tuyến lời gọi về đúng máy chủ.</summary>
public sealed class McpHost : IMcpHost, IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<string, McpClient> _clients = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (McpClient Client, string Tool)> _routes = new(StringComparer.Ordinal);
    private string _signature = string.Empty;

    public async Task<IReadOnlyList<McpToolInfo>> ListToolsAsync(IReadOnlyList<McpServerConfig> servers, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var signature = Signature(servers);
            if (signature != _signature)
            {
                await ResetAsync(); // cấu hình đổi: dựng lại từ đầu
                _signature = signature;
            }

            _routes.Clear();
            var infos = new List<McpToolInfo>();
            foreach (var server in servers)
            {
                if (string.IsNullOrWhiteSpace(server.Command))
                {
                    continue;
                }

                if (!_clients.TryGetValue(server.Name, out var client))
                {
                    client = new McpClient(server);
                    try
                    {
                        await client.ConnectAsync(cancellationToken);
                    }
                    catch
                    {
                        await client.DisposeAsync();
                        continue; // bỏ qua máy chủ lỗi, các máy chủ khác vẫn chạy
                    }

                    _clients[server.Name] = client;
                }

                IReadOnlyList<(string Tool, ChatTool Spec, bool ReadOnly)> tools;
                try
                {
                    tools = await client.ListToolsAsync(cancellationToken);
                }
                catch
                {
                    continue;
                }

                foreach (var (tool, spec, readOnly) in tools)
                {
                    var id = UniqueId(server.Name, tool, infos);
                    _routes[id] = (client, tool);
                    infos.Add(new McpToolInfo(id, spec with { Name = id }, readOnly));
                }
            }

            return infos;
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task<string> CallAsync(string toolId, string argumentsJson, CancellationToken cancellationToken = default) =>
        _routes.TryGetValue(toolId, out var route)
            ? route.Client.CallAsync(route.Tool, argumentsJson, cancellationToken)
            : Task.FromResult($"Không còn công cụ MCP '{toolId}'. Thử mở lại chat.");

    private async Task ResetAsync()
    {
        foreach (var client in _clients.Values)
        {
            await client.DisposeAsync();
        }

        _clients.Clear();
        _routes.Clear();
    }

    private static string UniqueId(string server, string tool, List<McpToolInfo> taken)
    {
        var builder = new StringBuilder();
        foreach (var ch in $"{server}_{tool}")
        {
            builder.Append(char.IsAsciiLetterOrDigit(ch) || ch is '_' or '-' ? ch : '_');
        }

        var id = builder.ToString();
        if (id.Length > 64)
        {
            id = id[..64];
        }

        var baseId = id;
        var n = 2;
        while (taken.Any(t => t.Id == id))
        {
            id = baseId.Length > 61 ? baseId[..61] + n : baseId + n;
            n++;
        }

        return id;
    }

    private static string Signature(IReadOnlyList<McpServerConfig> servers) =>
        string.Join("|", servers.Select(s => $"{s.Name}\u0001{s.Command}\u0001{string.Join('\u0002', s.Args)}"));

    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync();
        try
        {
            await ResetAsync();
        }
        finally
        {
            _gate.Release();
        }
    }
}
