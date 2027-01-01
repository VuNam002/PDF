using System.Text;

namespace PdfTricc.Application.Common.Models;

/// <summary>Một dòng chữ bôi được trên trang scan.</summary>
/// <param name="Turn">Số góc vuông dòng chữ quay ngược chiều kim đồng hồ; 0 là nằm ngang.</param>
/// <param name="Edges">Mép trước của từng ký tự, thêm mép sau của ký tự cuối, theo phần (0 tới 1) của bề dài dòng.</param>
/// <param name="IsHidden">Chữ ẩn trên ảnh; không thì là chữ thật gõ đè lên trang scan.</param>
public sealed record PdfInkLine(string Text, PdfRect Bounds, int Turn, float[] Edges, bool IsHidden)
{
    public bool IsUpright => Turn % 2 != 0;

    public double Length => IsUpright ? Bounds.Height : Bounds.Width;

    public double Height => IsUpright ? Bounds.Width : Bounds.Height;

    /// <summary>Đổi sang hướng đọc của dòng: Along tăng dần theo chữ, Across tăng dần từ dòng trên xuống dòng dưới.</summary>
    public (double Along, double Across) Read(double x, double y) => Turn switch
    {
        1 => (-y, x),
        2 => (-x, -y),
        3 => (y, -x),
        _ => (x, y),
    };

    public double Start => Turn switch { 1 => -Bounds.Bottom, 2 => -Bounds.Right, 3 => Bounds.Y, _ => Bounds.X };

    public double Middle => Read(Bounds.X + Bounds.Width / 2, Bounds.Y + Bounds.Height / 2).Across;

    /// <summary>Khung của các ký tự từ <paramref name="from"/> tới trước <paramref name="to"/>.</summary>
    public PdfRect Part(int from, int to)
    {
        var (a, b) = (Edges[from] * Length, Edges[to] * Length);
        return Turn switch
        {
            1 => Bounds with { Y = Bounds.Bottom - b, Height = b - a },
            2 => Bounds with { X = Bounds.Right - b, Width = b - a },
            3 => Bounds with { Y = Bounds.Y + a, Height = b - a },
            _ => Bounds with { X = Bounds.X + a, Width = b - a },
        };
    }
}

/// <summary>Chỗ đứng trong chữ: trước ký tự thứ <paramref name="At"/> của dòng.</summary>
public readonly record struct PdfInkSpot(int Line, int At) : IComparable<PdfInkSpot>
{
    public int CompareTo(PdfInkSpot other) => (Line, At).CompareTo((other.Line, other.At));
}

/// <summary>Phần chữ đang bôi.</summary>
/// <param name="Parts">Khung từng đoạn, đúng cỡ dòng chữ, để tính chỗ gạch chân.</param>
/// <param name="Bands">Như trên nhưng hai dòng sát nhau thì không đè lên nhau, để tô màu.</param>
public sealed record PdfInkPick(PdfInkSpot From, PdfInkSpot To, string Text, int Turn, IReadOnlyList<PdfRect> Parts, IReadOnlyList<PdfRect> Bands)
{
    public bool IsUpright => Turn % 2 != 0;
}

/// <summary>Chữ trên một trang scan có lớp chữ ẩn, xếp theo thứ tự đọc, để bôi bằng chuột như trong trình duyệt.</summary>
public sealed class PdfInk
{
    public static readonly PdfInk Empty = new([]);

    private readonly List<PdfInkLine> _lines = [];
    private readonly List<int> _rows = []; // dòng nhìn thấy mà mỗi mảnh thuộc về: một dòng hay bị tách thành nhiều mảnh, nhất là trong bảng

    private readonly Dictionary<int, double> _gutters = []; // khe giữa hai cột chữ, theo hướng chữ

    public PdfInk(IEnumerable<PdfInkLine> lines)
    {
        var row = -1;
        foreach (var turned in lines.GroupBy(l => l.Turn).OrderBy(g => g.Key).SelectMany(g => Blocks([.. g])))
        {
            var open = new List<PdfInkLine>();
            foreach (var line in turned.OrderBy(l => l.Middle))
            {
                if (open.Count > 0 && line.Middle - open[0].Middle > 0.4 * Math.Min(line.Height, open[0].Height))
                {
                    Close(open);
                }

                open.Add(line);
            }

            Close(open);
        }

        void Close(List<PdfInkLine> open)
        {
            row++;
            _lines.AddRange(open.OrderBy(l => l.Start));
            _rows.AddRange(Enumerable.Repeat(row, open.Count));
            open.Clear();
        }
    }

    public IReadOnlyList<PdfInkLine> Lines => _lines;

    /// <summary>Trang hai cột thì đọc hết cột trái rồi mới sang cột phải; dòng vắt ngang cả hai cột chia trang thành từng khúc.</summary>
    private IEnumerable<IEnumerable<PdfInkLine>> Blocks(List<PdfInkLine> lines)
    {
        if (Gutter(lines) is not { } gutter)
        {
            return [lines];
        }

        _gutters[lines[0].Turn] = gutter;
        var across = lines.Where(l => Side(l, gutter) == 0).Select(l => l.Middle).Order().ToList();
        return lines.GroupBy(l => (Part: across.Count(m => m <= l.Middle), Side: Side(l, gutter))).OrderBy(g => g.Key);
    }

    private static int Side(PdfInkLine line, double gutter) => line.Start + line.Length <= gutter + 2 ? 1 : line.Start >= gutter - 2 ? 2 : 0;

    /// <summary>Khe trống gần giữa trang mà hai bên đều là văn xuôi. Bảng cũng có khe nhưng chữ trong ô ngắn, phải đọc theo hàng.</summary>
    private static double? Gutter(List<PdfInkLine> lines)
    {
        const int FewestLines = 8;
        if (lines.Count < 2 * FewestLines)
        {
            return null;
        }

        var (first, last) = (lines.Min(l => l.Start), lines.Max(l => l.Start + l.Length));
        var best = Enumerable.Range(35, 31).Select(i => first + (last - first) * i / 100).Select(x => (At: x, Crossed: lines.Where(l => Side(l, x) == 0).Sum(l => l.Text.Length))).ToList();
        var least = best.Min(b => b.Crossed);
        var clear = best.FindAll(b => b.Crossed == least);
        var at = clear[clear.Count / 2].At;
        return least <= 0.1 * lines.Sum(l => l.Text.Length) && IsProse(1, at - first) && IsProse(2, last - at) ? at : null;

        bool IsProse(int side, double width)
        {
            var own = lines.FindAll(l => Side(l, at) == side);
            return own.Count(l => l.Length >= width / 2) >= FewestLines && own.Where(l => l.Length >= width / 2).Sum(l => l.Text.Length) >= 0.5 * own.Sum(l => l.Text.Length);
        }
    }

    /// <summary>Chỗ trong chữ ẩn ngay dưới con trỏ; null nếu con trỏ không ở trên chữ.</summary>
    public PdfInkSpot? At(double x, double y)
    {
        var best = (Line: -1, Far: double.MaxValue);
        for (var i = 0; i < _lines.Count; i++)
        {
            var line = _lines[i];
            var (along, across) = line.Read(x, y);
            var (off, far) = (Math.Max(line.Start - along, along - line.Start - line.Length), Math.Abs(across - line.Middle));
            if (line.IsHidden && off <= line.Height / 3 && far <= 0.6 * line.Height && far < best.Far)
            {
                best = (i, far);
            }
        }

        return best.Line < 0 ? null : Spot(best.Line, x, y);
    }

    /// <summary>Chỗ gần con trỏ nhất trong các dòng cùng hướng với chỗ bắt đầu.</summary>
    public PdfInkSpot Near(PdfInkSpot start, double x, double y)
    {
        var (turn, best) = (_lines[start.Line].Turn, (Line: start.Line, Far: double.MaxValue));
        double? gutter = _gutters.TryGetValue(turn, out var known) ? known : null;
        for (var i = 0; i < _lines.Count; i++)
        {
            var line = _lines[i];
            if (line.Turn != turn)
            {
                continue;
            }

            var (along, across) = line.Read(x, y);
            var off = Math.Max(0, Math.Max(line.Start - along, along - line.Start - line.Length));
            var away = Math.Abs(across - line.Middle);
            var far = Math.Max(0, away - 0.5 * line.Height) * 20 + off + away * 0.1; // đúng dòng trước, đúng ô sau
            if (gutter is { } split && Side(line, split) is var side and not 0 && side != (along < split ? 1 : 2))
            {
                far += 1e6; // con trỏ ở cột nào thì bôi trong cột đó
            }

            if (far < best.Far)
            {
                best = (i, far);
            }
        }

        return Spot(best.Line, x, y);
    }

    private PdfInkSpot Spot(int index, double x, double y)
    {
        var line = _lines[index];
        var at = (line.Read(x, y).Along - line.Start) / Math.Max(1e-6, line.Length);
        var spot = 0;
        while (spot < line.Text.Length && at > (line.Edges[spot] + line.Edges[spot + 1]) / 2)
        {
            spot++;
        }

        return new PdfInkSpot(index, spot);
    }

    /// <summary>Từ nằm dưới con trỏ.</summary>
    public (PdfInkSpot From, PdfInkSpot To) WordAt(PdfInkSpot near, double x, double y)
    {
        var line = _lines[near.Line];
        var at = (line.Read(x, y).Along - line.Start) / Math.Max(1e-6, line.Length);
        var on = Math.Clamp(at < line.Edges[near.At] ? near.At - 1 : near.At, 0, line.Text.Length - 1);
        if (on > 0 && char.IsWhiteSpace(line.Text[on]))
        {
            on--; // bấm vào khoảng trắng thì lấy từ đứng trước
        }

        var kind = Kind(line.Text[on]);
        var (from, to) = (on, on + 1);
        while (from > 0 && Kind(line.Text[from - 1]) == kind)
        {
            from--;
        }

        while (to < line.Text.Length && Kind(line.Text[to]) == kind)
        {
            to++;
        }

        return (near with { At = from }, near with { At = to });

        static int Kind(char c) => char.IsWhiteSpace(c) ? 0 : char.IsLetterOrDigit(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.NonSpacingMark ? 1 : 2;
    }

    /// <summary>Cả dòng nhìn thấy.</summary>
    public (PdfInkSpot From, PdfInkSpot To) RowAt(PdfInkSpot near)
    {
        var (first, last) = (_rows.IndexOf(_rows[near.Line]), _rows.LastIndexOf(_rows[near.Line]));
        return (new PdfInkSpot(first, 0), new PdfInkSpot(last, _lines[last].Text.Length));
    }

    /// <summary>Nới phần đang bôi cho trọn từ, bỏ dấu cách ở hai đầu; null nếu chỉ bôi trúng dấu cách.</summary>
    public PdfInkPick? Words(PdfInkPick pick)
    {
        var (from, to) = (pick.From, pick.To);
        while (from.Line < to.Line && string.IsNullOrWhiteSpace(_lines[from.Line].Text[from.At..]))
        {
            from = new PdfInkSpot(from.Line + 1, 0);
        }

        while (to.Line > from.Line && string.IsNullOrWhiteSpace(_lines[to.Line].Text[..to.At]))
        {
            to = new PdfInkSpot(to.Line - 1, _lines[to.Line - 1].Text.Length);
        }

        var (head, tail, start, end) = (_lines[from.Line].Text, _lines[to.Line].Text, from.At, to.At);
        while (start < head.Length && char.IsWhiteSpace(head[start]))
        {
            start++;
        }

        while (start > 0 && !char.IsWhiteSpace(head[start - 1]))
        {
            start--;
        }

        while (end > 0 && char.IsWhiteSpace(tail[end - 1]))
        {
            end--;
        }

        while (end < tail.Length && !char.IsWhiteSpace(tail[end]))
        {
            end++;
        }

        (from, to) = (new PdfInkSpot(from.Line, start), new PdfInkSpot(to.Line, end));
        return from.CompareTo(to) < 0 ? Pick(from, to) : null;
    }

    /// <summary>Tách phần đang bôi ra từng dòng nhìn thấy.</summary>
    public IReadOnlyList<PdfInkPick> Rows(PdfInkPick pick) =>
        [.. Enumerable.Range(pick.From.Line, pick.To.Line - pick.From.Line + 1).GroupBy(i => _rows[i])
            .Select(g => Pick(g.First() == pick.From.Line ? pick.From : new PdfInkSpot(g.First(), 0), g.Last() == pick.To.Line ? pick.To : new PdfInkSpot(g.Last(), _lines[g.Last()].Text.Length))).OfType<PdfInkPick>()];

    /// <summary>Nới ra hết dòng ở hai đầu, dừng ở khoảng hở rộng (ô bảng bên cạnh, dấu đầu dòng).</summary>
    public PdfInkPick Touching(PdfInkPick pick)
    {
        var (from, to) = (pick.From.Line, pick.To.Line);
        while (from > 0 && Touches(from - 1))
        {
            from--;
        }

        while (to < _lines.Count - 1 && Touches(to))
        {
            to++;
        }

        return Pick(new PdfInkSpot(from, 0), new PdfInkSpot(to, _lines[to].Text.Length)) ?? pick;

        bool Touches(int left) => _rows[left] == _rows[left + 1] && _lines[left + 1].Start - _lines[left].Start - _lines[left].Length < 0.8 * _lines[left + 1].Height;
    }

    /// <summary>Bỏ dấu đầu dòng đứng rời ("-", "a.", "3.1.") khỏi dòng đang bôi.</summary>
    public PdfInkPick WithoutMarker(PdfInkPick row)
    {
        for (var i = row.From.Line; row.Parts.Count > 1 && i < row.To.Line && _lines[i].Text.Trim().Length <= 6; i++)
        {
            if (Pick(new PdfInkSpot(i + 1, 0), row.To) is { } rest && rest.Parts.Count < row.Parts.Count)
            {
                return rest;
            }
        }

        return row;
    }

    /// <summary>Phần chữ nằm dưới một vệt tô sáng; null nếu khung đó không phải vệt tô của một dòng chữ.</summary>
    public PdfInkPick? Under(PdfRect mark)
    {
        var (x, y) = (mark.X + mark.Width / 2, mark.Y + mark.Height / 2);
        var inside = Enumerable.Range(0, _lines.Count).Where(i => _lines[i] is { IsUpright: false } l && Math.Abs(l.Bounds.Y + l.Bounds.Height / 2 - y) < 0.4 * l.Height && mark.Height < 1.5 * l.Height
            && l.Bounds.X < mark.Right - 1 && l.Bounds.Right > mark.X + 1).ToList();
        if (inside.Count == 0 || inside.Exists(i => _rows[i] != _rows[inside[0]] || _lines[i].Turn != 0) || !inside.Exists(i => _lines[i].IsHidden))
        {
            return null;
        }

        return Pick(Spot(inside[0], mark.X, y), Spot(inside[^1], mark.Right, y)) is { } pick && pick.Parts.Any(p => p.X - 1 <= x && p.Right + 1 >= x) ? pick : null;
    }

    /// <summary>Mọi chữ cùng hướng với phần lớn trang; null nếu trang không có chữ.</summary>
    public PdfInkPick? All()
    {
        if (_lines.Count == 0)
        {
            return null;
        }

        var turn = _lines.GroupBy(l => l.Turn).MaxBy(g => g.Sum(l => l.Text.Length))!.Key;
        var (first, last) = (_lines.FindIndex(l => l.Turn == turn), _lines.FindLastIndex(l => l.Turn == turn));
        return Pick(new PdfInkSpot(first, 0), new PdfInkSpot(last, _lines[last].Text.Length));
    }

    /// <summary>Phần chữ giữa hai chỗ, theo chiều nào cũng được; null nếu chưa có ký tự nào.</summary>
    public PdfInkPick? Pick(PdfInkSpot a, PdfInkSpot b)
    {
        var (from, to) = a.CompareTo(b) <= 0 ? (a, b) : (b, a);
        var text = new StringBuilder();
        var rows = new List<List<PdfRect>>();
        var (row, upright) = (-1, _lines[from.Line].IsUpright);
        for (var i = from.Line; i <= to.Line; i++)
        {
            var line = _lines[i];
            var (start, end) = (i == from.Line ? from.At : 0, i == to.Line ? to.At : line.Text.Length);
            while (end > start && i != to.Line && char.IsWhiteSpace(line.Text[end - 1]))
            {
                end--;
            }

            if (end <= start)
            {
                continue;
            }

            if (_rows[i] != row)
            {
                text.Append(row < 0 ? string.Empty : Environment.NewLine);
                rows.Add([]);
                row = _rows[i];
            }
            else if (text.Length > 0 && !char.IsWhiteSpace(text[^1]))
            {
                text.Append(' ');
            }

            text.Append(line.Text, start, end - start);
            var part = line.Part(start, end);
            if (rows[^1] is [.., var last] && Gap(last, part) < 0.8 * line.Height)
            {
                rows[^1][^1] = last.Union(part); // mảnh sát nhau thì liền một vệt
            }
            else
            {
                rows[^1].Add(part);
            }
        }

        return rows.Count == 0 ? null : new PdfInkPick(from, to, text.ToString(), _lines[from.Line].Turn, [.. rows.SelectMany(r => r)], Apart(rows, upright));

        double Gap(PdfRect one, PdfRect two) => upright
            ? Math.Max(one.Y, two.Y) - Math.Min(one.Bottom, two.Bottom)
            : Math.Max(one.X, two.X) - Math.Min(one.Right, two.Right);
    }

    // Khung dòng chữ cao hơn khoảng cách dòng thì hai vệt đè lên nhau thành sọc đậm: chia đôi chỗ đè.
    private static List<PdfRect> Apart(List<List<PdfRect>> rows, bool upright)
    {
        var reach = rows.ConvertAll(r => upright ? (From: r.Min(p => p.Y), To: r.Max(p => p.Bottom)) : (From: r.Min(p => p.X), To: r.Max(p => p.Right)));
        var spans = rows.ConvertAll(r => upright ? (From: r.Min(p => p.X), To: r.Max(p => p.Right)) : (From: r.Min(p => p.Y), To: r.Max(p => p.Bottom)));
        for (var i = 1; i < spans.Count; i++)
        {
            var (one, two) = spans[i - 1].From <= spans[i].From ? (i - 1, i) : (i, i - 1);
            if (spans[one].To > spans[two].From && reach[one].From < reach[two].To && reach[two].From < reach[one].To)
            {
                var middle = Math.Clamp((spans[one].To + spans[two].From) / 2, spans[one].From, spans[two].To);
                (spans[one], spans[two]) = ((spans[one].From, middle), (middle, spans[two].To));
            }
        }

        return [.. rows.SelectMany((r, i) => r.Select(p => Cut(p, spans[i].From, spans[i].To))).Where(p => p is { Width: > 0.1, Height: > 0.1 })];

        PdfRect Cut(PdfRect part, double from, double to) => upright
            ? part with { X = Math.Max(part.X, from), Width = Math.Min(part.Right, to) - Math.Max(part.X, from) }
            : part with { Y = Math.Max(part.Y, from), Height = Math.Min(part.Bottom, to) - Math.Max(part.Y, from) };
    }
}
