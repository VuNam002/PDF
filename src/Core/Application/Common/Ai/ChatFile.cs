namespace PdfTricc.Application.Common.Ai;

/// <summary>Một file người dùng đính kèm câu hỏi, đã đọc sẵn: chữ bên trong, và các hình (ảnh, hoặc trang scan của PDF).</summary>
public sealed class ChatFile
{
    public string Name { get; init; } = string.Empty;

    public string Text { get; init; } = string.Empty;

    /// <summary>Ảnh JPEG.</summary>
    public List<byte[]> Pictures { get; init; } = [];
}
