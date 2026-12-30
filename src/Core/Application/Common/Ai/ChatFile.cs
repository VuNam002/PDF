namespace PdfTricc.Application.Common.Ai;

/// <summary>Một file người dùng đính kèm câu hỏi, đã đọc sẵn: chữ bên trong, và các hình (ảnh, hoặc trang scan của PDF).</summary>
public sealed class ChatFile
{
    public string Name { get; init; } = string.Empty;

    /// <summary>Chỗ của file trên máy; null là ảnh dán. Không gửi cho AI, chỉ để công cụ dùng đúng file khi AI gọi bằng tên.</summary>
    public string? Path { get; init; }

    public string Text { get; init; } = string.Empty;

    /// <summary>Ảnh JPEG.</summary>
    public List<byte[]> Pictures { get; init; } = [];
}
