using PdfTricc.Application.Common.Models;

namespace PdfTricc.Application.Common.Word;

/// <summary>Một khối của trang sẽ đưa sang Word. <paramref name="Bounds"/> là chỗ của nó trên trang PDF.</summary>
public abstract record WordBlock(PdfRect Bounds)
{
    /// <summary>Khoảng trống phía trên khối này, tính bằng điểm.</summary>
    public double Before { get; init; }
}

/// <param name="IsPageNumber">Là số trang: ghi thành trường tự nhảy số của Word.</param>
public sealed record WordRun(string Text, PdfTextStyle Style)
{
    public bool Underline { get; init; }

    public bool Strike { get; init; }

    /// <summary>1 là chỉ số trên, -1 là chỉ số dưới.</summary>
    public int Raise { get; init; }

    public int? Highlight { get; init; }

    public bool IsPageNumber { get; init; }

    public bool SameLook(WordRun other) => this with { Text = string.Empty } == other with { Text = string.Empty };
}

/// <param name="Text">Dấu như trên trang: "•", "1.", "a)".</param>
/// <param name="Number">Số thứ tự, hoặc 0 nếu là gạch đầu dòng.</param>
/// <param name="Kind">Cách đánh số của Word: decimal, lowerLetter, upperLetter hoặc bullet.</param>
/// <param name="X">Mép trái của dấu.</param>
public sealed record WordMarker(string Text, string Kind, int Number, double X, PdfTextStyle Style)
{
    /// <summary>Phần quanh con số, ví dụ "%1." hoặc "(%1)"; gạch đầu dòng thì là chính dấu đó.</summary>
    public string Pattern { get; init; } = Text;
}

/// <param name="Stop">Chỗ dừng, tính từ mép trái trang.</param>
/// <param name="Dots">Có dãy chấm dẫn tới như ở mục lục.</param>
public sealed record WordTab(double Stop, bool Right, bool Dots);

/// <summary>Đoạn văn. <paramref name="Lines"/> giữ nguyên chỗ xuống dòng của trang; kiểu dễ sửa thì nối lại thành một dòng chảy.</summary>
public sealed record WordParagraph(PdfRect Bounds, IReadOnlyList<IReadOnlyList<WordRun>> Lines) : WordBlock(Bounds)
{
    public PdfAlign Align { get; init; }

    /// <summary>Giãn dòng tính như Word; 1 là dòng đơn.</summary>
    public double Spacing { get; init; } = 1;

    /// <summary>Lề trái của thân đoạn và của dòng đầu, tính từ mép trái trang.</summary>
    public double Left { get; init; }

    public double First { get; init; }

    /// <summary>Mép phải nếu hẹp hơn khung chữ chứa đoạn này.</summary>
    public double? Right { get; init; }

    public WordMarker? Marker { get; init; }

    public IReadOnlyList<WordTab> Tabs { get; init; } = [];

    /// <summary>1 tới 3 là tiêu đề, 0 là chữ thường.</summary>
    public int Heading { get; init; }

    /// <summary>Đường chân của dòng đầu và dòng cuối trên trang.</summary>
    public double Baseline { get; init; }

    public double LastBaseline { get; init; }

    public string Text => string.Join(' ', Lines.Select(l => string.Concat(l.Select(r => r.Text)).Trim()));

    public PdfTextStyle Style => Lines.SelectMany(l => l).MaxBy(r => r.Text.Length)!.Style;
}

/// <summary>Hình lấy ra từ trang. <paramref name="Image"/> null là chụp cả vùng <c>Bounds</c>.</summary>
public sealed record WordPicture(PdfRect Bounds, int Page, int? Image) : WordBlock(Bounds)
{
    /// <summary>Chữ nằm trong vùng này là một phần của hình (nhãn của biểu đồ).</summary>
    public bool WithText { get; init; } = true;

    /// <summary>false khi ảnh trong vùng này đã được lấy riêng.</summary>
    public bool WithImages { get; init; } = true;

    /// <summary>Nằm chìm sau chữ.</summary>
    public bool Behind { get; init; }

    /// <summary>Người dùng đã chọn giữ khối này thành hình, nên vẫn có mặt cả khi tắt các hình khác.</summary>
    public bool IsChosen { get; init; }
}

/// <summary>Đường kẻ ngang đứng riêng.</summary>
public sealed record WordRule(PdfRect Bounds, int Color, double Width) : WordBlock(Bounds);

public sealed record WordEdge(int Color, double Width);

/// <summary>Một ô của bảng, có thể gộp nhiều hàng, nhiều cột.</summary>
public sealed record WordCell(int Row, int Column, int Rows, int Columns, PdfRect Bounds, IReadOnlyList<WordBlock> Blocks)
{
    public int? Fill { get; init; }

    public WordEdge? Left { get; init; }

    public WordEdge? Top { get; init; }

    public WordEdge? Right { get; init; }

    public WordEdge? Bottom { get; init; }

    public bool Middle { get; init; }
}

/// <param name="X">Các đường chia cột, nhiều hơn số cột một.</param>
/// <param name="Y">Các đường chia hàng.</param>
public sealed record WordTable(PdfRect Bounds, IReadOnlyList<double> X, IReadOnlyList<double> Y, IReadOnlyList<WordCell> Cells) : WordBlock(Bounds)
{
    /// <summary>false là bảng không khung: các phần đứng cạnh nhau, ví dụ hai bên ký tên.</summary>
    public bool HasLines { get; init; }

    /// <summary>Hàng đầu lặp lại ở mỗi trang.</summary>
    public bool RepeatsHead { get; init; }

    public int Rows => Y.Count - 1;

    public int Columns => X.Count - 1;
}

/// <summary>Phần trang chia cột như báo: đọc hết cột này mới sang cột kia.</summary>
public sealed record WordColumns(PdfRect Bounds, IReadOnlyList<WordColumn> Columns) : WordBlock(Bounds);

public sealed record WordColumn(double Left, double Right, IReadOnlyList<WordBlock> Blocks);

/// <summary>Khung viền quanh trang.</summary>
public sealed record WordPageBorder(PdfRect Bounds, int Color, double Width, bool Double);

public sealed record WordPage(int Index, PdfPageSize Size, IReadOnlyList<WordBlock> Blocks)
{
    /// <summary>Đầu trang và chân trang lặp lại qua các trang; đã tách khỏi <see cref="Blocks"/>.</summary>
    public IReadOnlyList<WordBlock> Header { get; init; } = [];

    public IReadOnlyList<WordBlock> Footer { get; init; } = [];

    /// <summary>Số trang in trên giấy, null nếu trang này không đánh số.</summary>
    public int? Number { get; init; }

    public WordPageBorder? Border { get; init; }

    /// <summary>Trang chỉ là ảnh chụp, không có chữ.</summary>
    public bool IsScan { get; init; }
}

/// <param name="Left">Lề trái của phần thân, tính từ mép trái trang; các lề kia tính tương tự từ mép của chúng.</param>
public sealed record WordMargins(double Left, double Top, double Right, double Bottom);

/// <summary>Cả tài liệu đã nhận ra bố cục.</summary>
/// <param name="Spacing">Giãn dòng hay gặp nhất.</param>
public sealed record WordContent(IReadOnlyList<WordPage> Pages, IReadOnlyDictionary<PdfPageSize, WordMargins> Margins, PdfTextStyle Body, double Spacing);

public enum WordLayout
{
    /// <summary>Chữ chảy tự nhiên qua các trang, sửa như file Word tự gõ.</summary>
    Flow,

    /// <summary>Mọi thứ đứng đúng chỗ như trên trang PDF.</summary>
    Exact,
}

public sealed record WordOptions(WordLayout Layout = WordLayout.Flow, bool Pictures = true, bool Headings = true, bool Headers = true);
