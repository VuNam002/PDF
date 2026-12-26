namespace PdfTricc.Application.Common.Models;

/// <summary>Mọi thứ thấy trên một trang kèm vị trí, để dựng lại thành tài liệu khác. Toạ độ tính bằng điểm từ góc trên trái.</summary>
/// <param name="Blocks">Khối vẽ lồng (biểu đồ, logo dạng nét): chỉ lấy ra được dưới dạng hình.</param>
public sealed record PdfPageLayout(PdfPageTextKind Kind, PdfPageSize Size, IReadOnlyList<PdfLayoutLine> Lines, IReadOnlyList<PdfLayoutShape> Shapes, IReadOnlyList<PdfLayoutImage> Images, IReadOnlyList<PdfRect> Blocks);

/// <summary>Một phần của dòng có cùng kiểu chữ.</summary>
/// <param name="Raise">1 là chỉ số trên, -1 là chỉ số dưới, 0 là chữ thường.</param>
public sealed record PdfLayoutRun(string Text, double X, double Width, PdfTextStyle Style, int Raise = 0)
{
    public double Right => X + Width;
}

/// <param name="Angle">Góc nghiêng của dòng trên trang đang hiện, tính bằng độ; 0 là nằm ngang.</param>
public sealed record PdfLayoutLine(PdfTextLine Line, IReadOnlyList<PdfLayoutRun> Runs, int Angle);

public enum PdfLayoutShapeKind
{
    /// <summary>Hình chữ nhật, kể cả bo góc; mỏng thì chính là đường kẻ.</summary>
    Box,

    /// <summary>Đường thẳng đứng hoặc ngang.</summary>
    Line,

    /// <summary>Nét cong, nét chéo, hình khác.</summary>
    Other,
}

/// <param name="Fill">Màu nền 0xRRGGBB, null là không tô.</param>
/// <param name="Stroke">Màu nét, null là không có nét.</param>
public sealed record PdfLayoutShape(PdfLayoutShapeKind Kind, PdfRect Bounds, int? Fill, int? Stroke, double StrokeWidth);

/// <param name="Object">Số thứ tự của ảnh trên trang; chỉ dùng được tới lần sửa kế tiếp.</param>
public sealed record PdfLayoutImage(int Object, PdfRect Bounds);

/// <summary>Một file ảnh đã nén, bỏ thẳng vào tài liệu khác được.</summary>
public sealed record PdfImageFile(byte[] Data, bool IsJpeg);
