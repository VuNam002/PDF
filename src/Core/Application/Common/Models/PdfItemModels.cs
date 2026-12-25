namespace PdfTricc.Application.Common.Models;

/// <summary>Khung chữ nhật trên trang đang hiện (điểm, gốc ở góc trên trái).</summary>
public readonly record struct PdfRect(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;

    public double Bottom => Y + Height;

    public bool Contains(double x, double y) => x >= X && x <= Right && y >= Y && y <= Bottom;

    public PdfRect Union(PdfRect other)
    {
        var (x, y) = (Math.Min(X, other.X), Math.Min(Y, other.Y));
        return new PdfRect(x, y, Math.Max(Right, other.Right) - x, Math.Max(Bottom, other.Bottom) - y);
    }

    /// <summary>Phần diện tích của khung này nằm trong <paramref name="area"/>, từ 0 đến 1.</summary>
    public double ShareInside(PdfRect area)
    {
        var width = Math.Min(Right, area.Right) - Math.Max(X, area.X);
        var height = Math.Min(Bottom, area.Bottom) - Math.Max(Y, area.Y);
        return width <= 0 || height <= 0 ? 0 : width * height / Math.Max(1e-6, Width * Height);
    }

    /// <summary>Đẩy vào trong trang; to hơn trang thì thu nhỏ, giữ tỷ lệ (BR07).</summary>
    public PdfRect FitInside(PdfPageSize page)
    {
        var scale = Math.Min(1, Math.Min(page.Width / Math.Max(Width, 1e-6), page.Height / Math.Max(Height, 1e-6)));
        var (width, height) = (Width * scale, Height * scale);
        return new PdfRect(Math.Clamp(X, 0, Math.Max(0, page.Width - width)), Math.Clamp(Y, 0, Math.Max(0, page.Height - height)), width, height);
    }
}

public enum PdfItemKind
{
    Text,
    Image,

    /// <summary>Đường kẻ, khung, nét vẽ, vệt tô sáng.</summary>
    Shape,
}

/// <summary>Một dòng chữ hoặc một hình chọn được bằng công cụ "Chọn" (UC03).</summary>
/// <param name="Objects">Số thứ tự các đối tượng trên trang; chỉ dùng được tới lần sửa kế tiếp.</param>
public sealed record PdfPageItem(PdfItemKind Kind, PdfRect Bounds, IReadOnlyList<int> Objects)
{
    private const double Reach = 4;

    /// <summary>Các nét của hình vẽ: phải bấm trúng nét, hoặc phần ruột đã tô. null là bấm đâu trong khung cũng trúng.</summary>
    public IReadOnlyList<PdfPoint[]>? Outline { get; init; }

    public bool Filled { get; init; }

    public bool IsAt(double x, double y)
    {
        if (Outline is null)
        {
            return Bounds.Contains(x, y);
        }

        return x >= Bounds.X - Reach && x <= Bounds.Right + Reach && y >= Bounds.Y - Reach && y <= Bounds.Bottom + Reach
            && ((Filled && Inside()) || Outline.Any(line => Enumerable.Range(1, line.Length - 1).Any(i => Distance(line[i - 1], line[i]) <= Reach)));

        // Kẻ tia ngang sang phải, cắt viền số lẻ lần là ở trong.
        bool Inside() => Outline.Sum(line => Enumerable.Range(0, line.Length).Count(i => line[i] is var a && line[(i + 1) % line.Length] is var b
            && a.Y > y != b.Y > y && x < a.X + (y - a.Y) / (b.Y - a.Y) * (b.X - a.X))) % 2 == 1;

        double Distance(PdfPoint a, PdfPoint b)
        {
            var (dx, dy) = (b.X - a.X, b.Y - a.Y);
            var along = Math.Clamp(((x - a.X) * dx + (y - a.Y) * dy) / Math.Max(1e-9, dx * dx + dy * dy), 0, 1);
            var (ex, ey) = (a.X + along * dx - x, a.Y + along * dy - y);
            return Math.Sqrt(ex * ex + ey * ey);
        }
    }
}

/// <summary>Nội dung đã sao chép: chữ, ảnh, hoặc hình chữ ký. Còn dùng được tới khi đóng file, kể cả khi bản gốc đã bị xoá.</summary>
public abstract class PdfClip
{
    /// <summary>Chỗ của bản gốc trên trang gốc.</summary>
    public required PdfRect Bounds { get; init; }

    /// <summary>Phần chữ, mỗi dòng một hàng; rỗng nếu chỉ có hình.</summary>
    public string Text { get; init; } = string.Empty;
}
