using System.Text.RegularExpressions;

namespace PdfTricc.Application.Common.Models;

/// <summary>
/// PDF không ghi đoạn văn, chỉ có từng dòng rời. Đoạn là các dòng liền nhau cùng font, cỡ, lề trái và khoảng cách, dòng trên phải đầy
/// tới lề phải. Có chữ khác nằm ngang hàng (mục lục, bảng, nhiều cột) thì không phải đoạn: để sửa từng dòng.
/// </summary>
public static class PdfParagraph
{
    private const double SameEdge = 1.5; // điểm
    private const string Marker = @"[•▪◦‣●○■□➢✓❖·\uF0B7\uF0A7\uF0D8\uF0FC\uF076–—\-+*]|\(?\d{1,3}[.)]|\(?[a-zA-ZđĐ][.)]";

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
            if (IsAxis([above, .. group]))
            {
                group.Insert(0, above);
                continue;
            }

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
            && (Math.Abs(below.X - group[^1].X) <= SameEdge || (group.Count == 1 && IsFirstLine(group[0], below)) || IsAxis([.. group, below])))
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

    // ---- Kiểu đoạn ----

    /// <summary>Kiểu của đoạn đang thấy trên trang; phần nào không đoán được thì null.</summary>
    public static PdfParagraphFormat Read(IReadOnlyList<PdfTextLine> lines, IReadOnlyList<PdfTextLine> group, double pageWidth)
    {
        var size = group[0].Style.Size;
        var spacing = group.Count > 1 ? Math.Round((Baseline(group[^1]) - Baseline(group[0])) / (group.Count - 1) / size / PdfParagraphFormat.Single, 2) : (double?)null;
        var marker = MarkerOf(lines, group[0]);
        var list = ListOf(marker?.Text ?? group[0].Text);
        if (group.Count > 1)
        {
            var align = AlignOf([.. group.Select(l => (l.X, Right(l)))], StartsWithMarker.IsMatch(group[0].Text));
            var even = group.Count == 2 && align == PdfAlign.Left && lines.Count(l => Math.Abs(Right(l) - Right(group[0])) < 1) > 2; // chỉ một dòng đầy: nhìn các đoạn khác
            return new PdfParagraphFormat(even ? PdfAlign.Justify : align, spacing, list);
        }

        var all = lines.Where(Upright).ToList();
        if (!Upright(group[0]) || HasNeighbour(all, group[0]))
        {
            return new PdfParagraphFormat(null, spacing, list);
        }

        var others = all.Where(l => l != group[0]).ToList();
        var left = LeftEdge([.. others.Select(l => l.X)]) ?? group[0].X;
        var column = (left, Math.Max(pageWidth - left, others.Select(Right).DefaultIfEmpty(0).Max()));
        return new PdfParagraphFormat(others.Any(l => Math.Abs(l.X - group[0].X) < 1) ? PdfAlign.Left : AlignOf((group[0].X, Right(group[0])), column, size), spacing, list);
    }

    /// <summary>Căn lề của đoạn nhiều dòng, theo hai đầu của từng dòng.</summary>
    /// <param name="marked">Dòng đầu có dấu đầu dòng nên thò ra trái.</param>
    public static PdfAlign AlignOf(IReadOnlyList<(double From, double To)> lines, bool marked)
    {
        static bool Same(IEnumerable<double> values) => values.Max() - values.Min() <= SameEdge;
        var ragged = !Same(lines.Select(l => l.From));
        if (ragged && !marked && Same(lines.Select(l => (l.From + l.To) / 2)))
        {
            return PdfAlign.Center;
        }

        if (Same(lines.Select(l => l.To)) && (!Same(lines.Skip(1).Select(l => l.From)) || (lines.Count == 2 && !marked && lines[1].From > lines[0].From + SameEdge)))
        {
            return PdfAlign.Right;
        }

        return lines.Count > 2 && Same(lines.SkipLast(1).Select(l => l.To)) ? PdfAlign.Justify : PdfAlign.Left;
    }

    /// <summary>Căn lề của một dòng đứng riêng, so với cột chữ chứa nó.</summary>
    public static PdfAlign AlignOf((double From, double To) line, (double Left, double Right) column, double size) =>
        line.From - column.Left <= size ? PdfAlign.Left
        : Math.Abs(line.From + line.To - column.Left - column.Right) <= 6 ? PdfAlign.Center
        : Math.Abs(line.To - column.Right) <= 3 ? PdfAlign.Right
        : PdfAlign.Left;

    /// <summary>Lề trái chung: mép trái nhất mà ít nhất hai dòng cùng dùng; null nếu mỗi dòng một chỗ.</summary>
    public static double? LeftEdge(IReadOnlyList<double> starts) =>
        starts.Where(x => starts.Count(o => Math.Abs(o - x) < 1) > 1).Cast<double?>().DefaultIfEmpty(null).Min();

    // ---- Dấu đầu dòng ----

    public static bool IsMarker(string word) => OnlyMarker.IsMatch(word);

    /// <summary>Dấu đầu dòng của chữ này, hoặc của chính dấu đứng rời.</summary>
    public static PdfList ListOf(string text)
    {
        var word = text.TrimStart().Split(' ')[0];
        return !IsMarker(word) ? PdfList.None : word != "o" && word.Any(char.IsLetterOrDigit) ? PdfList.Number : PdfList.Bullet;
    }

    /// <summary>Số ký tự của dấu đầu dòng cùng dấu cách sau nó; 0 là không có.</summary>
    public static int MarkerLength(string text)
    {
        var at = text.IndexOf(' ');
        if (!IsMarker(at < 0 ? text : text[..at]))
        {
            return 0;
        }

        while (at >= 0 && at < text.Length && text[at] == ' ')
        {
            at++;
        }

        return at < 0 ? text.Length : at;
    }

    public static string MarkerFor(PdfList list, int number) => list switch
    {
        PdfList.Bullet => "• ",
        PdfList.Number => $"{number}. ",
        _ => string.Empty,
    };

    /// <summary>Dấu đầu dòng nằm rời ngay trước dòng này; Word ghi dấu và chữ thành hai cụm cách xa nhau.</summary>
    public static PdfTextLine? MarkerOf(IReadOnlyList<PdfTextLine> lines, PdfTextLine line) =>
        Upright(line) ? Beside([.. lines.Where(Upright)], line).Where(l => IsMarkerOf(l, line) && line.X - Right(l) < 4 * line.Style.Size).MaxBy(l => l.X) : null;

    /// <summary>Dòng chữ mà dấu đứng rời này thuộc về; null nếu đây không phải dấu.</summary>
    public static PdfTextLine? OwnerOf(IReadOnlyList<PdfTextLine> lines, PdfTextLine marker) =>
        IsMarker(marker.Text.Trim()) ? lines.FirstOrDefault(l => l != marker && MarkerOf(lines, l) == marker) : null;

    /// <summary>Số cho đoạn bắt đầu ở dòng này: nối tiếp mục có số ngay bên trên, không có thì từ 1.</summary>
    public static int NumberFor(IReadOnlyList<PdfTextLine> lines, PdfTextLine line, double pageWidth)
    {
        var all = lines.Where(l => Upright(l) && OwnerOf(lines, l) is null).ToList();
        if (!Upright(line) || Next(all, line, up: true) is not { } above || Baseline(line) - Baseline(above) > 4 * line.Style.Size)
        {
            return 1;
        }

        var first = Of(lines, above, pageWidth)[0];
        var digits = Regex.Match(MarkerOf(lines, first)?.Text ?? first.Text, @"^\s*\(?(\d{1,3})[.)](\s|$)");
        return digits.Success ? int.Parse(digits.Groups[1].Value) + 1 : 1;
    }

    /// <summary>Các dòng căn giữa hoặc căn phải: lề trái so le nhưng chung trục giữa hoặc chung lề phải.</summary>
    private static bool IsAxis(IReadOnlyList<PdfTextLine> lines) =>
        !lines.Any(l => StartsWithMarker.IsMatch(l.Text)) && AlignOf([.. lines.Select(l => (l.X, Right(l)))], false) is PdfAlign.Center or PdfAlign.Right;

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
            && gap >= 0.9 * above.Style.Size && gap <= 2.4 * above.Style.Size
            && !IsStart(all, below) && IsFull(all, above, below, pageWidth);
    }

    /// <summary>Dòng trên hết chỗ cho từ đầu tiên của dòng dưới, tức là xuống dòng vì hết giấy chứ không phải vì sang đoạn mới.</summary>
    private static bool IsFull(List<PdfTextLine> all, PdfTextLine above, PdfTextLine below, double pageWidth)
    {
        // Chỉ so với các dòng cùng lề trái, dòng trên và dòng trước nó: dòng ở mục khác dài bằng nhau chỉ là tình cờ.
        var around = all.Where(l => l == above || Math.Abs(l.X - below.X) <= SameEdge || l == Next(all, above, up: true)).ToList();
        var margin = around.Where(l => l == above || Math.Abs(l.X - below.X) <= SameEdge).Max(Right);
        if (around.Count(l => Math.Abs(Right(l) - margin) <= 1) < 2)
        {
            margin = Math.Max(margin, pageWidth - all.Min(l => l.X)); // chưa đủ dòng để biết lề phải: coi như bằng lề trái
        }

        var word = below.Text.Split(' ')[0].Length * below.Width / Math.Max(1, below.Text.Length);
        if (Math.Abs(above.X - below.X) > SameEdge && IsAxis([above, below]))
        {
            // Căn giữa, căn phải: so bề rộng dòng với bề rộng của cột chữ.
            var left = all.Min(l => l.X);
            return above.Width + 0.2 * above.Style.Size + word > Math.Max(pageWidth - left, all.Max(Right)) - left - 0.5 * above.Style.Size;
        }

        return Right(above) + 0.2 * above.Style.Size + word > margin - 0.5 * above.Style.Size;
    }
}
