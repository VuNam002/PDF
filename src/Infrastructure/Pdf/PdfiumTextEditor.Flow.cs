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
internal sealed record TextBlock(List<TextRow> Rows, IReadOnlyList<TextRow> Lines, TextRow Whole, PdfTextStyle? Fresh, PdfRect? Cover)
{
    /// <summary>Khuôn của chữ gõ đè (<see cref="PdfTextFrame"/>), đã đổi ra toạ độ dọc theo dòng.</summary>
    public (double Left, double Right, double Leading, int Rows, double Tall)? Frame { get; init; }
}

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
        var found = lines.Select(line => line.Joined is var (marker, text)
            ? Same(marker) is { } first && Same(text) is { } rest ? TextRow.Join(first, rest) : null
            : Same(line)).ToList();
        return found.Contains(null) ? null : Join(found!);

        TextRow? Same(TextRow line) => rows.FirstOrDefault(r => r.Text == line.Text && r.Runs.Count == line.Runs.Count
            && Math.Abs(r.First.Start - line.First.Start) < 0.05 && Math.Abs(r.First.Across - line.First.Across) < 0.05);
    }

    public TextBlock Find(PdfTextPlace place)
    {
        var rows = PdfiumPageText.Rows(page);
        if (place.Lines.Count == 0)
        {
            var fresh = new TextRow([Origin(place.X, place.Baseline, place.Style)]);
            double Along(double x)
            {
                var (left, bottom) = PdfiumPageText.FromDisplay(page, size, x, place.Baseline);
                return fresh.First.Along(left, bottom);
            }

            return new TextBlock(rows, [fresh], fresh, place.Style, place.Cover)
            {
                Frame = place.Frame is { } f ? (Along(f.Left), Along(f.Right), f.Leading * Math.Max(1, place.Style.Size / f.Size), f.Rows, (f.Rows - 1) * f.Leading) : null,
            };
        }

        TextRow Row(PdfTextLine l) => l.Id >= 0 && l.Id < rows.Count && rows[l.Id].Text == l.Text
            ? rows[l.Id] : throw new InvalidOperationException("Dòng chữ đã thay đổi. Hãy chọn lại.");
        var lines = place.Lines.Select(Row).ToList();
        if (place.Marker is not null)
        {
            var joined = TextRow.Join(Row(place.Marker), lines[0]);
            rows = [.. rows.Where(r => r != joined.Joined!.Value.Marker).Select(r => r == lines[0] ? joined : r)];
            lines[0] = joined;
        }

        return new TextBlock(rows, lines, Join(lines), null, null);
    }

    /// <summary>Ghi chữ vừa gõ vào <paramref name="place"/>, từng phần chữ có thể có kiểu riêng.</summary>
    public PdfTextResult Write(PdfTextPlace place, string text, IReadOnlyList<PdfTextSpan> spans, PdfTextFit fit, out PdfiumEdit? edit, PdfParagraphFormat? format = null, ParagraphSetting? setting = null)
    {
        edit = null;
        var fresh = place.Lines.Count == 0;
        if (fresh && string.IsNullOrWhiteSpace(text))
        {
            return Add(place.X, place.Baseline, text, place.Style, fit, place.Cover, out edit);
        }

        var block = Find(place);
        if (format is null && IsWholeLine(block, text, spans, out var change))
        {
            var line = Edit(place.Lines[0], text, change, fit == PdfTextFit.Shrink ? fit : PdfTextFit.Ask, out edit);
            if (line.Status != PdfTextStatus.Overflow)
            {
                return line;
            }
        }

        if (!fresh && block.Whole.Runs.Any(r => PdfTextStyle.IsLegacyFont(r.FontName)))
        {
            return new PdfTextResult(PdfTextStatus.LegacyFont);
        }

        TextPlan? plan;
        try
        {
            plan = Flow(block, text, spans, fit, format, setting);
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
            _distrustOriginal = true; 
            return Write(place, text, spans, fit, out edit, format, setting);
        }

        return result;
    }

    /// <summary>Kế hoạch để xem trước lúc đang gõ: không hỏi gì, dài quá thì cứ đặt tiếp. Ném <see cref="MissingGlyphException"/> như khi ghi.</summary>
    public TextPlan? PlanFreely(TextBlock block, string text, IReadOnlyList<PdfTextSpan> spans, PdfParagraphFormat? format)
    {
        if (format is null && IsWholeLine(block, text, spans, out var change))
        {
            var line = Normalize(text);
            if (line == block.Whole.Text && change == PdfTextChange.None)
            {
                return new TextPlan([], [], [], null);
            }

            if (Plan(block.Rows, block.Whole, line, change, PdfTextFit.Ask) is { } plan)
            {
                return plan;
            }
        }

        return Flow(block, text, spans, PdfTextFit.Wrap, format, null);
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

        int At(int i) => Math.Min(shown.Length, composed ? i : typed[..Math.Min(i, typed.Length)].Normalize(NormalizationForm.FormC).Length);
    }

    private TextPlan? Flow(TextBlock block, string text, IReadOnlyList<PdfTextSpan> spans, PdfTextFit fit, PdfParagraphFormat? format, ParagraphSetting? setting)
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

        var owner = lines.SelectMany((l, i) => Enumerable.Repeat(i, l.Runs.Count)).ToArray();
        var level = runs.Select((r, i) => Raise(r, bases[0] - bases[owner[i]])).ToArray();
        string? substitute = null;
        var words = Split(block, level, text, Marks(typed, text, spans), ref substitute);
        var sized = words.Any(w => w.Parts.Any(p => Math.Abs(p.Scale - 1) > 0.001));

        var old = lines.Select(l => Regex.Matches(l.Text, "[^ ]+").Select(m => (m.Value, Spaces: SpacesBefore(l.Text, m.Index))).ToArray()).ToArray();
        var body = count > 1 ? lines[1].First.Start : block.Fresh is null ? BodyStart(block.Rows, lines[0]) : block.Frame?.Left ?? lines[0].First.Start;
        var height = lines[0].Runs.Max(r => r.Height);
        var leading = count > 1 ? (bases[0] - bases[^1]) / (count - 1) : block.Fresh is null ? LeadingNear(block.Rows, lines[0]) : block.Frame is { Leading: > 0 and var pitch } ? pitch : height * LineSpacing;
        var layout = Arrange(block, words, body, height, leading, format, setting);
        double Left(int line) => line == 0 ? layout.First : layout.Body;
        (body, leading) = (layout.Body, layout.Leading);
        var (right, align) = (layout.Right, layout.Align);

        var (start, at) = (0, 0);
        var keep = block.Fresh is null && !sized && !layout.Changed;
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
        var room = block.Cover is null ? MakeRoom(block, levels[^1], leading, layout.After, layout.Changed) : null;
        var added = new List<NewText>();
        for (var i = 0; i < rows.Count; i++)
        {
            Set(rows[i], start + i, spread: align == PdfAlign.Justify && (kept >= 0 || i < rows.Count - 1));
        }

        return new TextPlan([.. Enumerable.Range(0, runs.Count).Where(i => block.Fresh is null && owner[i] >= start && (kept < 0 || owner[i] < kept))], added, [], substitute)
        {
            Cover = cover,
            Baselines = levels,
            Pushed = room?.Pushed ?? [],
            Spill = room is { Fits: false } ? room.Limit : null,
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

        double Gap(int word) => word == 1 && layout.Hang is { } hang ? hang - words[0].Width : words[word].Spaces * SpaceWidth(words[word - 1].Parts[^1].Look, words[word - 1].Parts[^1].Font) * words[word - 1].Parts[^1].Scale;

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
                result[i] = i == 0 ? bases[0] : sized || layout.Respaced ? result[i - 1] - leading * tallest : i < count ? bases[i] : bases[^1] - leading * (i - count + 1);
            }

            return result;
        }

        bool Holds() => block.Cover is null ? MakeRoom(block, Levels()[^1], leading, layout.After, layout.Changed).Fits : block.Frame is { Rows: > 1 } frame
            ? bases[0] - Levels()[^1] <= frame.Tall + 1 : rows.Count == 1;

        void Set((int From, int To) row, int line, bool spread)
        {
            var natural = Enumerable.Range(row.From, row.To - row.From).Sum(w => ((w > row.From ? Gap(w) : 0) + words[w].Width) * shrink);
            var gaps = row.To - row.From - (row.From == 0 && layout.Hang is not null ? 2 : 1); // khoảng sau dấu đầu dòng không giãn
            var extra = spread && gaps > 0 ? (right - Left(line) - natural) / gaps : 0;
            var x = align switch
            {
                PdfAlign.Center => (Left(line) + right - natural) / 2,
                PdfAlign.Right => right - natural,
                _ => Left(line),
            };
            var chunkX = 0.0;
            Part? open = null;
            var chunk = new StringBuilder();
            for (var w = row.From; w < row.To; w++)
            {
                if (w > row.From)
                {
                    var tab = w == 1 && layout.Hang is not null;
                    x += Gap(w) * shrink + (tab ? 0 : extra);
                    chunk.Append(' ', words[w].Spaces);
                    if (tab || extra != 0)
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
        var (before, now) = Align(block.Whole.Runs, text);
        var owner = now.SelectMany((t, i) => Enumerable.Repeat(i, t.Length)).ToArray();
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
                var isMarker = words.Count == 0 && PdfParagraph.IsMarker(match.Value); // dấu đầu dòng luôn mượn font khác được, không cần báo
                if (font is not null && !isMarker && (change is { Family: null, Bold: null, Italic: null } || font.Family != (change.Family ?? SystemFont.FamilyFor(look.FontName) ?? font.Family)))
                {
                    substitute = font.Family;
                }

                if (change.Color is { } c)
                {
                    look = look with { Color = ((uint)c >> 16 & 255, (uint)c >> 8 & 255, (uint)c & 255, look.Color.A) };
                }

                var scale = change.Size is { } wanted ? wanted / look.Height : 1;
                var kern = i < match.Index + match.Length && scale == 1 && font is null ? Kern(owner[i - 1], owner[i]) : 0;
                parts.Add(new Part(run, look, piece, font, scale, Measure(look, piece, font) * scale + kern));
            }

            words.Add(new Word(match.Value, SpacesBefore(text, match.Index), parts, marked));
        }

        return words;

        // Chỉ số trên, chỉ số dưới, chữ lồng nhau (LaTeX) không đứng sát mép chữ trước: hai cụm không đổi thì giữ đúng khoảng cũ.
        double Kern(int left, int right)
        {
            if (block.Fresh is not null || right != left + 1 || before[left] != now[left] || before[right] != now[right])
            {
                return 0;
            }

            var gap = block.Whole.Runs[right].Start - block.Whole.Runs[left].End;
            return Math.Abs(gap) < 0.6 * block.Whole.Runs[left].Height ? gap : 0;
        }
    }

    /// <summary>Lề phải của đoạn, và đoạn có căn đều hai bên không.</summary>
    private (double Right, bool Justified) RightEdge(TextBlock block)
    {
        var lines = block.Lines;
        if (block.Frame is { } frame)
        {
            return (frame.Right, false);
        }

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

        return (Math.Max(right, same.Where(r => Math.Abs(r.First.Start - lines[1].First.Start) < 1.5).Max(r => r.End)), false);
    }
}
