using PdfTricc.Application.Common.Models;

namespace PdfTricc.Application.Common.Word;

/// <summary>Lưới của một bảng: các đường chia, các ô sau khi gộp và chỗ nào có nét.</summary>
internal sealed record FoundTable(PdfRect Bounds, IReadOnlyList<double> X, IReadOnlyList<double> Y, IReadOnlyList<WordCell> Cells, bool HasLines, IReadOnlySet<int> Shapes)
{
    public bool IsSingle => Cells.Count == 1;
}

/// <summary>
/// PDF không ghi bảng, chỉ có từng nét kẻ rời. Bảng là các nét ngang dọc chạm nhau thành lưới; chỗ không có nét ngăn là ô gộp.
/// </summary>
internal static class TableFinder
{
    private const double Touch = 2.6; // hai nét cách nhau chừng này vẫn coi là chạm
    private const double Thin = 3.2;
    private const double Pad = 8; // Word tô nền một ô thành vài mảnh, lệch nhau đúng khoảng lề trong của ô
    private const int MaxEdges = 6000;

    private sealed class Edge
    {
        public bool Vertical;
        public double At;
        public double From;
        public double To;
        public double Width;
        public int Color;
        public bool Visible;
        public HashSet<int> Shapes = [];
    }

    public static bool IsThin(PdfLayoutShape shape) => shape.Kind != PdfLayoutShapeKind.Other && Math.Min(shape.Bounds.Width, shape.Bounds.Height) <= Thin;

    /// <param name="skip">Các hình đã biết là việc khác: gạch chân, tô sáng.</param>
    /// <param name="texts">Chỗ của các dòng chữ, để phân biệt bảng với lưới của biểu đồ.</param>
    public static List<FoundTable> Find(IReadOnlyList<PdfLayoutShape> shapes, IReadOnlySet<int> skip, IReadOnlyList<PdfRect> texts)
    {
        var edges = new List<Edge>();
        for (var i = 0; i < shapes.Count && edges.Count < MaxEdges; i++)
        {
            if (!skip.Contains(i) && shapes[i].Kind != PdfLayoutShapeKind.Other)
            {
                Add(shapes[i], i);
            }
        }

        if (edges.Count >= MaxEdges)
        {
            return [];
        }

        var across = Merge(edges.Where(e => !e.Vertical));
        var down = Merge(edges.Where(e => e.Vertical));
        var tables = new List<FoundTable>();
        foreach (var (rows, columns) in Groups(across, down))
        {
            if (Build(rows, columns, shapes, texts) is { } table)
            {
                tables.Add(table);
            }
        }

        return tables;

        void Add(PdfLayoutShape shape, int index)
        {
            var b = shape.Bounds;
            var color = shape.Stroke ?? shape.Fill ?? 0;
            if (IsThin(shape))
            {
                var vertical = b.Height > b.Width;
                if (Math.Max(b.Width, b.Height) > 3)
                {
                    var width = Math.Max(shape.StrokeWidth, Math.Min(b.Width, b.Height));
                    edges.Add(vertical
                        ? new Edge { Vertical = true, At = b.X + b.Width / 2, From = b.Y, To = b.Bottom, Width = width, Color = color, Visible = true, Shapes = [index] }
                        : new Edge { At = b.Y + b.Height / 2, From = b.X, To = b.Right, Width = width, Color = color, Visible = true, Shapes = [index] });
                }

                return;
            }

            // Ô được tô nền hoặc đóng khung: bốn cạnh của nó cũng là đường chia.
            var visible = shape.Stroke is not null;
            edges.Add(new Edge { At = b.Y, From = b.X, To = b.Right, Width = shape.StrokeWidth, Color = color, Visible = visible, Shapes = [index] });
            edges.Add(new Edge { At = b.Bottom, From = b.X, To = b.Right, Width = shape.StrokeWidth, Color = color, Visible = visible, Shapes = [index] });
            edges.Add(new Edge { Vertical = true, At = b.X, From = b.Y, To = b.Bottom, Width = shape.StrokeWidth, Color = color, Visible = visible, Shapes = [index] });
            edges.Add(new Edge { Vertical = true, At = b.Right, From = b.Y, To = b.Bottom, Width = shape.StrokeWidth, Color = color, Visible = visible, Shapes = [index] });
        }
    }

    /// <summary>Word vẽ viền từng ô một, nên nối các nét thẳng hàng chạm nhau thành một.</summary>
    private static List<Edge> Merge(IEnumerable<Edge> edges)
    {
        var result = new List<Edge>();
        foreach (var edge in edges.OrderByDescending(e => e.Visible).ThenBy(e => e.At).ThenBy(e => e.From))
        {
            var same = result.FirstOrDefault(r => r.Visible == edge.Visible && Math.Abs(r.At - edge.At) < 1.6 && edge.From <= r.To + Touch && edge.To >= r.From - Touch && (r.Color == edge.Color || !edge.Visible));
            if (same is null)
            {
                result.Add(edge);
                continue;
            }

            (same.From, same.To, same.Width) = (Math.Min(same.From, edge.From), Math.Max(same.To, edge.To), Math.Max(same.Width, edge.Width));
            same.Shapes.UnionWith(edge.Shapes);
        }

        return result;
    }

    private static IEnumerable<(List<Edge> Rows, List<Edge> Columns)> Groups(List<Edge> across, List<Edge> down)
    {
        var all = across.Concat(down).ToList();
        var group = Enumerable.Range(0, all.Count).ToArray();
        int Root(int i)
        {
            while (group[i] != i)
            {
                i = group[i] = group[group[i]];
            }

            return i;
        }

        for (var h = 0; h < across.Count; h++)
        {
            for (var v = 0; v < down.Count; v++)
            {
                var (a, d) = (across[h], down[v]);
                if (d.At >= a.From - Touch && d.At <= a.To + Touch && a.At >= d.From - Touch && a.At <= d.To + Touch)
                {
                    group[Root(h)] = Root(across.Count + v);
                }
            }
        }

        return Enumerable.Range(0, all.Count).GroupBy(Root)
            .Select(g => (g.Where(i => i < across.Count).Select(i => all[i]).ToList(), g.Where(i => i >= across.Count).Select(i => all[i]).ToList()))
            .Where(g => g.Item1.Count >= 2 && g.Item2.Count >= 1);
    }

    private static FoundTable? Build(List<Edge> rows, List<Edge> columns, IReadOnlyList<PdfLayoutShape> shapes, IReadOnlyList<PdfRect> texts)
    {
        var x = Lines(columns);
        var y = Lines(rows);

        // Bảng để hở hai bên: nét ngang chạy quá nét dọc ngoài cùng.
        var (left, right) = (rows.Min(e => e.From), rows.Max(e => e.To));
        if (left < x[0] - 10 && rows.Count(e => Math.Abs(e.From - left) < Touch) > 1)
        {
            x.Insert(0, left);
        }

        if (right > x[^1] + 10 && rows.Count(e => Math.Abs(e.To - right) < Touch) > 1)
        {
            x.Add(right);
        }

        if (x.Count < 2 || y.Count < 2 || x.Count > 64 || (x.Count - 1) * (y.Count - 1) > 6000)
        {
            return null;
        }

        var bounds = new PdfRect(x[0], y[0], x[^1] - x[0], y[^1] - y[0]);
        Edge? Down(int line, int row) => columns.Where(e => Math.Abs(e.At - x[line]) < (e.Visible ? Touch : Pad) && e.From <= (y[row] + y[row + 1]) / 2 && e.To >= (y[row] + y[row + 1]) / 2).MaxBy(e => e.Visible);
        Edge? Across(int line, int column) => rows.Where(e => Math.Abs(e.At - y[line]) < (e.Visible ? Touch : Pad) && e.From <= (x[column] + x[column + 1]) / 2 && e.To >= (x[column] + x[column + 1]) / 2).MaxBy(e => e.Visible);

        var (rowCount, columnCount) = (y.Count - 1, x.Count - 1);
        var walls = new Edge?[rowCount, columnCount + 1];
        var floors = new Edge?[rowCount + 1, columnCount];
        for (var r = 0; r < rowCount; r++)
        {
            for (var c = 0; c <= columnCount; c++)
            {
                walls[r, c] = Down(c, r);
            }
        }

        for (var r = 0; r <= rowCount; r++)
        {
            for (var c = 0; c < columnCount; c++)
            {
                floors[r, c] = Across(r, c);
            }
        }

        var used = new bool[rowCount, columnCount];
        var cells = new List<WordCell>();
        for (var r = 0; r < rowCount; r++)
        {
            for (var c = 0; c < columnCount; c++)
            {
                if (used[r, c])
                {
                    continue;
                }

                var (toRow, toColumn) = (r, c);
                while (toColumn + 1 < columnCount && !used[r, toColumn + 1] && walls[r, toColumn + 1] is null)
                {
                    toColumn++;
                }

                while (toRow + 1 < rowCount && Enumerable.Range(c, toColumn - c + 1).All(k => floors[toRow + 1, k] is null && !used[toRow + 1, k])
                    && Enumerable.Range(c + 1, toColumn - c).All(k => walls[toRow + 1, k] is null))
                {
                    toRow++;
                }

                for (var i = r; i <= toRow; i++)
                {
                    for (var k = c; k <= toColumn; k++)
                    {
                        used[i, k] = true;
                    }
                }

                var cell = new PdfRect(x[c], y[r], x[toColumn + 1] - x[c], y[toRow + 1] - y[r]);
                cells.Add(new WordCell(r, c, toRow - r + 1, toColumn - c + 1, cell, [])
                {
                    Left = Look(walls[r, c]),
                    Right = Look(walls[r, toColumn + 1]),
                    Top = Look(floors[r, c]),
                    Bottom = Look(floors[toRow + 1, c]),
                    Fill = FillOf(cell),
                });
            }
        }

        var full = cells.Count(c => texts.Any(t => IsIn(t, c.Bounds)));
        var fenced = cells.Average(c => (c.Left is null ? 0 : 1) + (c.Right is null ? 0 : 1) + (c.Top is null ? 0 : 1) + (c.Bottom is null ? 0 : 1));
        var ok = cells.Count == 1 ? full == 1 : full >= 2 && (full >= 0.3 * cells.Count || fenced > 3.8);
        return ok ? new FoundTable(bounds, x, y, cells, rows.Concat(columns).Any(e => e.Visible), Owned()) : null;

        static WordEdge? Look(Edge? edge) => edge is { Visible: true } ? new WordEdge(edge.Color, edge.Width) : null;

        int? FillOf(PdfRect cell) => shapes.LastOrDefault(s => s.Fill is not null && s.Kind == PdfLayoutShapeKind.Box && !IsThin(s) && cell.ShareInside(s.Bounds) > 0.8)?.Fill;

        HashSet<int> Owned()
        {
            var owned = rows.Concat(columns).SelectMany(e => e.Shapes).ToHashSet();
            for (var i = 0; i < shapes.Count; i++)
            {
                if (shapes[i] is { Kind: PdfLayoutShapeKind.Box, Fill: not null, Stroke: null } && !IsThin(shapes[i]) && cells.Exists(c => c.Fill == shapes[i].Fill && c.Bounds.ShareInside(shapes[i].Bounds) > 0.8))
                {
                    owned.Add(i);
                }
            }

            return owned;
        }
    }

    public static bool IsIn(PdfRect item, PdfRect area) => area.Contains(item.X + item.Width / 2, item.Y + item.Height / 2);

    /// <summary>Đã có nét kẻ thì mép của phần tô nền chỉ tính khi nằm ngoài các nét đó.</summary>
    private static List<double> Lines(List<Edge> edges)
    {
        var drawn = Stops([.. edges.Where(e => e.Visible).Select(e => e.At)]);
        var filled = new List<List<double>>();
        foreach (var at in edges.Where(e => !e.Visible).Select(e => e.At).Where(at => drawn.Count < 2 || at < drawn[0] || at > drawn[^1]).Where(at => !drawn.Exists(d => Math.Abs(d - at) < Pad)).Order())
        {
            if (filled.Count > 0 && at - filled[^1][^1] < Pad)
            {
                filled[^1].Add(at);
            }
            else
            {
                filled.Add([at]);
            }
        }

        return [.. drawn.Concat(filled.Select(g => (g[0] + g[^1]) / 2)).Order()];
    }

    // Các nét gần trùng nhau (viền đôi, nền lệch viền một chút) là một đường chia.
    private static List<double> Stops(List<double> values)
    {
        values.Sort();
        var result = new List<List<double>>();
        foreach (var value in values)
        {
            if (result.Count > 0 && value - result[^1][0] < 2 * Touch && value - result[^1][^1] < Touch)
            {
                result[^1].Add(value);
            }
            else
            {
                result.Add([value]);
            }
        }

        return [.. result.Select(g => g.Average())];
    }
}
