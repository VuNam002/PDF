namespace PdfTricc.Application.Common.Interfaces;

/// <summary>Đọc chữ trong ảnh, chạy ngay trên máy và không cần mạng.</summary>
public interface IOcrEngine
{
    /// <summary>Gọi được từ nhiều luồng cùng lúc. Trang phải đứng thẳng, nghiêng vài độ thì được.</summary>
    /// <param name="picture">Ảnh của trang; <see cref="PdfPicture.Bounds"/> cho biết cỡ thật để tính độ nét.</param>
    /// <param name="spares">Trả thêm các lượt đọc phụ (<see cref="OcrLine.IsSpare"/>) để tìm cho đủ.</param>
    Task<IReadOnlyList<OcrLine>> ReadAsync(PdfPicture picture, OcrLanguage language, CancellationToken cancellationToken = default, bool spares = false);
}
