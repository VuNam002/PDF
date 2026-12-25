using System.Text;
using System.Text.RegularExpressions;
using PdfTricc.Application.Common.Models;
using static PdfTricc.Infrastructure.Pdf.PdfiumNative;

namespace PdfTricc.Infrastructure.Pdf;

/// <summary>Chỗ đang gõ, đã tìm ra trên trang: một dòng, cả đoạn, hoặc chỗ trống sẽ thêm chữ.</summary>
/// <param name="Rows">Mọi dòng của trang.</param>
/// <param name="Lines">Các dòng của đoạn, từ trên xuống; nếu thêm chữ mới thì là một dòng rỗng không có trên trang.</param>
/// <param name="Whole">Các dòng nối thành một.</param>
/// <param name="Fresh">Kiểu của chữ mới; null là sửa chữ có sẵn.</param>
internal sealed record TextBlock(List<TextRow> Rows, IReadOnlyList<TextRow> Lines, TextRow Whole, PdfTextStyle? Fresh, PdfRect? Cover);

/// <summary>Dồn chữ qua các dòng của đoạn, và định dạng riêng từng phần chữ.</summary>
internal sealed partial class PdfiumTextEditor
{
    private sealed record Part(int Run, TextRun Look, string Text, SystemFont? Font, double Scale, double Width);

    private sealed record Word(string Text, int Spaces, List<Part> Parts, bool Marked)
    {
        public double Width { get; } = Parts.Sum(p => p.Width);
    }

    /// <summary>Nối các dòng thành một, giữa hai dòng có dấu cách.</summary>
    public static TextRow Join(IReadOnlyList<TextRow> lines) => lines.Count == 1 ? lines[0] : new TextRow(
        [.. lines.SelectMany((l, i) => l.Runs.Select((r, k) => k == l.Runs.Count - 1 && i < lines.Count - 1 ? r with { Text = r.Text.TrimEnd() + ' ' } : r))]);

    /// <summary>Tìm đúng các dòng đó trên bản sao của trang; null nếu có dòng không thấy.</summary>
    public static TextRow? Twin(IntPtr copy, IReadOnlyList<TextRow> lines)
    {
        var rows = PdfiumPageText.Rows(copy);
        var found = lines.Select(line => rows.FirstOrDefault(r => r.Text == line.Text && r.Runs.Count == line.Runs.Count
            && Math.Abs(r.First.Start - line.First.Start) < 0.05 && Math.Abs(r.First.Across - line.First.Across) < 0.05)).ToList();
        return found.Contains(null) ? null : Join(found!);
    }

    public TextBlock Find(PdfTextPlace place)
    {
        var rows = PdfiumPageText.Rows(page);
        if (place.Lines.Count == 0)
        {
            var fresh = new TextRow([Origin(place.X, place.Baseline, place.Style)]);
            return new TextBlock(rows, [fresh], fresh, place.Style, place.Cover);
        }

        var lines = place.Lines.Select(l => l.Id >= 0 && l.Id < rows.Count && rows[l.Id].Text == l.Text
            ? rows[l.Id] : throw new InvalidOperationException("Dòng chữ đã thay đổi. Hãy chọn lại.")).ToList();
        return new TextBlock(rows, lines, Join(lines), null, null);
    }

    /// <summary>Ghi chữ vừa gõ vào <paramref name="place"/>, từng phần chữ có thể có kiểu riêng.</summary>
    public PdfTextResult Write(PdfTextPlace place, string text, IReadOnlyList<PdfTextSpan> spans, PdfTextFit fit, out PdfiumEdit? edit)
    {
        edit = null;
        var fresh = place.Lines.Count == 0;
        if (fresh && (spans.Count == 0 || string.IsNullOrWhiteSpace(text)))
        {
            return Add(place.X, place.Baseline, text, place.Style, fit, place.Cover, out edit);
        }

        var block = Find(place);
        if (IsWholeLine(block, text, spans, out var change))
        {
            return Edit(place.Lines[0], text, change, fit, out edit);
        }

        if (!fresh && block.Whole.Runs.Any(r => Regex.IsMatch(r.FontName, "^(\\.?Vn|VNI)", RegexOptions.IgnoreCase)))
        {
            return new PdfTextResult(PdfTextStatus.LegacyFont);
        }

        TextPlan? plan;
        try
        {
            plan = Flow(block, text, spans, fit);
        }
        catch (MissingGlyphException ex)
        {
            return new PdfTextResult(PdfTextStatus.MissingGlyph, ex.Message);
        }

        if (plan is { Removed.Count: 0, Added.Count: 0 })
        {
            return new PdfTextResult(PdfTextStatus.Unchanged);
        }

        var result = Finish(plan, fresh ? null : block.Lines, Normalize(text), out edit);
        if (result.Status == PdfTextStatus.Unsafe && !_distrustOriginal && text.Length > 0)
        {
            _distrustOriginal = true; // như ở Edit
            return Write(place, text, spans, fit, out edit);
        }

        return result;
    }

    /// <summary>Kế hoạch để xem trước lúc đang gõ: không hỏi gì, dài quá thì cứ đặt tiếp. Ném <see cref="MissingGlyphException"/> như khi ghi.</summary>
    public TextPlan? PlanFreely(TextBlock block, string text, IReadOnlyList<PdfTextSpan> spans)
    {
        _unlimited = true;
        try
        {
            if (!IsWholeLine(block, text, spans, out var change))
            {
                return Flow(block, text, spans, PdfTextFit.Wrap);
            }

            text = Normalize(text);
            return text == block.Whole.Text && change == PdfTextChange.None ? new TextPlan([], [], [], null) : Plan(block.Rows, block.Whole, text, change, PdfTextFit.Ask);
        }
        finally
        {
            _unlimited = false;
        }
    }

    /// <summary>Kiểu của từng ký tự, để khung phông chữ hiện đúng kiểu ở chỗ con trỏ.</summary>
    public static IReadOnlyList<PdfTextStyle> Styles(TextBlock block, string text, IReadOnlyList<PdfTextSpan> spans)
    {
        var shown = Normalize(text);
        var marks = Marks(text, shown, spans);
        var runs = block.Whole.Runs;
        var own = runs.Select(r => block.Fresh ?? r.Style).ToArray();
        var result = new List<PdfTextStyle>(shown.Length);
        foreach (var (now, run) in Align(runs, shown).Now.Select((t, i) => (t, i)))
        {
            foreach (var _ in now)
            {
                var style = own[run];
                result.Add(marks[result.Count] is { } m
                    ? new PdfTextStyle(m.Family ?? style.Family, m.Size ?? style.Size, m.Bold ?? style.Bold, m.Italic ?? style.Italic, m.Color ?? style.Color)
                    : style);
            }
        }

        return result;
    }

    /// <summary>Một dòng có sẵn, cả dòng cùng một thay đổi kiểu: <see cref="Edit"/> làm được, giữ nguyên chỗ mọi cụm không đổi.</summary>
    private static bool IsWholeLine(TextBlock block, string text, IReadOnlyList<PdfTextSpan> spans, out PdfTextChange change)
    {
        change = PdfTextChange.None;
        if (block.Fresh is not null || block.Lines.Count > 1 || spans.Count > 1 || (spans.Count == 1 && (spans[0].Start > 0 || spans[0].Length < text.TrimEnd().Length)))
        {
            return false;
        }

        change = spans.Count == 0 ? change : Needed(spans[0].Change, block.Whole.Runs);
        return true;
    }

    /// <summary>Bỏ những thay đổi mà chữ vốn đã vậy, để bật rồi tắt chữ đậm thì vẫn dùng font gốc.</summary>
    private static PdfTextChange Needed(PdfTextChange change, IEnumerable<TextRun> runs)
    {
        var styles = runs.Select(r => r.Style).ToList();
        return new PdfTextChange(
            styles.All(s => s.Family == change.Family) ? null : change.Family,
            styles.All(s => s.Size == change.Size) ? null : change.Size,
            styles.All(s => s.Bold == change.Bold) ? null : change.Bold,
            styles.All(s => s.Italic == change.Italic) ? null : change.Italic,
            styles.All(s => s.Color == change.Color) ? null : change.Color);
    }

    private static PdfTextChange?[] Marks(string typed, string shown, IReadOnlyList<PdfTextSpan> spans)
    {
        var marks = new PdfTextChange?[shown.Length];
        var composed = shown.Length == typed.TrimEnd().Length;
        foreach (var span in spans)
        {
            for (int i = At(span.Start), end = At(span.Start + span.Length); i < end; i++)
            {
                marks[i] = span.Change;
            }
        }

        return marks;

        // Gõ dấu rời thì chữ trên trang ngắn hơn chữ trong ô gõ.
        int At(int i) => Math.Min(shown.Length, composed ? i : typed[..Math.Min(i, typed.Length)].Normalize(NormalizationForm.FormC).Length);
    }

    private TextPlan? Flow(TextBlock block, string text, IReadOnlyList<PdfTextSpan> spans, PdfTextFit fit)
    {
        var typed = text;
        text = Normalize(text);
        var (lines, runs) = (block.Lines, block.Whole.Runs);
        var count = lines.Count;
        var bases = lines.Select(l => l.First.Across).ToArray();
        var cover = block.Cover is { } area ? CoverFor(area) : ((Matrix, (uint, uint, uint, uint))?)null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return new TextPlan(block.Fresh is null ? [.. Enumerable.Range(0, runs.Count)] : [], [], [], null) { Cover = cover, Baselines = [bases[0]] };
        }

        // Đưa mọi cụm về cùng đường chân của dòng đầu, để so kiểu và đặt lại ở dòng khác được.
        var owner = lines.SelectMany((l, i) => Enumerable.Repeat(i, l.Runs.Count)).ToArray();
        var level = runs.Select((r, i) => Raise(r, bases[0] - bases[owner[i]])).ToArray();
        string? substitute = null;
        var words = Split(block, level, text, Marks(typed, text, spans), ref substitute);
        var sized = words.Any(w => w.Parts.Any(p => Math.Abs(p.Scale - 1) > 0.001));

        var old = lines.Select(l => Regex.Matches(l.Text, "[^ ]+").Select(m => (m.Value, Spaces: SpacesBefore(l.Text, m.Index))).ToArray()).ToArray();
        double Left(int line) => lines[Math.Min(line, Math.Min(1, count - 1))].First.Start;
        var height = lines[0].Runs.Max(r => r.Height);
        var leading = count > 1 ? (bases[0] - bases[^1]) / (count - 1) : height * LineSpacing;
        var (right, justified) = RightEdge(block);

        // Những dòng đầu không đổi thì để yên.
        var (start, at) = (0, 0);
        var keep = block.Fresh is null && !sized;
        if (keep)
        {
            while (start < count && Same(start, at, onlyThis: true))
            {
                at += old[start++].Length;
            }

            if (start == count && at == words.Count)
            {
                return new TextPlan([], [], [], null) { Baselines = bases };
            }

            if (start > 0 && (start == count || at == words.Count || (words[at].Text != old[start][0].Value
                && lines[start - 1].End + SpaceWidth(level[^1], null) + words[at].Width <= right + 0.5)))
            {
                at -= old[--start].Length;
            }
        }

        var (rows, kept) = Break(start, at, 1, keep);
        var shrink = 1.0;
        if (fit != PdfTextFit.Wrap && !Holds())
        {
            if (fit == PdfTextFit.Ask)
            {
                return null;
            }

            (start, keep) = (0, false);
            do
            {
                shrink -= 0.02;
                (rows, kept) = Break(0, 0, shrink, false);
            }
            while (shrink > 0.3 && !Holds());
        }

        var levels = Levels();
        var added = new List<NewText>();
        for (var i = 0; i < rows.Count; i++)
        {
            Set(rows[i], start + i, spread: justified && (kept >= 0 || i < rows.Count - 1));
        }

        return new TextPlan([.. Enumerable.Range(0, runs.Count).Where(i => block.Fresh is null && owner[i] >= start && (kept < 0 || owner[i] < kept))], added, [], substitute)
        {
            Cover = cover,
            Baselines = levels,
        };

        bool Same(int line, int word, bool onlyThis)
        {
            var from = word;
            for (var k = line; k < (onlyThis ? line + 1 : count); k++)
            {
                for (var w = 0; w < old[k].Length; w++, from++)
                {
                    if (from >= words.Count || words[from].Marked || words[from].Text != old[k][w].Value || (w > 0 && words[from].Spaces != old[k][w].Spaces))
                    {
                        return false;
                    }
                }
            }

            return onlyThis || from == words.Count;
        }

        double Gap(int word) => words[word].Spaces * SpaceWidth(words[word - 1].Parts[^1].Look, words[word - 1].Parts[^1].Font) * words[word - 1].Parts[^1].Scale;

        // Chia các từ vào từng dòng. Kept là dòng cũ đầu tiên mà từ đó trở đi không phải đụng tới, -1 nếu không có.
        (List<(int From, int To)> Rows, int Kept) Break(int line, int word, double scale, bool canKeep)
        {
            var result = new List<(int, int)>();
            for (var first = line; word < words.Count; line++)
            {
                if (canKeep && line > first && line < count && Same(line, word, onlyThis: false))
                {
                    return (result, line);
                }

                var (from, x) = (word, Left(line));
                do
                {
                    x += ((word > from ? Gap(word) : 0) + words[word].Width) * scale;
                    word++;
                }
                while (word < words.Count && x + (Gap(word) + words[word].Width) * scale <= right + 0.5);

                result.Add((from, word));
            }

            return (result, -1);
        }

        double[] Levels()
        {
            var total = kept >= 0 ? count : start + rows.Count;
            var result = new double[total];
            for (var i = 0; i < total; i++)
            {
                var tallest = sized ? words[rows[i].From..rows[i].To].Max(w => w.Parts.Max(p => p.Look.Height * p.Scale)) / height : 1;
                result[i] = i == 0 ? bases[0] : sized ? result[i - 1] - leading * tallest : i < count ? bases[i] : bases[^1] - leading * (i - count + 1);
            }

            return result;
        }

        bool Holds() => count == 1 ? rows.Count == 1 : HasRoom(block, Levels()[^1], right);

        void Set((int From, int To) row, int line, bool spread)
        {
            var natural = Enumerable.Range(row.From, row.To - row.From).Sum(w => ((w > row.From ? Gap(w) : 0) + words[w].Width) * shrink);
            var extra = spread && row.To - row.From > 1 ? (right - Left(line) - natural) / (row.To - row.From - 1) : 0;
            var (x, chunkX) = (Left(line), 0.0);
            Part? open = null;
            var chunk = new StringBuilder();
            for (var w = row.From; w < row.To; w++)
            {
                if (w > row.From)
                {
                    x += Gap(w) * shrink + extra;
                    chunk.Append(' ', words[w].Spaces); // giữ dấu cách trong file để chép ra không dính chữ
                    if (extra != 0)
                    {
                        Flush();
                    }
                }

                foreach (var part in words[w].Parts)
                {
                    if (open is null || open.Font != part.Font || Math.Abs(open.Scale - part.Scale) > 0.001 || !SameLook(open.Look, part.Look))
                    {
                        Flush();
                        (open, chunkX) = (part, x);
                    }

                    chunk.Append(part.Text);
                    x += part.Width * shrink;
                }
            }

            Flush();

            void Flush()
            {
                if (open is not null && chunk.Length > 0)
                {
                    var index = block.Fresh is null ? open.Run : -1;
                    added.AddRange(Place(open.Look, index, chunk.ToString(), open.Font, open.Scale * shrink, chunkX, bases[0] - levels[line]));
                }

                chunk.Clear();
                open = null;
            }
        }
    }

    private static int SpacesBefore(string text, int at)
    {
        var from = at;
        while (from > 0 && text[from - 1] == ' ')
        {
            from--;
        }

        return at - from;
    }

    private static TextRun Raise(TextRun run, double by) => by == 0 ? run : run with
    {
        Matrix = run.Matrix with { E = (float)(run.Matrix.E - by * run.Direction.Y), F = (float)(run.Matrix.F + by * run.Direction.X) },
    };

    /// <summary>Tách chữ mới thành từng từ; mỗi từ gồm các phần cùng kiểu.</summary>
    private List<Word> Split(TextBlock block, TextRun[] level, string text, PdfTextChange?[] marks, ref string? substitute)
    {
        var owner = Align(block.Whole.Runs, text).Now.SelectMany((t, i) => Enumerable.Repeat(i, t.Length)).ToArray();
        var words = new List<Word>();
        foreach (Match match in Regex.Matches(text, "[^ ]+"))
        {
            var parts = new List<Part>();
            var marked = false;
            for (var i = match.Index; i < match.Index + match.Length;)
            {
                var (run, mark, from) = (owner[i], marks[i], i);
                while (i < match.Index + match.Length && marks[i] == mark && (owner[i] == run || SameLook(level[owner[i]], level[run])))
                {
                    i++;
                }

                var change = mark is null ? PdfTextChange.None : block.Fresh is null ? Needed(mark, [level[run]]) : mark;
                marked |= change != PdfTextChange.None;
                if (block.Fresh is { } style)
                {
                    change = change with { Family = change.Family ?? style.Family, Bold = change.Bold ?? style.Bold, Italic = change.Italic ?? style.Italic };
                }

                var piece = text[from..i];
                var look = level[run];
                var font = Resolve(look, piece, change);
                if (font is not null && (change is { Family: null, Bold: null, Italic: null } || font.Family != (change.Family ?? SystemFont.FamilyFor(look.FontName) ?? font.Family)))
                {
                    substitute = font.Family;
                }

                if (change.Color is { } c)
                {
                    look = look with { Color = ((uint)c >> 16 & 255, (uint)c >> 8 & 255, (uint)c & 255, look.Color.A) };
                }

                var scale = change.Size is { } wanted ? wanted / look.Height : 1;
                parts.Add(new Part(run, look, piece, font, scale, Measure(look, piece, font) * scale));
            }

            words.Add(new Word(match.Value, SpacesBefore(text, match.Index), parts, marked));
        }

        return words;
    }

    /// <summary>Lề phải của đoạn, và đoạn có căn đều hai bên không.</summary>
    private (double Right, bool Justified) RightEdge(TextBlock block)
    {
        var lines = block.Lines;
        if (lines.Count == 1)
        {
            return block.Fresh is not null
                ? (Limit(block.Cover is null ? block.Rows : [], null, lines[0].First), false)
                : (Math.Max(Limit(block.Rows, lines[0], lines[0].First), lines[0].End), false);
        }

        var right = lines.Max(l => l.End);
        var same = block.Rows.Where(r => Math.Abs(r.First.Direction.X - lines[0].First.Direction.X) < 0.01 && Math.Abs(r.First.Direction.Y - lines[0].First.Direction.Y) < 0.01).ToList();
        var full = lines.SkipLast(1).All(l => right - l.End < 1);
        if (full && (lines.Count > 2 || same.Count(r => Math.Abs(r.End - right) < 1) > 2))
        {
            return (right, true);
        }

        // Dòng so le: dòng dài nhất cùng lề trái cho biết lề phải thật.
        return (Math.Max(right, same.Where(r => Math.Abs(r.First.Start - lines[1].First.Start) < 1.5).Max(r => r.End)), false);
    }

    /// <summary>Dưới đoạn còn trống tới đường chân chữ <paramref name="lowest"/> không: không đè chữ, hình, hay ra khỏi khung đang chứa đoạn.</summary>
    private bool HasRoom(TextBlock block, double lowest, double right)
    {
        var (first, last) = (block.Lines[0].First, block.Lines[^1].First);
        if (lowest >= last.Across - 0.5)
        {
            return true;
        }

        var (dx, dy) = first.Direction;
        double Across(double x, double y) => -x * dy + y * dx;
        var (top, bottom) = (last.Across - 0.3 * last.Height, lowest - 0.25 * last.Height);
        (double, double)[] corners = [(0, 0), (size.Width, 0), (0, size.Height), (size.Width, size.Height)];
        if (bottom < corners.Select(c => PdfiumPageText.FromDisplay(page, size, c.Item1, c.Item2)).Min(c => Across(c.X, c.Y)) + 20)
        {
            return false;
        }

        var left = block.Lines.Min(l => l.First.Start);
        var own = block.Whole.Runs.Select(r => r.Object).ToHashSet();
        var texts = block.Rows.SelectMany(r => r.Runs).Where(r => !string.IsNullOrWhiteSpace(r.Text)).Select(r => r.Object).ToHashSet();
        for (var i = 0; i < FPDFPage_CountObjects(page); i++)
        {
            var obj = FPDFPage_GetObject(page, i);
            var isText = FPDFPageObj_GetType(obj) == ObjectText;
            if (own.Contains(obj) || (isText && !texts.Contains(obj)) || FPDFPageObj_GetBounds(obj, out var x1, out var y1, out var x2, out var y2) == 0)
            {
                continue;
            }

            (double X, double Y)[] box = [(x1, y1), (x2, y1), (x1, y2), (x2, y2)];
            var (from, to) = (box.Min(c => first.Along(c.X, c.Y)), box.Max(c => first.Along(c.X, c.Y)));
            var (low, high) = (box.Min(c => Across(c.X, c.Y)), box.Max(c => Across(c.X, c.Y)));
            if (to < left + 1 || from > right - 1)
            {
                continue;
            }

            var around = !isText && from <= left + 1 && to >= right - 1 && high >= first.Across + 0.5 * first.Height && low <= last.Across;
            if (around ? low > bottom : high > bottom && low < top)
            {
                return false;
            }
        }

        return true;
    }
}
