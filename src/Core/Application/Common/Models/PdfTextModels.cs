using System.Text.RegularExpressions;

namespace PdfTricc.Application.Common.Models;

/// <param name="Size">Cỡ chữ thật trên trang (điểm).</param>
/// <param name="Color">Màu 0xRRGGBB.</param>
public sealed record PdfTextStyle(string Family, double Size, bool Bold, bool Italic, int Color)
{
    /// <summary>Độ rộng của chữ so với phông gốc: 0,8 là chữ hẹp lại còn 80%, chiều cao giữ nguyên.</summary>
    public double Stretch { get; init; } = 1;

    /// <summary>Đổi sang phông khác thì bỏ độ co giãn đã đo theo phông cũ.</summary>
    public PdfTextStyle With(PdfTextChange change) => new(change.Family ?? Family, change.Size ?? Size, change.Bold ?? Bold, change.Italic ?? Italic, change.Color ?? Color)
    {
        Stretch = change.Family is null || change.Family == Family ? Stretch : 1,
    };

    /// <summary>Phông mã cũ TCVN3 (.VnTime) hoặc VNI: gõ Unicode vào sẽ sai chữ. Phông tiếng Việt của LaTeX (VNR10, VNBX12) thì không phải.</summary>
    public static bool IsLegacyFont(string name) =>
        Regex.IsMatch(name, "^(\\.?Vn|VNI)", RegexOptions.IgnoreCase) && !Regex.IsMatch(name, "^VN[A-Z]+[0-9]+$", RegexOptions.IgnoreCase);
}

/// <summary>Phần kiểu chữ người dùng đổi; null là giữ nguyên, nên dòng có nhiều kiểu chữ không bị gộp thành một.</summary>
public sealed record PdfTextChange(string? Family = null, double? Size = null, bool? Bold = null, bool? Italic = null, int? Color = null)
{
    public static readonly PdfTextChange None = new();

    /// <summary>Đổi thêm <paramref name="next"/> sau thay đổi này.</summary>
    public PdfTextChange Then(PdfTextChange next) =>
        new(next.Family ?? Family, next.Size ?? Size, next.Bold ?? Bold, next.Italic ?? Italic, next.Color ?? Color);
}

/// <summary>Kiểu riêng của một phần chữ đang gõ.</summary>
public sealed record PdfTextSpan(int Start, int Length, PdfTextChange Change);

/// <summary>Chỗ đang gõ: các dòng của một đoạn (xem <see cref="PdfParagraph"/>), hoặc chỗ trống nếu <paramref name="Lines"/> rỗng.</summary>
/// <param name="Style">Kiểu của chữ mới; không dùng khi sửa chữ có sẵn.</param>
/// <param name="Cover">Vùng cần che dưới chữ mới (F14).</param>
/// <param name="Marker">Dấu đầu dòng nằm rời trước đoạn, khi nó được nhập vào chữ của đoạn để căn lề, đổi hoặc bỏ dấu.</param>
public sealed record PdfTextPlace(IReadOnlyList<PdfTextLine> Lines, double X, double Baseline, PdfTextStyle Style, PdfRect? Cover = null, PdfTextLine? Marker = null)
{
    /// <summary>Khuôn của chữ gõ đè lên vùng che; null là một dòng, đi tới lề phải của trang.</summary>
    public PdfTextFrame? Frame { get; init; }
}

/// <summary>Khuôn của đoạn chữ cũ trong ảnh, để chữ gõ đè nằm đúng như nó.</summary>
/// <param name="Left">Chỗ bắt đầu của các dòng sau dòng đầu.</param>
/// <param name="Leading">Khoảng cách dòng; 0 là theo cỡ chữ.</param>
/// <param name="Rows">Số dòng cũ: dài hơn thì phải hỏi, vì bên dưới còn nội dung khác.</param>
public sealed record PdfTextFrame(double Left, double Right, double Leading, int Rows)
{
    /// <summary>Cỡ chữ cũ: chữ to hơn thì dòng cách xa thêm theo.</summary>
    public double Size { get; init; } = 1;
}

/// <summary>Một dòng chữ sửa được. Toạ độ tính bằng điểm từ góc trên trái của trang như đang hiện.</summary>
/// <param name="Id">Thứ tự của dòng ở lần đọc này; chỉ dùng được tới lần sửa kế tiếp.</param>
/// <param name="Style">Kiểu của phần đầu dòng.</param>
public sealed record PdfTextLine(int Id, string Text, double X, double Y, double Width, double Height, PdfTextStyle Style)
{
    /// <summary>Phải xoay trang mấy góc vuông theo chiều kim đồng hồ thì dòng này mới đứng thẳng.</summary>
    public int Turn { get; init; }

    public bool Contains(double x, double y) => x >= X && x <= X + Width && y >= Y && y <= Y + Height;
}

public enum PdfPageTextKind
{
    /// <summary>Có dòng sửa được.</summary>
    Editable,

    /// <summary>Trang trống hoặc chỉ có hình vẽ.</summary>
    Empty,

    /// <summary>Trang là ảnh scan, kể cả khi có lớp chữ ẩn do OCR (BR06).</summary>
    Scan,

    /// <summary>Có chữ nhưng nằm trong khối lồng, chưa sửa được.</summary>
    Locked,
}

/// <param name="Lines">Các dòng nhìn thấy và sửa được.</param>
public sealed record PdfPageText(PdfPageTextKind Kind, IReadOnlyList<PdfTextLine> Lines)
{
    /// <summary>Số thứ tự của dòng ẩn bắt đầu từ đây, để không trùng với dòng sửa được.</summary>
    public const int FirstHidden = 1_000_000;

    /// <summary>Lớp chữ ẩn đọc từ ảnh scan (OCR): tìm, chép, xuất ra được nhưng không sửa được.</summary>
    public IReadOnlyList<PdfTextLine> Hidden { get; init; } = [];

    /// <summary>Ảnh phủ quá nửa trang: trang scan hoặc ảnh chụp, kể cả khi đã đặt thêm chữ lên trên.</summary>
    public bool IsPicture { get; init; }

    /// <summary>Lớp chữ ẩn do bộ đọc hiện nay của phần mềm này ghi. Lớp chữ của bản cũ hay phần mềm khác hay sót chữ trong bảng, khung tên.</summary>
    public bool IsHiddenThorough { get; init; }

    /// <summary>Mọi chữ đọc được trên trang, dùng khi xuất ra.</summary>
    public PdfPageText WithHidden() => Hidden.Count == 0 ? this : this with { Lines = [.. Lines, .. Hidden] };
}

/// <summary>Cách xử lý khi dòng mới dài quá lề phải (BR04).</summary>
public enum PdfTextFit
{
    /// <summary>Không sửa, trả về <see cref="PdfTextStatus.Overflow"/> để hỏi người dùng.</summary>
    Ask,
    Shrink,
    Wrap,
}

/// <summary>Một dải ngang hết bề rộng trang, đè lên trang là thấy dòng chữ mới. Điểm ảnh BGRA; chỗ không đổi thì trong suốt.</summary>
/// <param name="Top">Mép trên của dải, theo phần của chiều cao trang (0 tới 1).</param>
/// <param name="Height">Chiều cao của dải, theo phần của chiều cao trang.</param>
/// <param name="Carets">Chỗ con trỏ trước từng ký tự, thêm một chỗ sau ký tự cuối.</param>
/// <param name="Styles">Kiểu của từng ký tự.</param>
public sealed record PdfTextPreview(int PixelWidth, int PixelHeight, byte[] Pixels, double Top, double Height, IReadOnlyList<PdfCaret> Carets, IReadOnlyList<PdfTextStyle> Styles);

/// <summary>Một chỗ đứng của con trỏ (điểm, gốc trên trái trang).</summary>
/// <param name="Line">Dòng thứ mấy của đoạn đang gõ.</param>
public sealed record PdfCaret(double X, double Top, double Bottom, int Line);

public enum PdfTextStatus
{
    Success,
    Unchanged,
    Overflow,

    /// <summary>Không font nào có ký tự này; xem <see cref="PdfTextResult.Detail"/>.</summary>
    MissingGlyph,

    /// <summary>Dòng dùng font mã cũ TCVN3/VNI.</summary>
    LegacyFont,

    /// <summary>Chạy thử thấy phần khác của trang bị ảnh hưởng nên không sửa.</summary>
    Unsafe,
}

/// <param name="Detail">Success: tên font thay thế nếu font gốc thiếu ký tự (BR05). MissingGlyph: ký tự thiếu.</param>
public sealed record PdfTextResult(PdfTextStatus Status, string? Detail = null);

/// <summary>Một chỗ che rồi gõ đè; <paramref name="X"/>, <paramref name="Y"/> là đầu đường chân chữ.</summary>
public sealed record PdfCover(int Page, PdfRect Area, double X, double Y, string Text, PdfTextStyle Style)
{
    /// <summary>Khác null là thay cả dòng, phần chữ phía sau dời theo; khi đó chỉ <see cref="Page"/> còn được dùng.</summary>
    public PdfPatch? Patch { get; init; }
}

/// <summary>Một dòng chữ trong ảnh scan được thay vài chỗ.</summary>
/// <param name="Picture">Hình của dòng, chữ cũ đã xoá và phần phía sau đã nằm ở chỗ mới.</param>
/// <param name="Texts">Chữ mới, gõ lên trên hình.</param>
/// <param name="Moves">Các chữ tìm được (chữ ẩn) trong dòng phải bỏ hoặc dời cho khớp với hình.</param>
public sealed record PdfPatch(PdfPicture Picture, IReadOnlyList<PdfPatchText> Texts, IReadOnlyList<PdfPatchMove> Moves);

public sealed record PdfPatchText(double X, double Y, string Text, PdfTextStyle Style);

/// <param name="By">Dời sang phải bao nhiêu điểm; null là bỏ.</param>
public sealed record PdfPatchMove(PdfRect Area, double? By);
