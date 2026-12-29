namespace PdfTricc.Application.Common.Ai;

/// <summary>Cách chạy một máy chủ MCP ngoài (qua stdio): tên hiển thị, lệnh, tham số, biến môi trường.</summary>
public sealed record McpServerConfig(string Name, string Command, IReadOnlyList<string> Args, IReadOnlyDictionary<string, string>? Env = null);

/// <summary>Một công cụ do máy chủ MCP cung cấp. <paramref name="Id"/> là tên đã gắn tiền tố server để không trùng.</summary>
public sealed record McpToolInfo(string Id, ChatTool Spec, bool ReadOnly);

/// <summary>App làm host MCP: kết nối tới các máy chủ ngoài và gom công cụ của chúng cho chat.</summary>
public interface IMcpHost
{
    /// <summary>Kết nối (hoặc dùng lại) các máy chủ đã cấu hình và trả về toàn bộ công cụ của chúng.</summary>
    Task<IReadOnlyList<McpToolInfo>> ListToolsAsync(IReadOnlyList<McpServerConfig> servers, CancellationToken cancellationToken = default);

    /// <summary>Chạy một công cụ MCP theo <paramref name="toolId"/> lấy từ <see cref="ListToolsAsync"/>; trả về kết quả dạng chữ.</summary>
    Task<string> CallAsync(string toolId, string argumentsJson, CancellationToken cancellationToken = default);
}
