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
    /// <summary>Lượt đọc phụ của một chỗ đã có dòng khác: chỉ để tìm, không phải nội dung của trang.</summary>
    public bool IsSpare { get; init; }

    public string Text => string.Join(' ', Words.Select(w => w.Text));

    /// <summary>Khung của các từ chứa đoạn chữ này trong <see cref="Text"/>.</summary>
    public PdfRect PartOf(int at, int length)
    {
        var (start, part) = (0, new List<PdfRect>());
        foreach (var word in Words)
        {
            if (start < at + length && start + word.Text.Length > at)
            {
                part.Add(word.Bounds);
            }

            start += word.Text.Length + 1;
        }

        return part.Count == 0 ? Bounds : part.Aggregate((a, b) => a.Union(b));
    }
}
