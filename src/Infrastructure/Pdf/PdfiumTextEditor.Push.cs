using System.Text.RegularExpressions;
using PdfTricc.Application.Common.Models;
using static PdfTricc.Infrastructure.Pdf.PdfiumNative;

namespace PdfTricc.Infrastructure.Pdf;

/// <summary>Đẩy nội dung bên dưới xuống khi chữ dài thêm dòng, như Word. Toạ độ tính theo hướng chữ: dọc theo dòng và cao thấp (lớn là cao).</summary>
internal sealed partial class PdfiumTextEditor
{
    private const double BottomMargin = 36; // điểm, chỗ trống ít nhất phải chừa ở cuối trang
    private const double Squeeze = 0.8; // được lấy bớt chừng này khoảng hở giữa các đoạn khi trang gần đầy

    private Surroundings? _around;

    /// <summary>Khi sửa nhiều đoạn từ dưới lên: mép dưới và chân trang lấy theo lần đầu, vì sau đó có thể đã có nội dung bị đẩy lấn xuống.</summary>
    public (double Limit, IReadOnlySet<IntPtr> Footer)? Ground { get; set; }

    /// <summary>Không ép khoảng hở giữa các đoạn khi trang gần đầy.</summary>
    public bool Loose { get; init; }

    /// <summary>Một đối tượng trên trang.</summary>
    /// <param name="Plain">Nét thẳng hoặc hình chữ nhật: kéo dài ra được mà không méo.</param>
    private sealed record Thing(IntPtr Object, double From, double To, double Low, double High, bool Text, bool Plain)
    {
        public bool Beside(double from, double to) => To <= from || From >= to;
    }

    /// <summary>Những gì nằm quanh chỗ đang gõ; chỉ dò một lần cho mỗi lần gõ.</summary>
    /// <param name="Inner">Nội dung cùng ô bảng, nằm dưới chỗ gõ.</param>
    /// <param name="Below">Các nhóm sẽ bị đẩy xuống, từ trên xuống; mỗi nhóm đi liền một khối.</param>
    /// <param name="Crossing">Viền, khung chạy qua chỗ đẩy: phải kéo dài theo.</param>
    /// <param name="Floor">Đáy ô bảng chứa chỗ gõ.</param>
    /// <param name="Limit">Nội dung không được xuống thấp hơn đây.</param>
    /// <param name="Blocked">Có hình chạy ngang qua chỗ đẩy nên không kéo nội dung lên được, sẽ đè vào hình.</param>
    private sealed record Surroundings(TextBlock Block, List<Thing> Inner, List<List<Thing>> Below, List<Thing> Crossing, double? Floor, double Limit, bool Blocked);

    /// <summary>Kết quả tính chỗ. <see cref="Fits"/> là false khi cuối trang không còn chỗ; khi đó nội dung bị đẩy quá <see cref="Limit"/>.</summary>
    private sealed record Room(bool Fits, double Limit, IReadOnlyList<(IntPtr Object, Matrix By)> Pushed);

    /// <param name="after">Phần giãn thêm sau dòng cuối.</param>
    /// <param name="pull">Đoạn ngắn lại thì kéo nội dung bên dưới lên.</param>
    private Room MakeRoom(TextBlock block, double lowest, double leading, double after, bool pull)
    {
        if (!ReferenceEquals(_around?.Block, block))
        {
            _around = Look(block);
        }

        var around = _around!;
        var last = block.Lines[^1].First;
        var bottom = lowest - 0.25 * last.Height;
        var shift = last.Across - lowest + after;
        var pushed = new List<(IntPtr, Matrix)>();
        if (shift < 0.01)
        {
            if (pull && shift < -0.01 && block.Fresh is null && !around.Blocked && (around.Floor is not null || around.Crossing.All(t => t.High - t.Low > 1 - shift)))
            {
                // Trong ô bảng thì hàng giữ nguyên chiều cao.
                pushed.AddRange((around.Floor is null ? around.Below.SelectMany(b => b) : around.Inner).Select(t => (t.Object, Down(last, shift))));
                pushed.AddRange(around.Floor is null ? around.Crossing.Select(t => (t.Object, Stretch(last, t, shift))) : []);
            }

            return new Room(true, around.Limit, pushed);
        }

        var below = around.Below;
        if (block.Fresh is not null)
        {
            // Chữ thêm vào chỗ trống: chỉ đẩy khi thật sự chạm.
            shift = below.Count == 0 ? 0 : Math.Max(0, below[0].Max(t => t.High) - bottom + 0.1 * last.Height);
        }
        else if (around.Floor is { } floor)
        {
            // Trong ô bảng: dùng hết chỗ trống của ô rồi mới nới hàng.
            pushed.AddRange(around.Inner.Select(t => (t.Object, Down(last, shift))));
            var before = around.Inner.Select(t => t.Low).Append(last.Across - 0.25 * last.Height).Min();
            var now = around.Inner.Select(t => t.Low - shift).Append(bottom).Min();
            shift = Math.Max(0, floor + Math.Clamp(before - floor, 0, 0.4 * last.Height) - now);
            bottom = now;
        }

        var end = below.Count > 0 ? below.SelectMany(b => b).Min(t => t.Low) - shift : bottom;
        end = Math.Min(end, bottom);
        var missing = around.Limit - end;
        var gaps = new double[below.Count];
        var normal = Math.Max(0, leading - 1.2 * last.Height);
        if (missing > 0)
        {
            for (var i = 0; i < below.Count; i++)
            {
                var above = i == 0 ? around.Floor ?? last.Across - 0.25 * last.Height : below[i - 1].Min(t => t.Low);
                gaps[i] = Math.Max(0, above - below[i].Max(t => t.High) - normal);
            }
        }

        var slack = Loose ? 0 : gaps.Sum() * Squeeze;
        var fits = missing <= 0.01 || (missing <= slack && bottom >= around.Limit);
        var take = fits && missing > 0.01 ? missing / gaps.Sum() : 0;
        if (shift > 0.01)
        {
            var by = shift;
            for (var i = 0; i < below.Count; i++)
            {
                by -= gaps[i] * take;
                var step = by;
                pushed.AddRange(below[i].Select(t => (t.Object, Down(last, step))));
            }

            var first = shift - (gaps.Length > 0 ? gaps[0] * take : 0);
            pushed.AddRange(around.Crossing.Select(t => (t.Object, Stretch(last, t, first))));
        }

        return new Room(fits, around.Limit, pushed);
    }

    /// <summary>
    /// Sau khi đã áp dụng <paramref name="edit"/>: đưa những khối nằm quá <see cref="Spill"/> sang đầu một trang mới, ngay sau trang này.
    /// null là không tách được, ví dụ khung kéo dài qua chỗ cắt.
    /// </summary>
    /// <param name="append">Tạo thao tác thêm trang, từ một trang của file phụ.</param>
    public List<PdfiumEdit>? MoveSpill(ChangeObjects edit, Func<IntPtr, AppendPages> append)
    {
        return Spill is { } limit ? MoveSpill(edit.Added, limit, append) : null;
    }

    /// <param name="own">Các cụm chữ của đoạn vừa sửa.</param>
    public List<PdfiumEdit>? MoveSpill(IReadOnlyList<IntPtr> own, double limit, Func<IntPtr, AppendPages> append)
    {
        if (_around is not { } around)
        {
            return null;
        }

        var at = around.Block.Lines[^1].First;
        var loose = around.Below.SelectMany(b => b).Concat(around.Inner).Select(t => t.Object).Concat(own)
            .Concat(around.Block.Whole.Runs.Select(r => r.Object)).ToHashSet();
        var index = Enumerable.Range(0, FPDFPage_CountObjects(page)).ToDictionary(i => FPDFPage_GetObject(page, i));
        var things = Things(at);
        var spilled = Bands([.. things.Where(t => loose.Contains(t.Object))]).Where(b => b.Min(t => t.Low) < limit - 0.05).SelectMany(b => b).ToList();
        if (spilled.Count == 0)
        {
            return [];
        }

        var (top, bottom) = (spilled.Max(t => t.High), spilled.Min(t => t.Low));
        var crossing = around.Crossing.Select(t => t.Object).ToHashSet();
        if (things.Any(t => crossing.Contains(t.Object) && t.Low < top - 1))
        {
            return null;
        }

        // Lề trên lấy như trang này, bỏ qua dòng đầu trang nằm sát mép.
        var edges = Edges(at);
        var margin = things.Where(t => t.Text).Select(t => edges.High - t.High).Where(m => m is > 45 and < 110).DefaultIfEmpty(72).Min();
        if (top - bottom > edges.High - margin - limit)
        {
            return null;
        }

        var extra = FPDF_CreateNewDocument();
        try
        {
            var objects = spilled.Select(t => t.Object).ToList();
            PdfiumItems.AddExtraPage(new PageContext(document, physicalPage, page, size, PageLoss.None), extra, objects, Down(at, top - (edges.High - margin)));
            var copy = FPDF_LoadPage(extra, 0);
            var same = PdfiumTrial.Letters(copy).OrderBy(p => p.Key).SequenceEqual(PdfiumTrial.Letters(page, objects.ToHashSet()).OrderBy(p => p.Key));
            FPDF_ClosePage(copy);
            if (!same)
            {
                return null;
            }

            var remove = new ChangeObjects(page, [.. objects.Select(o => (o, index[o])).OrderBy(o => o.Item2)], [], []);
            remove.Apply(document);
            var added = append(extra);
            added.Apply(document);
            return [remove, added];
        }
        catch (InvalidOperationException)
        {
            return null;
        }
        finally
        {
            FPDF_CloseDocument(extra);
        }
    }

    private static Matrix Down(TextRun at, double by) => new(1, 0, 0, 1, (float)(by * at.Direction.Y), (float)(-by * at.Direction.X));

    /// <summary>Kéo cạnh dưới xuống thêm <paramref name="by"/>, cạnh trên đứng yên.</summary>
    private static Matrix Stretch(TextRun at, Thing thing, double by)
    {
        var (vx, vy) = (-at.Direction.Y, at.Direction.X);
        var k = by / Math.Max(0.1, thing.High - thing.Low);
        return new Matrix((float)(1 + k * vx * vx), (float)(k * vx * vy), (float)(k * vy * vx), (float)(1 + k * vy * vy), (float)(-k * thing.High * vx), (float)(-k * thing.High * vy));
    }

    private (double Left, double Right, double Low, double High) Edges(TextRun at)
    {
        (double, double)[] corners = [(0, 0), (size.Width, 0), (0, size.Height), (size.Width, size.Height)];
        var points = corners.Select(c => PdfiumPageText.FromDisplay(page, size, c.Item1, c.Item2)).ToList();
        double Across((double X, double Y) p) => -p.X * at.Direction.Y + p.Y * at.Direction.X;
        return (points.Min(p => at.Along(p.X, p.Y)), points.Max(p => at.Along(p.X, p.Y)), points.Min(Across), points.Max(Across));
    }

    private List<Thing> Things(TextRun at)
    {
        var (dx, dy) = at.Direction;
        double Across(double x, double y) => -x * dy + y * dx;
        var result = new List<Thing>();
        for (var i = 0; i < FPDFPage_CountObjects(page); i++)
        {
            var obj = FPDFPage_GetObject(page, i);
            var type = FPDFPageObj_GetType(obj);
            if (FPDFPageObj_GetBounds(obj, out var x1, out var y1, out var x2, out var y2) == 0)
            {
                continue;
            }

            (double X, double Y)[] box = [(x1, y1), (x2, y1), (x1, y2), (x2, y2)];
            var (from, to) = (box.Min(c => at.Along(c.X, c.Y)), box.Max(c => at.Along(c.X, c.Y)));
            var (low, high) = (box.Min(c => Across(c.X, c.Y)), box.Max(c => Across(c.X, c.Y)));
            if (type == ObjectText)
            {
                // Khung của chữ trong PDFium ôm sát nét nên thay đổi theo từng chữ; lấy theo đường chân thì đều.
                FPDFPageObj_GetMatrix(obj, out var m);
                FPDFTextObj_GetFontSize(obj, out var fontSize);
                var (height, baseline) = (fontSize * Math.Sqrt(m.C * m.C + m.D * m.D), Across(m.E, m.F));
                (low, high) = (baseline - 0.25 * height, baseline + 0.95 * height);
            }

            result.Add(new Thing(obj, from, to, low, high, type == ObjectText, type == ObjectPath && IsPlain(obj)));
        }

        return result;
    }

    private static bool IsPlain(IntPtr path)
    {
        var count = FPDFPath_CountSegments(path);
        if (count is < 2 or > 6 || FPDFPath_GetDrawMode(path, out var fill, out var stroke) == 0 || (fill == 0 && stroke == 0))
        {
            return false;
        }

        var points = Enumerable.Range(0, count).Select(i =>
        {
            FPDFPathSegment_GetPoint(FPDFPath_GetPathSegment(path, i), out var x, out var y);
            return (X: x, Y: y);
        }).ToList();
        return points.Zip(points.Skip(1)).All(p => Math.Abs(p.First.X - p.Second.X) < 0.05 || Math.Abs(p.First.Y - p.Second.Y) < 0.05);
    }

    private Surroundings Look(TextBlock block)
    {
        var at = block.Lines[^1].First;
        var (last, height) = (at.Across, at.Height);
        var edges = Edges(at);
        var tall = edges.High - edges.Low;
        var own = block.Whole.Runs.Select(r => r.Object).ToHashSet();
        var things = Things(at).Where(t => !own.Contains(t.Object) && t.High - t.Low < 0.8 * tall).ToList(); // cao gần hết trang là nền, viền trang
        var (left, right) = (block.Lines.Min(l => l.First.Start), Math.Max(block.Lines.Max(l => l.End), RightEdge(block).Right));

        // Chân trang đứng yên.
        var grounded = Ground is not null;
        var limit = edges.Low + BottomMargin;
        if (Ground is { } ground)
        {
            limit = ground.Limit;
            things.RemoveAll(t => ground.Footer.Contains(t.Object));
        }
        else if (Footer(block, at, edges.Low, tall) is { } top)
        {
            limit = top + 0.4 * height;
            var footer = things.Where(t => (t.Low + t.High) / 2 < top + (t.Text ? 0 : height) && t.High - t.Low < 3 * height).ToList();
            things.RemoveAll(footer.Contains);
            Ground = (limit, footer.Select(t => t.Object).ToHashSet());
        }
        else
        {
            Ground = (limit, new HashSet<IntPtr>());
        }

        if (Cell(things, at, block.Lines[^1].End, edges.Low + 0.1 * tall) is var (cellLeft, cellRight, floor))
        {
            var inner = things.Where(t => t.From >= cellLeft - 1 && t.To <= cellRight + 1 && t.High <= last + 0.35 * height && t.Low > floor + 1 && !IsMark(t)).ToList();
            var under = things.Where(t => t.High <= floor + 2).ToList();
            return new Surroundings(block, inner, Bands(under), [.. things.Where(t => t.Plain && t.Low < floor + 2 && t.High > floor + 2)], floor, Within(under), false);
        }

        var cut = last - 0.3 * height;
        var below = things.Where(t => t.Text ? (t.Low + t.High) / 2 < last - 0.15 * height : t.High <= cut + 0.35 * height && !IsMark(t)).ToList();
        if (Gutters(block.Rows, block.Lines[^1]) is var (columnLeft, columnRight))
        {
            // Nhiều cột: cột bên cạnh đứng yên, cho tới chỗ có nội dung chạy ngang qua các cột.
            var across = below.Where(t => !t.Beside(left, right) && (t.From < columnLeft || t.To > columnRight)).Select(t => t.High).DefaultIfEmpty(double.MinValue).Max();
            below.RemoveAll(t => t.High > across && t.Beside(left, right));
        }

        return new Surroundings(block, [], Bands(below), [.. things.Where(t => t.Plain && t.High > cut + 0.35 * height && t.Low < cut && !t.Beside(left - height, right + height))], null, Within(below),
            things.Any(t => !t.Plain && !t.Text && t.High > cut + 0.35 * height && t.Low < cut));

        // Gạch chân của chính dòng đang sửa.
        bool IsMark(Thing t) => !t.Text && t.High - t.Low < 0.2 * height && t.Low > last - 0.3 * height && !t.Beside(left, right);

        // Trang vốn đã có nội dung sát mép thì lấy theo nội dung đó.
        double Within(List<Thing> list)
        {
            var (_, fixedAt) = Ground!.Value;
            var lowest = grounded ? limit : Math.Min(limit, list.Select(t => t.Low).DefaultIfEmpty(limit).Min());
            Ground = (lowest, fixedAt);
            return lowest;
        }
    }

    /// <summary>Gom các thứ nằm ngang hàng hoặc chồng nhau thành từng khối, để bảng không bị kéo rời.</summary>
    private static List<List<Thing>> Bands(List<Thing> things)
    {
        var bands = new List<List<Thing>>();
        var low = double.MaxValue;
        double Top(Thing t) => t.High - (t.Text ? 0.2 * (t.High - t.Low) : 0); // các dòng đặt sát nhau vẫn là các khối riêng
        foreach (var thing in things.OrderByDescending(Top))
        {
            if (bands.Count == 0 || Top(thing) < low)
            {
                bands.Add([]);
                low = thing.Low;
            }

            bands[^1].Add(thing);
            low = Math.Min(low, thing.Low);
        }

        return bands;
    }

    /// <summary>Ô bảng chứa dòng này: có vạch hai bên và vạch đáy. null là không nằm trong bảng.</summary>
    private static (double Left, double Right, double Floor)? Cell(List<Thing> things, TextRun at, double end, double lowest)
    {
        var middle = at.Across + 0.3 * at.Height;
        var shapes = things.Where(t => t.Plain && t.Low < middle && t.High > middle).ToList();
        var thin = shapes.Where(t => t.To - t.From < 3).ToList();
        var boxes = shapes.Where(t => t.To - t.From > at.Height && t.From <= at.Start + 1 && t.To >= end - 1).ToList();
        var left = thin.Where(t => t.To <= at.Start + 1).Select(t => t.To).Concat(boxes.Select(b => b.From)).DefaultIfEmpty(double.NaN).Max();
        var right = thin.Where(t => t.From >= Math.Min(end, at.Start + at.Height) - 1).Select(t => t.From).Concat(boxes.Select(b => b.To)).DefaultIfEmpty(double.NaN).Min();
        if (double.IsNaN(left) || double.IsNaN(right))
        {
            return null;
        }

        var floors = things.Where(t => t.Plain && t.High - t.Low < 3 && t.High < at.Across && Math.Min(t.To, right) - Math.Max(t.From, left) > 0.5 * (right - left)).Select(t => t.Low)
            .Concat(boxes.Select(b => b.Low)).ToList();
        return floors.Count > 0 && floors.Max() > lowest ? (left, right, floors.Max()) : null;
    }

    /// <summary>Mép trên của chân trang (số trang, dòng lặp lại ở trang bên cạnh); null nếu không có.</summary>
    private double? Footer(TextBlock block, TextRun at, double bottom, double tall)
    {
        bool Same(TextRun run) => Math.Abs(run.Direction.X - at.Direction.X) < 0.01 && Math.Abs(run.Direction.Y - at.Direction.Y) < 0.01;
        static string Bare(string text) => Regex.Replace(text, @"\d+", "#").Trim();
        var rows = block.Rows.Where(r => Same(r.First) && !block.Lines.Contains(r) && r.First.Across < Math.Min(bottom + 0.12 * tall, at.Across - 0.5 * at.Height)).OrderBy(r => r.First.Across).ToList();
        if (rows.Count == 0)
        {
            return null;
        }

        var others = nearbyPages().Take(2).SelectMany(PdfiumPageText.Rows).Where(r => Same(r.First)).Select(r => (r.First.Across, Text: Bare(r.Text))).ToList();
        double? top = null;
        foreach (var row in rows)
        {
            var next = block.Rows.Where(r => Same(r.First) && r.First.Across > row.First.Across + 0.5 * row.First.Height).Select(r => r.First.Across).DefaultIfEmpty(double.MaxValue).Min();
            if (!Regex.IsMatch(row.Text, @"^\W*((trang|page)\s*)?\d{1,4}(\s*[/|\-]\s*\d{1,4})?\W*$", RegexOptions.IgnoreCase)
                && !others.Any(o => Math.Abs(o.Across - row.First.Across) < 1.5 && o.Text == Bare(row.Text))
                && next - row.First.Across < 2.6 * row.First.Height)
            {
                break;
            }

            top = Math.Max(top ?? double.MinValue, row.First.Across + 0.95 * row.First.Height);
        }

        return top;
    }

    /// <summary>Hai mép của cột chữ chứa dòng này khi trang chia nhiều cột; mép nào không có cột bên cạnh thì ở vô cực.</summary>
    private static (double Left, double Right)? Gutters(List<TextRow> rows, TextRow line)
    {
        const int least = 4;
        var at = line.First;
        var same = rows.Where(r => r != line && Math.Abs(r.First.Direction.X - at.Direction.X) < 0.01 && Math.Abs(r.First.Direction.Y - at.Direction.Y) < 0.01).ToList();
        var widest = same.Select(r => r.End - r.First.Start).DefaultIfEmpty(0).Max();
        bool Wide(TextRow r) => r.End - r.First.Start > 14 * r.First.Height; // hẹp hơn thì giống ô bảng hơn là cột chữ
        var right = same.Where(r => r.First.Start > at.Start + 14 * at.Height && Wide(r)).GroupBy(r => Math.Round(r.First.Start / 3)).Where(g => g.Count() >= least).Select(g => g.Min(r => r.First.Start)).DefaultIfEmpty(double.MaxValue).Min();
        var left = same.Where(r => r.End < at.Start && Wide(r)).GroupBy(r => Math.Round(r.First.Start / 3)).Where(g => g.Count() >= least).SelectMany(g => g).Select(r => r.End).DefaultIfEmpty(double.MinValue).Max();
        if (right < double.MaxValue && same.Count(r => r.First.Start < right - at.Height && r.End > right) > same.Count(r => r.First.Start >= right - 1) / 2)
        {
            right = double.MaxValue; // nhiều dòng chạy ngang qua: không phải cột
        }

        return widest > 0 && (right < double.MaxValue || left > double.MinValue) ? (left, right) : null;
    }

    /// <summary>Khoảng cách dòng quanh một dòng đứng lẻ, để dòng mới giãn đều với các đoạn khác.</summary>
    private static double LeadingNear(List<TextRow> rows, TextRow line)
    {
        var at = line.First;
        var bases = rows.Where(r => Math.Abs(r.First.Direction.X - at.Direction.X) < 0.01 && Math.Abs(r.First.Direction.Y - at.Direction.Y) < 0.01 && Math.Abs(r.First.Height - at.Height) < 0.5)
            .OrderByDescending(r => r.First.Across).ToList();
        var gaps = bases.Zip(bases.Skip(1)).Where(p => !(p.Second.First.Start > p.First.End || p.Second.End < p.First.First.Start))
            .Select(p => p.First.First.Across - p.Second.First.Across).Where(g => g > 1.0 * at.Height && g < 2.4 * at.Height).ToList();
        return gaps.Count == 0 ? at.Height * LineSpacing : gaps.GroupBy(g => Math.Round(g * 2)).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).First().Average();
    }

    /// <summary>Lề trái của dòng thứ hai trở đi: dòng thụt đầu đoạn thì về lề chung của trang.</summary>
    private double BodyStart(List<TextRow> rows, TextRow line)
    {
        var at = line.First;
        if (Cell(Things(at), at, line.End, Edges(at).Low) is not null)
        {
            return at.Start;
        }

        var common = rows.Where(r => Math.Abs(r.First.Direction.X - at.Direction.X) < 0.01 && Math.Abs(r.First.Direction.Y - at.Direction.Y) < 0.01 && Math.Abs(r.First.Height - at.Height) < 0.5)
            .GroupBy(r => Math.Round(r.First.Start)).Where(g => g.Count() >= 3).OrderByDescending(g => g.Count()).Select(g => g.Average(r => r.First.Start)).Cast<double?>().FirstOrDefault();
        return common is { } start && at.Start - start is > 1.5 and var indent && indent <= 5 * at.Height ? start : at.Start;
    }
}
