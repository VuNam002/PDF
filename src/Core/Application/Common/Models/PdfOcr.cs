namespace PdfTricc.Application.Common.Models;

public enum OcrLanguage
{
    /// <summary>Đọc được cả chữ tiếng Anh nằm xen trong bài.</summary>
    Vietnamese,
    English,
}

/// <summary>Một từ nhận ra được từ ảnh. Khung tính bằng điểm trên trang đang hiện.</summary>
public sealed record OcrWord(string Text, PdfRect Bounds);

/// <summary>Một dòng nhận ra được từ ảnh.</summary>
/// <param name="From">Đầu dòng, trên đường chân chữ.</param>
/// <param name="To">Cuối dòng, trên đường chân chữ; lệch so với đầu dòng khi trang bị nghiêng.</param>
/// <param name="Turn">Phải xoay trang mấy góc vuông theo chiều kim đồng hồ thì dòng này mới đứng thẳng.</param>
public sealed record OcrLine(IReadOnlyList<OcrWord> Words, PdfRect Bounds, (double X, double Y) From, (double X, double Y) To, int Turn = 0)
{
    public string Text => string.Join(' ', Words.Select(w => w.Text));
}
