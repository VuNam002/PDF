using System.Text.RegularExpressions;

namespace PdfTricc.Application.Common.Models;

/// <summary>
/// PDF không ghi đoạn văn, chỉ có từng dòng rời. Đoạn là các dòng liền nhau cùng font, cỡ, lề trái và khoảng cách, dòng trên phải đầy
/// tới lề phải. Có chữ khác nằm ngang hàng (mục lục, bảng, nhiều cột) thì không phải đoạn: để sửa từng dòng.
/// </summary>
public static class PdfParagraph
{
    private const double SameEdge = 1.5; // điểm
    private const string Marker = @"[•▪◦‣●○■□➢✓–—\-+*]|\(?\d{1,3}[.)]|\(?[a-zA-ZđĐ][.)]";

    private static readonly Regex OnlyMarker = new($"^({Marker}|[o§])$");
    private static readonly Regex StartsWithMarker = new($@"^({Marker})\s");

    /// <summary>Các dòng cùng đoạn với <paramref name="line"/>, từ trên xuống; chỉ một dòng nếu nó đứng riêng.</summary>
    public static IReadOnlyList<PdfTextLine> Of(IReadOnlyList<PdfTextLine> lines, PdfTextLine line, double pageWidth)
    {
        if (!Upright(line))
        {
            return [line];
        }

        var all = lines.Where(Upright).ToList();
        var group = new List<PdfTextLine> { line };
        double? step = null;
        while (Next(all, group[0], up: true) is { } above && Next(all, above, up: false) == group[0]
            && Linked(all, above, group[0], pageWidth) && Even(Baseline(group[0]) - Baseline(above)))
        {
            var first = group[0];
            var same = Math.Abs(above.X - first.X) <= SameEdge;
            if (!same && !IsFirstLine(above, first))
            {
                break;
            }

            group.Insert(0, above);
            if (!same || IsStart(all, above))
            {
                break;
            }
        }

        while (Next(all, group[^1], up: false) is { } below && Next(all, below, up: true) == group[^1]
            && Linked(all, group[^1], below, pageWidth) && Even(Baseline(below) - Baseline(group[^1]))
            && (Math.Abs(below.X - group[^1].X) <= SameEdge || (group.Count == 1 && IsFirstLine(group[0], below))))
        {
            group.Add(below);
        }

        var body = group.Max(l => l.X + l.Width) - group.Min(l => l.X);
        return group.Count > 1 && body > 8 * line.Style.Size && !group.Any(l => HasNeighbour(all, l)) ? group : [line];

        bool Even(double gap)
        {
            step ??= gap;
            return Math.Abs(gap - step.Value) <= 0.12 * step.Value;
        }
    }

    /// <summary>Chữ của cả đoạn, các dòng nối nhau bằng dấu cách.</summary>
    public static string Join(IEnumerable<PdfTextLine> lines) => string.Join(' ', lines.Select(l => l.Text));

    private static bool Upright(PdfTextLine line) => line.Width > line.Height || line.Text.Length < 3;

    private static double Baseline(PdfTextLine line) => line.Y + line.Height * 0.95 / 1.2;

    private static double Right(PdfTextLine line) => line.X + line.Width;

    private static bool Overlap(PdfTextLine a, PdfTextLine b) => Math.Min(Right(a), Right(b)) > Math.Max(a.X, b.X);

    private static PdfTextLine? Next(List<PdfTextLine> all, PdfTextLine line, bool up) => all
        .Where(l => (up ? Baseline(line) - Baseline(l) : Baseline(l) - Baseline(line)) > 0.5 * line.Style.Size && Overlap(l, line))
        .MinBy(l => Math.Abs(Baseline(l) - Baseline(line)));

    /// <summary>Dòng đầu đoạn: thụt vào so với thân đoạn, hoặc thò ra vì có dấu đầu dòng.</summary>
    private static bool IsFirstLine(PdfTextLine first, PdfTextLine body) =>
        first.X > body.X ? first.X - body.X <= 5 * body.Style.Size : StartsWithMarker.IsMatch(first.Text);

    private static IEnumerable<PdfTextLine> Beside(List<PdfTextLine> all, PdfTextLine line) =>
        all.Where(l => l != line && Math.Abs(Baseline(l) - Baseline(line)) < 0.6 * Math.Max(l.Style.Size, line.Style.Size) && !Overlap(l, line));

    private static bool IsMarkerOf(PdfTextLine marker, PdfTextLine line) => Right(marker) <= line.X && OnlyMarker.IsMatch(marker.Text.Trim());

    private static bool HasNeighbour(List<PdfTextLine> all, PdfTextLine line) => Beside(all, line).Any(l => !IsMarkerOf(l, line));

    private static bool IsStart(List<PdfTextLine> all, PdfTextLine line) => StartsWithMarker.IsMatch(line.Text) || Beside(all, line).Any(l => IsMarkerOf(l, line));

    private static bool Linked(List<PdfTextLine> all, PdfTextLine above, PdfTextLine below, double pageWidth)
    {
        var gap = Baseline(below) - Baseline(above);
        return above.Style.Family == below.Style.Family && Math.Abs(above.Style.Size - below.Style.Size) <= 0.3
            && gap >= 0.9 * above.Style.Size && gap <= 2.3 * above.Style.Size
            && !IsStart(all, below) && IsFull(all, above, below, pageWidth);
    }

    /// <summary>Dòng trên hết chỗ cho từ đầu tiên của dòng dưới, tức là xuống dòng vì hết giấy chứ không phải vì sang đoạn mới.</summary>
    private static bool IsFull(List<PdfTextLine> all, PdfTextLine above, PdfTextLine below, double pageWidth)
    {
        var margin = all.Where(l => Math.Abs(l.X - below.X) <= SameEdge).Append(above).Max(Right);
        if (all.Count(l => Math.Abs(Right(l) - margin) <= 1) < 2)
        {
            margin = Math.Max(margin, pageWidth - all.Min(l => l.X)); // chưa đủ dòng để biết lề phải: coi như bằng lề trái
        }

        var word = below.Text.Split(' ')[0].Length * below.Width / Math.Max(1, below.Text.Length);
        return Right(above) + 0.2 * above.Style.Size + word > margin - 0.5 * above.Style.Size;
    }
}
