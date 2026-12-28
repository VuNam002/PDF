using System.Globalization;
using System.Text.RegularExpressions;
using PdfTricc.Application.Common.Models;

namespace PdfTricc.Application.Common.Word;

/// <summary>Nhìn cả file một lượt để biết những điều một trang riêng lẻ không cho biết: lề, cỡ chữ thân bài, đầu và chân trang, tiêu đề.</summary>
public static partial class DocumentReader
{
    private const double Zone = 0.13; // đầu trang và chân trang chỉ nằm trong phần này của trang

    public static WordContent Read(IReadOnlyList<PdfPageLayout> layouts, IReadOnlyList<PdfOutlineItem> outline)
    {
        var body = BodyStyle(layouts);
        var (rest, repeated, numbers) = TakeRepeated(layouts);
        var margins = layouts.Select(l => l.Size).Distinct().ToDictionary(s => s, s => MarginsOf(s, rest.Where(l => l.Size == s).ToList()));
        var (spacing, justified) = Habits(rest, margins);

        var pages = new List<WordPage>();
        for (var i = 0; i < rest.Count; i++)
        {
            var edge = margins[rest[i].Size];
            var (from, to) = (edge.Left, rest[i].Size.Width - edge.Right);
            var page = new PageReader(rest[i], i, from, to, spacing, justified).Read();
            pages.Add(page with
            {
                Header = Repeat(l => l.Y < rest[i].Size.Height / 2),
                Footer = Repeat(l => l.Y >= rest[i].Size.Height / 2),
                Number = numbers[i],
            });

            IReadOnlyList<WordBlock> Repeat(Func<PdfRect, bool> here)
            {
                var part = repeated[i];
                var own = part with
                {
                    Lines = [.. part.Lines.Where(l => here(Box(l)))],
                    Shapes = [.. part.Shapes.Where(s => here(s.Bounds))],
                    Images = [.. part.Images.Where(s => here(s.Bounds))],
                };
                if (own.Lines.Count + own.Shapes.Count + own.Images.Count == 0)
                {
                    return [];
                }

                var blocks = new PageReader(own, i, from, to, 1, false).Read().Blocks;
                return numbers[i] is { } number ? [.. blocks.Select(b => MarkNumber(b, number))] : blocks;
            }
        }

        return new WordContent(FindHeadings(pages, body, outline), margins, body, spacing);
    }

    private static PdfRect Box(PdfLayoutLine line) => new(line.Line.X, line.Line.Y, line.Line.Width, line.Line.Height);

    private static PdfTextStyle BodyStyle(IReadOnlyList<PdfPageLayout> layouts) =>
        layouts.SelectMany(l => l.Lines).SelectMany(l => l.Runs).GroupBy(r => (r.Style.Family, Size: Math.Round(r.Style.Size * 2) / 2))
            .MaxBy(g => g.Sum(r => r.Text.Length))?.Key is { } most ? new PdfTextStyle(most.Family, most.Size, false, false, 0) : new PdfTextStyle("Times New Roman", 13, false, false, 0);

    private static WordMargins MarginsOf(PdfPageSize size, List<PdfPageLayout> layouts)
    {
        var pages = layouts.Select(l => l.Lines.Where(x => Math.Abs(x.Angle) < 3).Select(Box).ToList()).Where(l => l.Count > 0).ToList();
        if (pages.Count == 0)
        {
            return new WordMargins(56, 56, 56, 56);
        }

        // Lề trái là chỗ nhiều dòng bắt đầu nhất, không tính các dòng căn giữa.
        var starts = pages.SelectMany(p => p).GroupBy(b => Math.Round(b.X)).ToDictionary(g => g.Key, g => g.Count());
        var often = Math.Max(2, 0.25 * starts.Values.Max());
        var left = starts.Where(s => s.Value + starts.GetValueOrDefault(s.Key + 1) >= often).Select(s => s.Key).DefaultIfEmpty(starts.Keys.Min()).Min(); // không hai dòng nào thẳng lề thì lấy dòng sát trái nhất
        var ends = pages.Select(p => p.Max(b => b.Right)).Order().ToList();
        var right = size.Width - ends[(int)(0.75 * (ends.Count - 1))];
        var top = pages.Select(p => p.Min(b => b.Y)).Order().ElementAt((int)(0.2 * (pages.Count - 1)));
        var bottom = size.Height - pages.Select(p => p.Max(b => b.Bottom)).Order().ElementAt((int)(0.9 * (pages.Count - 1)));
        var most = size.Width * 0.3;
        return new WordMargins(Math.Clamp(left, 14, most), Math.Clamp(top, 14, 100), pages.Count == 1 && right > left + 20 ? Math.Clamp(left, 14, most) : Math.Clamp(right, 14, most), Math.Clamp(bottom, 28, 85));
    }

    /// <summary>Giãn dòng hay gặp nhất và file này có căn đều hai bên không.</summary>
    private static (double Spacing, bool Justified) Habits(IReadOnlyList<PdfPageLayout> layouts, Dictionary<PdfPageSize, WordMargins> margins)
    {
        var steps = new Dictionary<double, int>();
        var (even, ragged) = (0, 0);
        foreach (var layout in layouts)
        {
            var right = layout.Size.Width - margins[layout.Size].Right;
            var lines = layout.Lines.Select(l => l.Line).ToList();
            var seen = new HashSet<PdfTextLine>();
            foreach (var line in lines.Where(l => !seen.Contains(l)))
            {
                var group = PdfParagraph.Of(lines, line, margins[layout.Size].Left + right);
                seen.UnionWith(group);
                if (group.Count < 3)
                {
                    continue;
                }

                var format = PdfParagraph.Read(lines, group, layout.Size.Width);
                var step = Math.Round((format.Spacing ?? 1) * 20) / 20;
                steps[step] = steps.GetValueOrDefault(step) + group.Count;
                (even, ragged) = format.Align == PdfAlign.Justify ? (even + 1, ragged) : (even, ragged + 1);
            }
        }

        return (steps.Count == 0 ? 1.15 : steps.MaxBy(s => s.Value).Key, even > ragged);
    }

    // ---- Đầu trang, chân trang ----

    private static (List<PdfPageLayout> Others, List<PdfPageLayout> Repeated, int?[] Numbers) TakeRepeated(IReadOnlyList<PdfPageLayout> layouts)
    {
        var need = Math.Max(2, 0.4 * layouts.Count);
        var numbers = new int?[layouts.Count];
        bool AtEdge(PdfPageLayout l, PdfRect b) => b.Bottom < Zone * l.Size.Height || b.Y > (1 - Zone) * l.Size.Height;
        static string Shape(string text) => Regex.Replace(text.Trim(), @"\d+", "#");

        // Số trang: chữ giống nhau trừ con số, và con số tăng đúng theo trang.
        var shift = layouts.SelectMany((l, i) => l.Lines.Where(x => AtEdge(l, Box(x))).SelectMany(x => Regex.Matches(x.Line.Text, @"\d+").Select(m => (Key: Shape(x.Line.Text), Page: i, Value: int.TryParse(m.Value, out var v) ? v - i : int.MinValue))))
            .Where(n => n.Value > int.MinValue).GroupBy(n => (n.Key, n.Value)).Select(g => (g.Key, Pages: g.Select(n => n.Page).Distinct().Count())).Where(g => g.Pages >= need).OrderByDescending(g => g.Pages).Select(g => ((string, int)?)g.Key).FirstOrDefault();
        var texts = layouts.SelectMany((l, i) => l.Lines.Where(x => AtEdge(l, Box(x))).Select(x => (Key: (x.Line.Text.Trim(), Math.Round(x.Line.Y / 6)), Page: i)))
            .GroupBy(n => n.Key).Where(g => g.Select(n => n.Page).Distinct().Count() >= need).Select(g => g.Key).ToHashSet();
        bool SameText(PdfTextLine l) => texts.Contains((l.Text.Trim(), Math.Round(l.Y / 6)));
        static (double, double, double, double) Place(PdfRect b) => (Math.Round(b.X / 3), Math.Round(b.Y / 3), Math.Round(b.Width / 3), Math.Round(b.Height / 3));
        HashSet<(double, double, double, double)> Places(Func<PdfPageLayout, IEnumerable<PdfRect>> of) => layouts.SelectMany((l, i) => of(l).Where(b => AtEdge(l, b)).Select(b => (Key: Place(b), Page: i)))
            .GroupBy(n => n.Key).Where(g => g.Select(n => n.Page).Distinct().Count() >= need).Select(g => g.Key).ToHashSet();
        var shapes = Places(l => l.Shapes.Select(s => s.Bounds));
        var images = Places(l => l.Images.Select(s => s.Bounds));

        var (rest, repeated) = (new List<PdfPageLayout>(), new List<PdfPageLayout>());
        for (var i = 0; i < layouts.Count; i++)
        {
            var l = layouts[i];
            var taken = l.Lines.Where(x => AtEdge(l, Box(x)) && (SameText(x.Line) || IsNumber(x.Line, i))).ToHashSet();
            if (taken.Any(x => IsNumber(x.Line, i)))
            {
                numbers[i] = shift!.Value.Item2 + i;
            }

            bool Drop(PdfRect b, HashSet<(double, double, double, double)> known) => AtEdge(l, b) && known.Contains(Place(b));
            rest.Add(l with { Lines = [.. l.Lines.Where(x => !taken.Contains(x))], Shapes = [.. l.Shapes.Where(s => !Drop(s.Bounds, shapes))], Images = [.. l.Images.Where(s => !Drop(s.Bounds, images))] });
            repeated.Add(l with { Lines = [.. taken], Shapes = [.. l.Shapes.Where(s => Drop(s.Bounds, shapes))], Images = [.. l.Images.Where(s => Drop(s.Bounds, images))], Blocks = [] });
        }

        return (rest, repeated, numbers);

        bool IsNumber(PdfTextLine line, int page) => shift is var (key, first) && Shape(line.Text) == key && Regex.Matches(line.Text, @"\d+").Any(m => int.TryParse(m.Value, out var v) && v == first + page);
    }

    private static WordBlock MarkNumber(WordBlock block, int number) => block switch
    {
        WordParagraph p => p with
        {
            Marker = null,
            Lines = [.. p.Lines.Select((line, i) => (IReadOnlyList<WordRun>)[.. (i == 0 && p.Marker is { } m ? line.Prepend(new WordRun(m.Text + " ", m.Style)) : line).SelectMany(r => Cut(r, number))])],
        },
        WordTable t => t with { Cells = [.. t.Cells.Select(c => c with { Blocks = [.. c.Blocks.Select(b => MarkNumber(b, number))] })] },
        _ => block,
    };

    private static IEnumerable<WordRun> Cut(WordRun run, int number)
    {
        var match = Regex.Match(run.Text, $@"(?<!\d){number.ToString(CultureInfo.InvariantCulture)}(?!\d)");
        if (!match.Success)
        {
            return [run];
        }

        return new[] { run with { Text = run.Text[..match.Index] }, run with { Text = match.Value, IsPageNumber = true }, run with { Text = run.Text[(match.Index + match.Length)..] } }.Where(r => r.Text.Length > 0);
    }

    // ---- Tiêu đề ----

    private static List<WordPage> FindHeadings(List<WordPage> pages, PdfTextStyle body, IReadOnlyList<PdfOutlineItem> outline)
    {
        // File có mục lục nhúng sẵn thì tin theo nó.
        var known = outline.Where(o => o.Level < 3 && o.Page is not null && o.Title.Length > 1).GroupBy(o => (Page: o.Page!.Value, Title: Plain(o.Title))).ToDictionary(g => g.Key, g => g.First().Level + 1);
        var titlePage = pages.Count > 3 && pages[0].Blocks.OfType<WordParagraph>().ToList() is { Count: > 0 } cover && cover.Count(p => p.Align == PdfAlign.Center) > 0.5 * cover.Count;
        var sizes = pages.SelectMany(p => Paragraphs(p.Blocks)).Where(p => IsTitleLike(p) && p.Style.Size > body.Size + 0.9).Select(p => Math.Round(p.Style.Size)).Distinct().OrderDescending().Take(3).ToList();
        return [.. pages.Select((page, i) => page with { Blocks = [.. page.Blocks.Select(b => Mark(b, i))] })];

        WordBlock Mark(WordBlock block, int page) => block switch
        {
            WordParagraph p => LevelOf(p, page) is > 0 and var level ? p with { Heading = level } : p,
            WordColumns c => c with { Columns = [.. c.Columns.Select(k => k with { Blocks = [.. k.Blocks.Select(b => Mark(b, page))] })] },
            _ => block,
        };

        int LevelOf(WordParagraph p, int page)
        {
            if (known.Count > 0)
            {
                var text = Plain(p.Marker?.Text + p.Text);
                return known.TryGetValue((page, text), out var level) || known.TryGetValue((page, Plain(p.Text)), out level) ? level : 0;
            }

            if ((titlePage && page == 0) || !IsTitleLike(p))
            {
                return 0;
            }

            var title = (p.Marker?.Text + " " + p.Text).Trim();
            if (ChapterTitle().IsMatch(title))
            {
                return 1;
            }

            var bold = IsBold(p);
            if (bold && NumberedTitle().Match(title) is { Success: true } number)
            {
                return Math.Min(3, number.Groups[1].Value.Count(c => c == '.') + 1);
            }

            var size = sizes.IndexOf(Math.Round(p.Style.Size));
            return size >= 0 ? size + 1 : bold && (RomanTitle().IsMatch(title) || ArticleTitle().IsMatch(title)) ? 2 : 0;
        }

        bool IsTitleLike(WordParagraph p) => p.Lines.Count <= 3 && p.Tabs.Count == 0 && p.Text.Length is > 1 and < 160 && p.Text.Any(char.IsLetter) && p.Text[^1] is not ('.' or ';' or ',' or ':')
            && (p.Style.Size > body.Size + 0.9 || IsBold(p));

        static bool IsBold(WordParagraph p) => p.Lines.All(l => l.All(r => r.Style.Bold || string.IsNullOrWhiteSpace(r.Text)));
    }

    private static IEnumerable<WordParagraph> Paragraphs(IEnumerable<WordBlock> blocks) =>
        blocks.SelectMany(b => b is WordColumns c ? c.Columns.SelectMany(k => k.Blocks) : [b]).OfType<WordParagraph>();

    private static string Plain(string text) => string.Concat(text.Where(char.IsLetterOrDigit)).ToUpperInvariant();

    [GeneratedRegex(@"^(CHƯƠNG|PHẦN|CHAPTER|PART)\s+([\dIVXLC]+|MỘT|HAI|BA|BỐN|NĂM)\b", RegexOptions.IgnoreCase)]
    private static partial Regex ChapterTitle();

    [GeneratedRegex(@"^(\d{1,2}(?:\.\d{1,2}){0,3})\.?\s+\p{L}")]
    private static partial Regex NumberedTitle();

    [GeneratedRegex(@"^[IVX]{1,5}\.\s+\p{L}")]
    private static partial Regex RomanTitle();

    [GeneratedRegex(@"^(Điều|Mục|Bài)\s+\d+", RegexOptions.IgnoreCase)]
    private static partial Regex ArticleTitle();
}
