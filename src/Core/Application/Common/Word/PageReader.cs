using System.Text.RegularExpressions;
using PdfTricc.Application.Common.Models;

namespace PdfTricc.Application.Common.Word;

/// <summary>
/// Dựng lại một trang thành các khối theo thứ tự đọc: đoạn văn, bảng, hình. PDF chỉ có chữ và nét rời rạc nên mọi thứ đều suy ra từ vị trí.
/// </summary>
/// <param name="right">Lề phải của cột chữ trên trang.</param>
internal sealed partial class PageReader(PdfPageLayout layout, int page, double left, double right, double spacing, bool justified)
{
    private const double PageShare = 0.85; // phủ chừng này trang là nền hoặc khung trang
    private const int ManyLetters = 400;   // hình có nhiều chữ hơn thì là nền trang trí, chữ phải sửa được

    /// <summary>Một dòng chữ (kèm dấu đầu dòng nếu có) hoặc một hình, bảng nhỏ đứng giữa các dòng.</summary>
    private sealed record Item(PdfRect Bounds, Line? Text, WordBlock? Block);

    /// <summary>Một dòng cùng kiểu của từng phần; <c>Marker</c> là dấu đầu dòng nằm rời phía trước.</summary>
    private sealed record Line(PdfTextLine Source, IReadOnlyList<WordRun> Runs, Line? Marker = null)
    {
        /// <summary>Chữ sau dấu đầu dòng bắt đầu ở đâu, khi dấu và chữ nằm chung một dòng.</summary>
        public double? Body { get; init; }

        public double Size => Source.Style.Size;

        public double Base => Source.Y + Source.Height * 0.95 / 1.2;

        public double End => Source.X + Source.Width;

        public PdfRect Box => new(Source.X, Source.Y, Source.Width, Source.Height);
    }

    public WordPage Read()
    {
        var size = layout.Size;
        var whole = new PdfRect(0, 0, size.Width, size.Height);
        var lines = Split(layout.Lines.Where(l => Math.Abs(l.Angle) < 3).Select(Readable));
        var (looks, skip) = Decorate(lines);
        var texts = looks.Select(l => l.Box).ToList();
        var tables = TableFinder.Find(layout.Shapes, skip, texts).ToList();
        var used = new HashSet<int>(skip);

        WordPageBorder? border = null;
        foreach (var frame in tables.Where(t => t.IsSingle && whole.ShareInside(t.Bounds) > 0.5).OrderByDescending(t => t.Bounds.Width).ToList())
        {
            if (frame.Cells[0].Top is { } edge)
            {
                border = border is null ? new WordPageBorder(frame.Bounds, edge.Color, edge.Width, false) : border with { Double = true };
            }

            used.UnionWith(frame.Shapes);
            tables.Remove(frame);
        }

        tables.ForEach(t => used.UnionWith(t.Shapes));
        var (blocks, taken) = Drawings(used, looks, tables, whole);
        var pictures = Pictures(looks, taken, whole);
        blocks.AddRange(pictures);

        // Chữ xoay dọc, chữ chéo thì giữ thành hình; Word không xếp được nó vào dòng chảy.
        blocks.AddRange(layout.Lines.Where(l => Math.Abs(l.Angle) >= 3).Select(l => new PdfRect(l.Line.X, l.Line.Y, l.Line.Width, l.Line.Height))
            .Where(b => b is { Width: > 1, Height: > 1 } && !taken.Exists(t => TableFinder.IsIn(b, t))).Select(b => new WordPicture(b, page, null) { Behind = looks.Exists(l => l.Box.ShareInside(b) > 0.3) }));
        var free = looks.Where(l => !taken.Any(t => TableFinder.IsIn(l.Box, t))).ToList();

        var behind = blocks.OfType<WordPicture>().Where(p => p.Behind).ToList();
        var items = free.Select(l => new Item(l.Box, l, null)).Concat(blocks.Except(behind).Select(b => new Item(b.Bounds, null, b))).ToList();
        var result = Region(items, tables, left, right, inCell: false);
        return new WordPage(page, size, [.. behind, .. result]) { Border = border, IsScan = layout.Kind == PdfPageTextKind.Scan };
    }

    // ---- Chữ ----

    /// <summary>Đổi dấu của font biểu tượng sang ký tự thường, và sang font có sẵn ký tự đó.</summary>
    private static PdfLayoutLine Readable(PdfLayoutLine line)
    {
        if (!line.Runs.Any(r => IsSymbol(r.Style.Family) || IsDingbat(r.Text) || r.Text.Any(c => c is >= '\uE000' and <= '\uF8FF')))
        {
            return line;
        }

        var runs = line.Runs.Select(r => Clean(r.Text, r.Style.Family) is var text && (text != r.Text || IsDingbat(text))
            ? r with { Text = text, Style = r.Style with { Family = text.All(c => " •▪→·-–".Contains(c)) ? "Arial" : SymbolFont } }
            : r).ToList();
        return line with { Runs = runs, Line = line.Line with { Text = string.Concat(runs.Select(r => r.Text)).TrimEnd(), Style = runs[0].Style } };
    }

    private const string SymbolFont = "Segoe UI Symbol";

    private static bool IsDingbat(string text) => !string.IsNullOrWhiteSpace(text) && text.All(c => " •▪→➢✓❖".Contains(c));

    private static bool IsSymbol(string family) => family.StartsWith("Wingdings", StringComparison.OrdinalIgnoreCase) || family.StartsWith("Symbol", StringComparison.OrdinalIgnoreCase);

    /// <summary>Dòng chữ vắt qua nét dọc của bảng là chữ của hai ô đứng sát nhau: tách ra.</summary>
    private List<PdfLayoutLine> Split(IEnumerable<PdfLayoutLine> lines)
    {
        var walls = layout.Shapes.Where(s => s.Kind != PdfLayoutShapeKind.Other && s.Bounds.Height > 6)
            .SelectMany(s => TableFinder.IsThin(s) ? new (double X, PdfRect Bounds)[] { (s.Bounds.X + s.Bounds.Width / 2, s.Bounds) } : [(s.Bounds.X, s.Bounds), (s.Bounds.Right, s.Bounds)]).ToList();
        var result = new List<PdfLayoutLine>();
        foreach (var line in lines)
        {
            var middle = line.Line.Y + line.Line.Height / 2;
            var part = new List<PdfLayoutRun>();
            foreach (var run in line.Runs)
            {
                if (part.Count > 0 && walls.Exists(w => w.X > part[^1].Right - 1 && w.X < run.X + 1 && w.Bounds.Y < middle && w.Bounds.Bottom > middle))
                {
                    result.Add(Part(line, part));
                    part = [];
                }

                part.Add(run);
            }

            if (part.Count > 0)
            {
                result.Add(Part(line, part));
            }
        }

        return result;

        static PdfLayoutLine Part(PdfLayoutLine line, List<PdfLayoutRun> runs) => runs.Count == line.Runs.Count ? line : line with
        {
            Runs = [.. runs],
            Line = line.Line with { X = runs[0].X, Width = runs[^1].Right - runs[0].X, Text = string.Concat(runs.Select(r => r.Text)).TrimEnd(), Style = runs[0].Style },
        };
    }

    /// <summary>Nét mảnh nằm sát dưới chữ là gạch chân, cắt ngang chữ là gạch ngang; ô màu vừa khít dòng là tô sáng.</summary>
    private (List<Line> Lines, HashSet<int> Used) Decorate(List<PdfLayoutLine> lines)
    {
        var used = new HashSet<int>();
        var marks = lines.ToDictionary(l => l, _ => new List<(double From, double To, int Kind, int Color)>());
        for (var i = 0; i < layout.Shapes.Count; i++)
        {
            var shape = layout.Shapes[i];
            var b = shape.Bounds;
            if (shape.Kind == PdfLayoutShapeKind.Other || b.Width < 2 || b.Height > 60)
            {
                continue;
            }

            foreach (var line in lines)
            {
                var (text, size) = (line.Line, line.Line.Style.Size);
                if (b.X < text.X - 0.4 * size || b.Right > text.X + text.Width + 0.4 * size)
                {
                    continue;
                }

                var baseline = text.Y + text.Height * 0.95 / 1.2;
                if (b.Height <= 2)
                {
                    var below = (b.Y + b.Height / 2 - baseline) / size;
                    if (below is > 0 and < 0.27 or > -0.45 and < -0.15)
                    {
                        marks[line].Add((b.X, b.Right, below > 0 ? 1 : 2, 0));
                        used.Add(i);
                        break;
                    }
                }
                else if (shape is { Fill: { } color, Stroke: null } && b.Height < 1.9 * size && b.Y < baseline - 0.6 * size && b.Bottom > baseline - 0.05 * size)
                {
                    marks[line].Add((b.X, b.Right, 3, color));
                    used.Add(i);
                    break;
                }
            }
        }

        return ([.. lines.Select(l => new Line(l.Line, Runs(l, marks[l])) { Body = BodyOf(l) })], used);
    }

    private static double? BodyOf(PdfLayoutLine line)
    {
        var length = PdfParagraph.MarkerLength(string.Concat(line.Runs.Select(r => r.Text)));
        if (length == 0)
        {
            return null;
        }

        var at = 0;
        foreach (var run in line.Runs)
        {
            if (at >= length)
            {
                return run.X;
            }

            if (at + run.Text.Length > length)
            {
                return run.X + run.Width * (length - at) / run.Text.Length;
            }

            at += run.Text.Length;
        }

        return null;
    }

    private static List<WordRun> Runs(PdfLayoutLine line, List<(double From, double To, int Kind, int Color)> marks)
    {
        var runs = new List<WordRun>();
        foreach (var run in line.Runs)
        {
            var text = run.Text;
            var widths = new double[text.Length + 1]; // chỗ gần đúng của từng chữ: dấu và chữ gầy chiếm nửa chữ thường
            for (var k = 0; k < text.Length; k++)
            {
                widths[k + 1] = widths[k] + (text[k] is 'i' or 'l' or 't' or 'j' or 'f' or 'r' or 'I' || !char.IsLetterOrDigit(text[k]) ? 0.55 : char.IsUpper(text[k]) || text[k] is 'm' or 'w' ? 1.45 : 1);
            }

            var step = run.Width / Math.Max(0.5, widths[text.TrimEnd().Length]);
            var cuts = new SortedSet<int> { 0, text.Length };
            foreach (var mark in marks.Where(m => m.From < run.Right && m.To > run.X))
            {
                cuts.Add(Near(mark.From, k => char.IsWhiteSpace(text[k - 1])));
                cuts.Add(Near(mark.To, k => !char.IsLetterOrDigit(text[k])));
            }

            var ends = cuts.ToList();
            for (var i = 1; i < ends.Count; i++)
            {
                var middle = run.X + (widths[ends[i - 1]] + widths[ends[i]]) / 2.0 * step;
                var here = marks.Where(m => m.From <= middle && m.To >= middle).ToList();
                var next = new WordRun(text[ends[i - 1]..ends[i]], run.Style)
                {
                    Raise = run.Raise,
                    Underline = here.Exists(m => m.Kind == 1),
                    Strike = here.Exists(m => m.Kind == 2),
                    Highlight = here.Where(m => m.Kind == 3).Select(m => (int?)m.Color).LastOrDefault(),
                };
                if (runs.Count > 0 && runs[^1].SameLook(next))
                {
                    runs[^1] = next with { Text = runs[^1].Text + next.Text };
                }
                else
                {
                    runs.Add(next);
                }
            }

            // Bề rộng từng chữ không đều nên chỗ cắt chỉ gần đúng: kéo về đầu hoặc cuối từ gần nhất.
            int Near(double x, Func<int, bool> isEdge)
            {
                var at = (x - run.X) / Math.Max(0.01, step);
                return Enumerable.Range(0, text.Length + 1).Where(k => k == 0 || k == text.Length || isEdge(k)).MinBy(k => Math.Abs(widths[k] - at));
            }
        }

        return runs;
    }

    // Font biểu tượng của Word dùng mã riêng, sang máy khác thành ô vuông.
    private static string Clean(string text, string family) => string.Concat(text.Select(c => c switch
    {
        '\uF0B7' or '\uF06C' => '•',
        '\uF0A7' or '\uF06E' => '▪',
        '\uF0D8' => '➢',
        '\uF0FC' => '✓',
        '\uF076' => '❖',
        '\uF0E0' or '\uF0E8' => '→',
        '\uF02D' => '-',
        '§' when family.StartsWith("Wingdings", StringComparison.OrdinalIgnoreCase) => '▪',
        'Ø' when family.StartsWith("Wingdings", StringComparison.OrdinalIgnoreCase) => '➢',
        'v' when family.StartsWith("Wingdings", StringComparison.OrdinalIgnoreCase) => '❖',
        'l' when family.StartsWith("Wingdings", StringComparison.OrdinalIgnoreCase) => '•',
        'n' when family.StartsWith("Wingdings", StringComparison.OrdinalIgnoreCase) => '▪',
        'ü' when family.StartsWith("Wingdings", StringComparison.OrdinalIgnoreCase) => '✓',
        '·' when family.StartsWith("Symbol", StringComparison.OrdinalIgnoreCase) => '•',
        _ => c,
    }));

    // ---- Hình ----

    /// <summary>Gom các nét vẽ còn lại nằm gần nhau thành hình. Nét ngang đứng riêng thì là đường kẻ.</summary>
    /// <returns>Các khối, và những vùng mà chữ, ảnh bên trong đã thuộc về hình.</returns>
    private (List<WordBlock> Blocks, List<PdfRect> Taken) Drawings(HashSet<int> used, List<Line> lines, List<FoundTable> tables, PdfRect whole)
    {
        const double near = 5;
        const int many = 1500;
        var (blocks, taken) = (new List<WordBlock>(), new List<PdfRect>());
        var left = Enumerable.Range(0, layout.Shapes.Count).Where(i => !used.Contains(i)).ToList();
        var groups = new List<(PdfRect Bounds, int Count, PdfLayoutShape First)>();
        foreach (var i in left)
        {
            var shape = layout.Shapes[i];
            if (shape.Bounds.ShareInside(whole) <= 0 && shape.Bounds is not ({ Width: 0 } or { Height: 0 }))
            {
                continue;
            }

            Join(shape.Bounds, 1, shape);
        }

        foreach (var block in layout.Blocks.Where(b => b.ShareInside(whole) > 0))
        {
            Join(block, 3, new PdfLayoutShape(PdfLayoutShapeKind.Other, block, null, null, 0));
        }

        foreach (var (bounds, count, first) in groups)
        {
            if (count == 1 && first.Kind != PdfLayoutShapeKind.Other && bounds.Height <= 3.5)
            {
                if (bounds.Width > 12)
                {
                    blocks.Add(new WordRule(bounds, first.Stroke ?? first.Fill ?? 0, Math.Max(first.StrokeWidth, first.Fill is null ? 0 : bounds.Height)));
                }

                continue;
            }

            if ((count == 1 && first.Kind != PdfLayoutShapeKind.Other && bounds.Width <= 3.5) || (bounds.Width < 8 && bounds.Height < 8))
            {
                continue; // nét dọc lẻ, chấm trang trí
            }

            var area = Fit(bounds, whole);
            var inside = lines.Where(l => TableFinder.IsIn(l.Box, area)).ToList();
            if (inside.Sum(l => l.Source.Text.Length) > ManyLetters || (whole.ShareInside(area) > 0.5 && inside.Count > 0)
                || tables.Exists(t => t.Bounds.ShareInside(area) > 0.9))
            {
                blocks.Add(new WordPicture(area, page, null) { WithText = false, WithImages = false, Behind = true });
                continue;
            }

            if (count >= 5)
            {
                // Nhãn trục của biểu đồ nằm ngay ngoài các nét.
                var around = new PdfRect(area.X - 14, area.Y - 14, area.Width + 28, area.Height + 28);
                foreach (var label in lines.Where(l => l.Source.Width < 60 && l.Source.Text.Length < 14 && l.Box.ShareInside(around) > 0.6 && !tables.Exists(t => TableFinder.IsIn(l.Box, t.Bounds))))
                {
                    area = Fit(area.Union(label.Box), whole);
                }
            }

            blocks.Add(new WordPicture(area, page, null));
            taken.Add(area);
        }

        return (blocks, taken);

        void Join(PdfRect bounds, int count, PdfLayoutShape first)
        {
            if (groups.Count > many)
            {
                groups = [(groups.Aggregate(bounds, (a, g) => a.Union(g.Bounds)), groups.Sum(g => g.Count) + count, groups[0].First)];
                return;
            }

            for (var i = groups.Count - 1; i >= 0; i--)
            {
                var other = groups[i].Bounds;
                if (other.X - near < bounds.Right && other.Right + near > bounds.X && other.Y - near < bounds.Bottom && other.Bottom + near > bounds.Y)
                {
                    (bounds, count) = (bounds.Union(other), count + groups[i].Count);
                    groups.RemoveAt(i);
                    i = groups.Count; // khung vừa to ra, có thể chạm thêm nhóm đã xét
                }
            }

            groups.Add((bounds, count, first));
        }

        static PdfRect Fit(PdfRect area, PdfRect whole)
        {
            var (x, y) = (Math.Max(0, area.X - 1), Math.Max(0, area.Y - 1));
            return new PdfRect(x, y, Math.Min(whole.Right, area.Right + 1) - x, Math.Min(whole.Bottom, area.Bottom + 1) - y);
        }
    }

    private List<WordPicture> Pictures(List<Line> lines, List<PdfRect> taken, PdfRect whole)
    {
        var images = layout.Images.Where(i => i.Bounds is { Width: > 4, Height: > 4 } && i.Bounds.ShareInside(whole) > 0.05 && !taken.Any(t => i.Bounds.ShareInside(t) > 0.7)).ToList();
        var groups = new List<List<PdfLayoutImage>>();
        foreach (var image in images)
        {
            // Nhiều chương trình cắt một ảnh thành từng dải; ghép lại cho thành một hình.
            var same = groups.Find(g => g.Exists(o =>
                (Math.Abs(o.Bounds.X - image.Bounds.X) < 1 && Math.Abs(o.Bounds.Width - image.Bounds.Width) < 1 && (Math.Abs(o.Bounds.Bottom - image.Bounds.Y) < 1 || Math.Abs(image.Bounds.Bottom - o.Bounds.Y) < 1))
                || (Math.Abs(o.Bounds.Y - image.Bounds.Y) < 1 && Math.Abs(o.Bounds.Height - image.Bounds.Height) < 1 && (Math.Abs(o.Bounds.Right - image.Bounds.X) < 1 || Math.Abs(image.Bounds.Right - o.Bounds.X) < 1))));
            if (same is null)
            {
                groups.Add([image]);
            }
            else
            {
                same.Add(image);
            }
        }

        return [.. groups.Select(g =>
        {
            var bounds = g.Select(i => i.Bounds).Aggregate((a, b) => a.Union(b));
            return new WordPicture(bounds, page, g.Count == 1 ? g[0].Object : null)
            {
                WithText = false,
                Behind = whole.ShareInside(bounds) > PageShare || lines.Exists(l => TableFinder.IsIn(l.Box, bounds)),
            };
        })];
    }

    // ---- Xếp thành khối ----

    /// <summary>Các khối của một vùng (cả trang, hoặc một ô bảng) từ trên xuống.</summary>
    private List<WordBlock> Region(List<Item> items, IReadOnlyList<FoundTable> tables, double from, double to, bool inCell)
    {
        var outer = tables.Where(t => !tables.Any(o => o != t && o.Bounds.Width * o.Bounds.Height > t.Bounds.Width * t.Bounds.Height && t.Bounds.ShareInside(o.Bounds) > 0.95)).ToList();
        var rest = items.ToList();
        var placed = new List<Item>();
        foreach (var table in outer)
        {
            var inside = rest.Where(i => TableFinder.IsIn(i.Bounds, table.Bounds)).ToList();
            rest.RemoveAll(inside.Contains);
            var inner = tables.Where(t => t != table && t.Bounds.ShareInside(table.Bounds) > 0.95).ToList();
            placed.Add(new Item(table.Bounds, null, Fill(table, inside, inner)));
        }

        rest.AddRange(placed);
        var bands = Bands(Attach(rest));
        var blocks = new List<WordBlock>();
        for (var i = 0; i < bands.Count;)
        {
            var columns = Columns(bands, i, out var next);
            if (columns is null)
            {
                // Các hàng một cột liền nhau đọc chung, để nhận ra đoạn nhiều dòng.
                var run = new List<Item>();
                do
                {
                    run.AddRange(bands[i].SelectMany(c => c));
                    i++;
                }
                while (i < bands.Count && Columns(bands, i, out _) is null);

                blocks.AddRange(Flow(run, from, to, inCell));
                continue;
            }

            blocks.Add(columns);
            i = next;
        }

        return Space(blocks, inCell);
    }

    /// <summary>Gắn dấu đầu dòng nằm rời, và số trang ở cuối dãy chấm của mục lục, vào dòng của nó.</summary>
    private static List<Item> Attach(List<Item> items)
    {
        var lines = items.Where(i => i.Text is not null).Select(i => i.Text!).ToList();
        var sources = lines.Select(l => l.Source).ToList();
        var gone = new HashSet<Line>();
        var joined = new Dictionary<Line, Line>();
        foreach (var line in lines)
        {
            if (PdfParagraph.MarkerOf(sources, line.Source) is { } marker && lines.Find(l => l.Source == marker) is { } own && gone.Add(own))
            {
                joined[line] = line with { Marker = own };
            }
            else if ((HasLeader(line) || RomanLabel().IsMatch(line.Source.Text) is false && line.Source.Style.Bold) && lines.Where(l => l != line && RomanLabel().IsMatch(l.Source.Text.Trim()) && Math.Abs(l.Base - line.Base) < 3 && l.End <= line.Source.X && line.Source.X - l.End < 40).MaxBy(l => l.Source.X) is { } label && gone.Add(label))
            {
                // Word không coi "II." và tên mục là một cụm vì cách nhau bằng tab.
                joined[line] = HasLeader(line)
                    ? line with { Marker = label }
                    : new Line(line.Source with { Text = $"{label.Source.Text} {line.Source.Text}", X = label.Source.X, Width = line.End - label.Source.X }, [.. label.Runs, new WordRun(" ", label.Runs[^1].Style), .. line.Runs]);
            }
            else if (EndsWithDots().IsMatch(line.Source.Text)
                && lines.Where(l => l != line && Math.Abs(l.Base - line.Base) < 3 && l.Source.X > line.End - 2 && PageNumber().IsMatch(l.Source.Text.Trim())).MinBy(l => l.Source.X) is { } number && gone.Add(number))
            {
                var source = line.Source with { Text = line.Source.Text + " " + number.Source.Text, Width = number.End - line.Source.X };
                joined[line] = new Line(source, [.. line.Runs, new WordRun(" ", line.Runs[^1].Style), .. number.Runs]);
            }
        }

        return [.. items.Where(i => i.Text is null || !gone.Contains(i.Text)).Select(i => i.Text is { } l && joined.TryGetValue(l, out var with)
            ? new Item(with.Marker is { } m ? with.Box.Union(m.Box) : with.Box, with, null)
            : i)];
    }

    /// <summary>Chia theo hàng ngang; mỗi hàng là các cột cách nhau bởi khoảng trống.</summary>
    private static List<List<List<Item>>> Bands(List<Item> items)
    {
        var bands = new List<List<Item>>();
        var bottom = double.MinValue;
        foreach (var item in items.OrderBy(i => Top(i)).ThenBy(i => i.Bounds.X))
        {
            var (top, end) = (Top(item), item.Text is { } l ? l.Base + 0.1 * l.Size : item.Bounds.Bottom);
            if (bands.Count == 0 || top > bottom - 0.25 * Math.Min(end - top, 12))
            {
                bands.Add([]);
                bottom = double.MinValue;
            }

            bands[^1].Add(item);
            bottom = Math.Max(bottom, end);
        }

        return [.. bands.Select(band =>
        {
            var columns = new List<List<Item>>();
            var right = double.MinValue;
            foreach (var item in band.OrderBy(i => i.Bounds.X))
            {
                if (columns.Count == 0 || item.Bounds.X > right + 6)
                {
                    columns.Add([]);
                }

                columns[^1].Add(item);
                right = Math.Max(right, item.Bounds.Right);
            }

            return columns;
        })];

        static double Top(Item item) => item.Text is { } l ? l.Base - 0.75 * l.Size : item.Bounds.Y;
    }

    private static PdfRect Around(IEnumerable<Item> items) => items.Select(i => i.Bounds).Aggregate((a, b) => a.Union(b));

    /// <summary>Các hàng liền nhau có chung cách chia cột thành một bảng không khung. null là hàng này chỉ có một cột.</summary>
    private WordBlock? Columns(List<List<List<Item>>> bands, int first, out int next)
    {
        next = first + 1;
        if (bands[first].Count < 2)
        {
            return null;
        }

        var spans = bands[first].Select(c => Around(c)).Select(b => (From: b.X, To: b.Right)).ToList();
        var rows = new List<List<List<Item>>> { bands[first] };
        var waiting = 0; // số hàng một cột ở cuối, chỉ giữ nếu sau đó còn hàng nhiều cột
        for (var i = first + 1; i < bands.Count; i++)
        {
            var (above, here) = (Around(rows[^1].SelectMany(c => c)), Around(bands[i].SelectMany(c => c)));
            var height = bands[i].SelectMany(c => c).Max(t => t.Text?.Size ?? 12);
            var grown = Grow(spans, bands[i]);
            if (grown is null || here.Y - above.Bottom > 3.5 * height || (bands[i].Count == 1 && bands[i][0].Exists(t => t.Block is WordTable)))
            {
                break;
            }

            spans = grown;
            rows.Add(bands[i]);
            waiting = bands[i].Count < 2 ? waiting + 1 : 0;
        }

        // Hàng một cột sát ngay dưới trong cùng cột vẫn thuộc bảng nếu nó không bắt đầu từ lề trái (chữ dưới của cột phải).
        if (waiting > 0 && Around(rows[^waiting][0]).X < spans[0].To && !RunsOn(rows, waiting))
        {
            rows.RemoveRange(rows.Count - waiting, waiting);
        }

        next = first + rows.Count;
        if (rows.Count == 1 && rows[0].TrueForAll(c => c.Count == 1 && c[0].Text is { Marker: null }))
        {
            return Tabbed(rows[0]);
        }

        spans = [.. spans.OrderBy(s => s.From)];
        if (AsColumns(rows, spans) is { } newspaper)
        {
            return newspaper;
        }

        var x = new List<double> { Math.Min(left, spans[0].From) };
        x.AddRange(spans.Zip(spans.Skip(1), (a, b) => b.From - Math.Min(6, (b.From - a.To) / 2)));
        x.Add(Math.Max(right, spans[^1].To + 4));
        var table = rows.Select(r => spans.Select(s => r.Where(c => Around(c) is var b && b.X < s.To && b.Right > s.From).SelectMany(c => c).ToList()).ToList()).ToList();
        MergeRows(table, x);
        var y = new List<double> { Around(table[0].SelectMany(c => c)).Y };
        y.AddRange(table.Zip(table.Skip(1), (a, b) => Math.Max(Around(a.SelectMany(c => c)).Y + 1, Around(b.SelectMany(c => c)).Y)));
        y.Add(Around(table[^1].SelectMany(c => c)).Bottom);
        var cells = new List<WordCell>();
        for (var r = 0; r < table.Count; r++)
        {
            for (var c = 0; c < spans.Count; c++)
            {
                var bounds = new PdfRect(x[c], y[r], x[c + 1] - x[c], y[r + 1] - y[r]);
                cells.Add(new WordCell(r, c, 1, 1, bounds, table[r][c].Count == 0 ? [] : Region(table[r][c], [], x[c], x[c + 1], inCell: true)));
            }
        }

        for (var c = 0; c < spans.Count; c++)
        {
            var column = c;
            var own = cells.Where(k => k.Column == column).SelectMany(k => k.Blocks).OfType<WordParagraph>().Where(p => p.Marker is null).Select(p => p.Bounds).ToList();
            if (own.Count < 2 || Spread(own.Select(b => b.X)) < 4)
            {
                continue;
            }

            // Cột không khung thì không biết mép, chỉ biết các dòng có thẳng tâm hoặc thẳng mép phải với nhau không.
            var middle = own.Average(b => b.X + b.Width / 2);
            var half = Math.Min(middle - x[c], x[c + 1] - middle);
            var center = Spread(own.Select(b => b.X + b.Width / 2)) < 5;
            if (!center && Spread(own.Select(b => b.Right)) > 3)
            {
                continue;
            }

            for (var k = 0; k < cells.Count; k++)
            {
                if (cells[k].Column == column)
                {
                    cells[k] = cells[k] with
                    {
                        Blocks = [.. cells[k].Blocks.Select(b => b is WordParagraph { Marker: null } p
                            ? center
                                ? p with { Align = PdfAlign.Center, Left = middle - half, First = middle - half, Right = middle + half }
                                : p with { Align = PdfAlign.Right, Left = x[column], First = x[column], Right = own.Max(o => o.Right) }
                            : b)],
                    };
                }
            }
        }

        return new WordTable(new PdfRect(x[0], y[0], x[^1] - x[0], y[^1] - y[0]), x, y, cells);
    }

    private static double Spread(IEnumerable<double> values) => values.Max() - values.Min();

    /// <summary>Phần đuôi chỉ còn cột trái là do cột trái dài hơn, khi nó liền mạch với chữ phía trên.</summary>
    private bool RunsOn(List<List<List<Item>>> rows, int waiting)
    {
        var (above, below) = (rows[^(waiting + 1)][0].FindLast(i => i.Text is not null)?.Text, rows[^waiting][0].Find(i => i.Text is not null)?.Text);
        return above is not null && below is not null && below.Base - above.Base < 1.3 * spacing * PdfParagraphFormat.Single * above.Size
            && rows[^waiting..].All(r => Around(r[0]).Right < right - 0.2 * (right - left));
    }

    /// <summary>Hai, ba cột rộng ngang nhau, chữ kín cột: trang chia cột như báo chứ không phải bảng.</summary>
    private WordColumns? AsColumns(List<List<List<Item>>> rows, List<(double From, double To)> spans)
    {
        if (spans.Count is < 2 or > 3 || spans.Max(s => s.To - s.From) > 1.25 * spans.Min(s => s.To - s.From))
        {
            return null;
        }

        var parts = spans.Select(s => rows.SelectMany(r => r).Where(c => Around(c) is var b && b.X < s.To && b.Right > s.From).SelectMany(c => c).ToList()).ToList();
        for (var i = 0; i < parts.Count; i++)
        {
            var lines = parts[i].Where(p => p.Text is not null).ToList();
            var full = lines.Count(l => l.Bounds.Width > 0.85 * (spans[i].To - spans[i].From));
            if (lines.Count < 4 || full < 0.5 * lines.Count)
            {
                return null;
            }
        }

        return new WordColumns(Around(rows.SelectMany(r => r).SelectMany(c => c)),
            [.. parts.Zip(spans, (p, s) => new WordColumn(s.From, s.To, Region(p, [], s.From, s.To, inCell: false)))]);
    }

    /// <summary>Mở rộng các cột cho vừa hàng mới; null nếu hàng này chia cột khác hẳn.</summary>
    private static List<(double From, double To)>? Grow(List<(double From, double To)> spans, List<List<Item>> band)
    {
        var result = spans.ToList();
        foreach (var bounds in band.Select(c => Around(c)))
        {
            var over = Enumerable.Range(0, result.Count).Where(k => result[k].From < bounds.Right + 2 && result[k].To > bounds.X - 2).ToList();
            if (over.Count > 1 || (over.Count == 0 && band.Count == 1))
            {
                return null;
            }

            if (over.Count == 1)
            {
                result[over[0]] = (Math.Min(result[over[0]].From, bounds.X), Math.Max(result[over[0]].To, bounds.Right));
            }
            else
            {
                result.Add((bounds.X, bounds.Right));
            }
        }

        var sorted = result.OrderBy(s => s.From).ToList();
        return sorted.Zip(sorted.Skip(1), (a, b) => b.From - a.To).Any(gap => gap < 5) ? null : result;
    }

    /// <summary>Đoạn văn trong một cột chạy qua nhiều hàng thì các hàng đó là một (trang chia cột như báo).</summary>
    private void MergeRows(List<List<List<Item>>> table, List<double> x)
    {
        for (var c = 0; c < x.Count - 1; c++)
        {
            var column = table.SelectMany(r => r[c]).Where(i => i.Text is not null).Select(i => i.Text!.Source).ToList();
            for (var r = table.Count - 2; r >= 0; r--)
            {
                if (table[r][c].FindLast(i => i.Text is not null)?.Text is not { } last || last.End < x[c + 1] - 0.3 * (x[c + 1] - column.Min(l => l.X)))
                {
                    continue;
                }

                var group = PdfParagraph.Of(column, last.Source, x[c] + x[c + 1]);
                if (table[r + 1][c].Exists(i => i.Text is { } l && group.Contains(l.Source)))
                {
                    for (var k = 0; k < x.Count - 1; k++)
                    {
                        table[r][k].AddRange(table[r + 1][k]);
                    }

                    table.RemoveAt(r + 1);
                }
            }
        }
    }

    /// <summary>Vài cụm chữ trên cùng một dòng, cách nhau bằng khoảng trống: một đoạn có điểm dừng tab.</summary>
    private WordParagraph Tabbed(List<List<Item>> cells)
    {
        var lines = cells.Select(c => c[0].Text!).ToList();
        var runs = new List<WordRun>(lines[0].Runs);
        var tabs = new List<WordTab>();
        foreach (var line in lines.Skip(1))
        {
            var atRight = line == lines[^1] && Math.Abs(line.End - right) < 4;
            tabs.Add(new WordTab(atRight ? line.End : line.Source.X, atRight, false));
            runs.Add(new WordRun("\t", line.Runs[0].Style));
            runs.AddRange(line.Runs);
        }

        return new WordParagraph(Around(cells.SelectMany(c => c)), [runs])
        {
            Left = lines[0].Source.X, First = lines[0].Source.X, Spacing = spacing, Tabs = tabs, Baseline = lines.Max(l => l.Base), LastBaseline = lines.Max(l => l.Base),
        };
    }

    private WordTable Fill(FoundTable table, List<Item> items, IReadOnlyList<FoundTable> inner)
    {
        var cells = table.Cells.Select(cell =>
        {
            var inside = items.Where(i => TableFinder.IsIn(i.Bounds, cell.Bounds)).ToList();
            var blocks = Region(inside, [.. inner.Where(t => TableFinder.IsIn(t.Bounds, cell.Bounds))], cell.Bounds.X, cell.Bounds.Right, inCell: true);
            if (blocks.Count == 0)
            {
                return cell;
            }

            var (above, below) = (blocks[0].Bounds.Y - cell.Bounds.Y, cell.Bounds.Bottom - blocks[^1].Bounds.Bottom);
            return cell with { Blocks = blocks, Middle = above > 4 && Math.Abs(above - below) < Math.Max(4, 0.2 * (above + below)) };
        });
        return new WordTable(table.Bounds, table.X, table.Y, [.. cells]) { HasLines = table.HasLines };
    }

    // ---- Đoạn văn ----

    private List<WordBlock> Flow(List<Item> items, double from, double to, bool inCell)
    {
        var lines = items.Where(i => i.Text is not null).Select(i => i.Text!).ToList();
        var sources = lines.SelectMany(l => l.Marker is { } m ? new[] { m.Source, l.Source } : [l.Source]).ToList();
        var blocks = items.Where(i => i.Block is not null).Select(i => i.Block!).ToList();
        var done = new HashSet<Line>();
        var ordered = lines.OrderBy(l => l.Base).ThenBy(l => l.Source.X).ToList();
        foreach (var line in ordered)
        {
            if (done.Contains(line))
            {
                continue;
            }

            // Dòng trên còn thừa chỗ cho từ kế tiếp thì người viết đã tự xuống dòng: hai đoạn khác nhau.
            bool Fits(List<Line> own, int at)
            {
                var (last, next) = (own[at - 1], own[at]);
                var start = next.Source.Text.TrimStart().Split(' ')[0];
                if (start.Length > 3 && !start.Any(char.IsLetterOrDigit))
                {
                    return true; // dãy gạch, hoa văn ngăn cách
                }

                var word = start.Length + 1;
                var end = own.Count > 2 && Spread(own.Select(l => l.Source.X).Skip(1)) < 3 ? Math.Min(to, own.Max(l => l.End)) : to;
                var room = Spread([last.Source.X, next.Source.X]) > 8 && Math.Abs(last.Source.X + last.End - next.Source.X - next.End) < 6
                    ? to - from - last.Source.Width
                    : end - last.End;
                return next.Source.Width / Math.Max(1, next.Source.Text.Length) * word * 1.6 + 12 < room;
            }

            IReadOnlyList<PdfTextLine> group = HasLeader(line) ? [line.Source] : PdfParagraph.Of(sources, line.Source, from + to);
            var own = group.Select(g => lines.Find(l => l.Source == g)).Where(l => l is not null && !done.Contains(l) && !HasLeader(l)).Select(l => l!).ToList();
            if (own.Count == 0 || !own.Contains(line))
            {
                own = [line];
            }

            var cut = Enumerable.Range(1, own.Count - 1).FirstOrDefault(k => Fits(own, k));
            if (cut > 0)
            {
                own = own[..cut];
            }

            for (var at = ordered.IndexOf(own[^1]) + 1; cut == 0 && at < ordered.Count && Wraps(own, ordered[at]); at++)
            {
                if (!own.Contains(ordered[at]))
                {
                    own.Add(ordered[at]);
                }
            }

            done.UnionWith(own);
            blocks.Add(HasLeader(line) ? Leader(line) : Paragraph(own, from, to, inCell));
        }

        return [.. blocks.OrderBy(b => b is WordParagraph p ? p.Baseline - 0.75 * p.Style.Size : b.Bounds.Y)];

        // Từ đầu của dòng dưới không còn chỗ ở dòng trên nên mới phải xuống dòng: vẫn là một đoạn.
        bool Wraps(List<Line> own, Line next)
        {
            var last = own[^1];
            var size = last.Size;
            var step = next.Base - last.Base;
            if (HasLeader(last) || HasLeader(next) || next.Marker is not null || next.Body is not null || Math.Abs(next.Size - size) > 0.6
                || step < 0.8 * size || step > 1.12 * Math.Max(spacing, 1.15) * PdfParagraphFormat.Single * size
                || (own.Count > 1 && Math.Abs(step - (last.Base - own[^2].Base)) > 0.12 * size)
                || IsBold(last) != IsBold(next))
            {
                return false;
            }

            var word = next.Source.Text.TrimStart().Split(' ')[0].Length + 1;
            var room = to - (inCell ? 4 : 0) - last.End;
            var sameEdge = Math.Abs(next.Source.X - (own.Count > 1 ? own[^1].Source.X : last.Body ?? last.Source.X)) < 3;
            var sameMiddle = Math.Abs(next.Source.X + next.End - last.Source.X - last.End) < 6;
            return (sameEdge || (inCell && sameMiddle)) && next.Source.Width / Math.Max(1, next.Source.Text.Length) * word * 1.15 + 2 > room;
        }

        static bool IsBold(Line line) => line.Runs.All(r => r.Style.Bold || string.IsNullOrWhiteSpace(r.Text));
    }

    private static bool HasLeader(Line line) => LeaderLine().IsMatch(line.Source.Text.TrimEnd());

    /// <summary>Dòng mục lục: "Chương 1 ......... 3" thành chữ, tab có dãy chấm, số trang.</summary>
    private WordParagraph Leader(Line line)
    {
        var text = string.Concat(line.Runs.Select(r => r.Text)).TrimEnd();
        var match = LeaderLine().Match(text);
        var runs = new List<WordRun>();
        var at = 0;
        var (dotsFrom, dotsTo) = (match.Groups[2].Index, match.Groups[2].Index + match.Groups[2].Length);
        foreach (var run in line.Runs)
        {
            var (start, end) = (at, at + run.Text.Length);
            if (start < dotsFrom)
            {
                runs.Add(run with { Text = run.Text[..(Math.Min(end, dotsFrom) - start)] });
            }

            if (dotsFrom >= start && dotsFrom < end)
            {
                runs.Add(run with { Text = "\t" });
            }

            if (end > dotsTo)
            {
                runs.Add(run with { Text = run.Text[Math.Max(0, dotsTo - start)..].TrimEnd() });
            }

            at = end;
        }

        var number = new WordTab(Math.Max(line.End, right - 1), true, true);
        var edge = line.Marker?.Source.X ?? line.Source.X;
        if (line.Marker is { } label)
        {
            runs.InsertRange(0, [.. label.Runs, new WordRun("\t", label.Runs[^1].Style)]);
        }

        return new WordParagraph(line.Marker is { } m ? line.Box.Union(m.Box) : line.Box, [[.. runs.Where(r => r.Text.Length > 0)]])
        {
            Left = edge, First = edge, Spacing = spacing, Tabs = line.Marker is null ? [number] : [new WordTab(line.Source.X, false, false), number], Baseline = line.Base, LastBaseline = line.Base,
        };
    }

    private WordParagraph Paragraph(List<Line> lines, double from, double to, bool inCell)
    {
        var (first, size) = (lines[0], lines[0].Size);
        var bounds = lines.Select(l => l.Marker is { } m ? l.Box.Union(m.Box) : l.Box).Aggregate((a, b) => a.Union(b));
        var step = lines.Count > 1 ? (lines[^1].Base - first.Base) / (lines.Count - 1) / size / PdfParagraphFormat.Single : spacing;
        var runs = lines.Select(l => l.Runs).ToList();
        var marker = MarkerOf(first, ref runs);
        PdfAlign align;
        if (lines.Count > 1)
        {
            align = PdfParagraph.AlignOf([.. lines.Select(l => (l.Source.X, l.End))], marker is not null);
            if (align == PdfAlign.Left && !inCell && (justified || lines.Count == 2) && lines.SkipLast(1).All(l => Math.Abs(l.End - to) < 2.5))
            {
                align = PdfAlign.Justify;
            }
        }
        else if (inCell)
        {
            var (before, after) = (first.Source.X - from, to - first.End);
            align = marker is not null || before <= 7.5 || Math.Abs(before - after) > 6 && after > 8 ? PdfAlign.Left : Math.Abs(before - after) <= 6 ? PdfAlign.Center : PdfAlign.Right;
        }
        else
        {
            var start = first.Marker?.Source.X ?? first.Source.X;
            align = PdfParagraph.AlignOf((start, first.End), (from, to), size);
            align = marker is not null && (align != PdfAlign.Center || start < from + 40) ? PdfAlign.Left : align;
        }

        if (align == PdfAlign.Left && justified && !inCell)
        {
            align = PdfAlign.Justify;
        }

        var body = lines.Count > 1 ? lines.Skip(1).Min(l => l.Source.X) : first.Source.X;
        if (marker is not null && first.Marker is null && lines.Count == 1)
        {
            body = first.Body ?? first.Source.X;
        }

        if (lines.Count == 1 && marker is null && !inCell && first.Source.X - from > 60 && align is PdfAlign.Left or PdfAlign.Justify)
        {
            (from, align) = (first.Source.X, PdfAlign.Left); // dòng đẩy sang phải như ngày tháng, chữ ký: cả đoạn lùi vào chứ không phải thụt đầu dòng
        }

        var aside = align is PdfAlign.Center or PdfAlign.Right;
        return new WordParagraph(bounds, runs)
        {
            Align = align,
            Spacing = Math.Clamp(Math.Round(step * 20) / 20, 0.8, 3),
            Left = aside ? from : lines.Count == 1 && marker is null && !inCell ? from : body,
            First = aside ? from : marker?.X ?? first.Source.X,
            Marker = marker,
            Baseline = first.Base,
            LastBaseline = lines[^1].Base,
        };
    }

    /// <summary>Tách dấu đầu dòng ra khỏi chữ, để Word tự đánh số.</summary>
    private static WordMarker? MarkerOf(Line line, ref List<IReadOnlyList<WordRun>> runs)
    {
        string text;
        if (line.Marker is { } apart)
        {
            text = string.Concat(apart.Runs.Select(r => r.Text)).Trim();
        }
        else
        {
            var all = string.Concat(line.Runs.Select(r => r.Text));
            var length = PdfParagraph.MarkerLength(all);
            if (length == 0 || length >= all.TrimEnd().Length)
            {
                return null;
            }

            text = all[..length].Trim();
            var cut = new List<WordRun>();
            foreach (var run in line.Runs)
            {
                var drop = Math.Min(length, run.Text.Length);
                length -= drop;
                if (drop < run.Text.Length)
                {
                    cut.Add(run with { Text = run.Text[drop..] });
                }
            }

            runs = [cut, .. runs.Skip(1)];
        }

        var source = line.Marker ?? line;
        var match = Regex.Match(text, @"^(\(?)(\d{1,3}|[a-zA-ZđĐ])([.)])$");
        if (!match.Success)
        {
            return new WordMarker(text, "bullet", 0, source.Source.X, source.Source.Style);
        }

        var value = match.Groups[2].Value;
        var pattern = $"{match.Groups[1].Value}%1{match.Groups[3].Value}";
        if (value is "I" or "V" or "X")
        {
            return new WordMarker(text, "upperRoman", value == "I" ? 1 : value == "V" ? 5 : 10, source.Source.X, source.Runs[0].Style) { Pattern = pattern };
        }

        return int.TryParse(value, out var number)
            ? new WordMarker(text, "decimal", number, source.Source.X, source.Runs[0].Style) { Pattern = pattern }
            : value[0] is 'đ' or 'Đ'
                ? new WordMarker(text, "bullet", 0, source.Source.X, source.Runs[0].Style) // Word không đếm "đ" sau "d"
                : new WordMarker(text, char.IsLower(value[0]) ? "lowerLetter" : "upperLetter", char.ToLowerInvariant(value[0]) - 'a' + 1, source.Source.X, source.Runs[0].Style) { Pattern = pattern };
    }

    /// <summary>Tính khoảng trống phía trên mỗi khối.</summary>
    private static List<WordBlock> Space(List<WordBlock> blocks, bool inCell)
    {
        for (var i = 0; i < blocks.Count; i++)
        {
            var block = blocks[i];
            if (i == 0)
            {
                continue;
            }

            // Giãn dòng của Word thêm khoảng trống ở dưới chữ, không phải ở trên.
            const double rise = 0.91;
            var bottom = blocks[i - 1] is WordParagraph above ? above.LastBaseline + (above.Spacing * PdfParagraphFormat.Single - rise) * above.Style.Size : blocks[i - 1].Bounds.Bottom;
            var top = block is WordParagraph p ? p.Baseline - rise * p.Style.Size : block.Bounds.Y;
            blocks[i] = block with { Before = Math.Clamp(Math.Round((top - bottom) * 2) / 2, 0, inCell ? 60 : 300) };
        }

        return blocks;
    }

    [GeneratedRegex(@"^(.*?\S)?\s*?((?:[.…·_]\s?){5,}|…{2,})\s*(\d{1,4}|[ivxlc]{1,7})$", RegexOptions.IgnoreCase)]
    private static partial Regex LeaderLine();

    [GeneratedRegex(@"^([IVXLC]{1,6}|\d{1,2}(\.\d{1,2}){1,3})[.)]?$")]
    private static partial Regex RomanLabel();

    [GeneratedRegex(@"(?:[.…]\s?){5,}\s*$|…{2,}\s*$")]
    private static partial Regex EndsWithDots();

    [GeneratedRegex(@"^(\d{1,4}|[ivxlc]{1,7})$", RegexOptions.IgnoreCase)]
    private static partial Regex PageNumber();
}
