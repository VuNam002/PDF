namespace PdfTricc.Application.Common.Models;

public enum PdfCompression
{
    /// <summary>Chỉ nén lại dữ liệu và bỏ phần thừa, mọi thứ giữ nguyên từng điểm ảnh.</summary>
    Lossless,

    /// <summary>Ảnh tối đa 220 dpi, đủ nét để in.</summary>
    Print,

    /// <summary>Ảnh tối đa 150 dpi.</summary>
    Balanced,

    /// <summary>Ảnh tối đa 96 dpi, chỉ hợp để xem trên màn hình.</summary>
    Smallest,
}

/// <param name="Before">Dung lượng trước khi nén, byte.</param>
public sealed record PdfCompressed(byte[] Content, long Before)
{
    /// <summary>Bớt được dưới 3% thì không đáng tạo thêm một file.</summary>
    public bool IsWorthwhile => Content.Length < Before * 0.97;
}
