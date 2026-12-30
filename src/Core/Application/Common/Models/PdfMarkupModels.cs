namespace PdfTricc.Application.Common.Models;

/// <summary>Một điểm trên trang như đang hiện: điểm (pt), gốc ở góc trên trái.</summary>
public readonly record struct PdfPoint(double X, double Y);

public enum PdfShapeKind
{
    Rectangle,
    Ellipse,
    Line,
    Arrow,
    Pen,
    Table,
}

/// <summary>Một hình vẽ. Khung, elip và bảng lấy điểm đầu và điểm cuối làm hai góc đối nhau.</summary>
public sealed record PdfShape(PdfShapeKind Kind, IReadOnlyList<PdfPoint> Points)
{
    /// <summary>Màu nét 0xRRGGBB, null là không vẽ nét.</summary>
    public int? Stroke { get; init; } = 0;

    public int? Fill { get; init; }

    public double Width { get; init; } = 1;

    public double Opacity { get; init; } = 1;

    /// <summary>Hoà với nội dung bên dưới như bút dạ quang: chữ vẫn đọc rõ.</summary>
    public bool Multiply { get; init; }

    public int Rows { get; init; } = 1;

    public int Columns { get; init; } = 1;

    public static PdfShape Box(PdfShapeKind kind, PdfRect area) => new(kind, [new PdfPoint(area.X, area.Y), new PdfPoint(area.Right, area.Bottom)]);
}

/// <summary>Nội dung lặp lại trên nhiều trang. Phần mềm đánh dấu từng loại trong file nên thay hoặc bỏ được cả sau khi mở lại.</summary>
public enum PdfMarkKind
{
    PageNumber,
    HeaderFooter,
    Watermark,
    Border,
}

public enum PdfSide
{
    Left,
    Center,
    Right,
}

public enum PdfLevel
{
    Top,
    Middle,
    Bottom,
}

/// <summary>Một dòng chữ đặt theo lề trang. Dài quá bề ngang trang thì tự thu nhỏ.</summary>
public sealed record PdfStamp(string Text, PdfTextStyle Style, PdfSide Side, PdfLevel Level)
{
    public double Margin { get; init; } = 28;

    public double Opacity { get; init; } = 1;

    /// <summary>Độ nghiêng, ngược chiều kim đồng hồ.</summary>
    public double Angle { get; init; }
}

public sealed record PdfPageMark(IReadOnlyList<PdfStamp> Texts, IReadOnlyList<PdfShape> Shapes);

/// <param name="Changed">Số trang đã đổi.</param>
/// <param name="Skipped">Số trang phải bỏ qua vì sửa sẽ làm hỏng nội dung.</param>
/// <param name="MissingGlyph">Ký tự không font nào có; khi đó không trang nào đổi.</param>
public sealed record PdfMarkResult(int Changed, int Skipped, string? MissingGlyph = null);

/// <summary>Chữ và kiểu mới của một dòng.</summary>
public sealed record PdfTextRewrite(string Text, PdfTextChange Change);

/// <param name="Changed">Số dòng đã đổi.</param>
/// <param name="Failed">Số dòng không đổi được.</param>
/// <param name="Problem">Lý do của dòng đầu tiên không đổi được. Overflow là chưa đổi dòng nào, cần chọn cách xử lý.</param>
/// <param name="Items">Các dòng đã đổi ở trang cuối cùng, để chọn lại.</param>
public sealed record PdfRewriteResult(int Changed, int Failed, PdfTextStatus? Problem, string? Detail, IReadOnlyList<PdfPageItem> Items);

/// <summary>Một chỗ tìm thấy.</summary>
public sealed record PdfTextMatch(int Page, int LineId, int Start, int Length, PdfRect Bounds)
{
    /// <summary>Khung ở từng dòng; đoạn chữ xuống dòng thì có nhiều khung.</summary>
    public IReadOnlyList<PdfRect> Parts { get; init; } = [Bounds];

    /// <summary>Nằm trên nhiều dòng: tìm được, nhưng thay thì phải làm từng dòng.</summary>
    public bool IsWrapped => Parts.Count > 1;

    /// <summary>Chữ trong ảnh scan chỉ khác dấu với chữ cần tìm: có thể máy đọc sai dấu, cũng có thể là chữ khác.</summary>
    public bool IsNear { get; init; }

    /// <summary>Nằm trong ảnh scan: tìm thấy nhưng không thay được.</summary>
    public bool IsHidden => LineId >= PdfPageText.FirstHidden;
}

/// <summary>Ghi chú dán trên trang.</summary>
/// <param name="CanChange">Do phần mềm này tạo nên sửa, xoá và hoàn tác được.</param>
public sealed record PdfNote(string Id, PdfRect Bounds, string Text, bool CanChange);

/// <summary>Một mục trong mục lục của file.</summary>
/// <param name="Level">Cấp thụt vào, từ 0.</param>
/// <param name="Page">Trang mục này dẫn tới (chỉ số từ 0); null nếu trang đã bị xoá hoặc mục không dẫn tới trang nào.</param>
public sealed record PdfOutlineItem(string Title, int Level, int? Page);

/// <summary>Một file đính kèm trong PDF.</summary>
public sealed record PdfAttachment(int Index, string Name, long Size);

public sealed record PdfInfo(string Title, string Author, string Subject, string Creator);
