using System.Text;
using System.Text.RegularExpressions;
using PdfTricc.Application.Common.Models;
using static PdfTricc.Infrastructure.Pdf.PdfiumNative;

namespace PdfTricc.Infrastructure.Pdf;

/// <summary>Một cụm chữ mới sẽ đặt lên trang. <see cref="Source"/> là cụm cũ để lấy font gốc và kiểu vẽ, -1 nếu không có.</summary>
internal sealed record NewText(string Text, SystemFont? Font, int Source, float FontSize, Matrix Matrix, (uint R, uint G, uint B, uint A) Color);

/// <summary>Kế hoạch sửa một dòng, tính bằng số thứ tự cụm trong dòng nên áp được cả lên bản sao để chạy thử.</summary>
internal sealed record TextPlan(IReadOnlyList<int> Removed, IReadOnlyList<NewText> Added, IReadOnlyList<(int Run, double Shift)> Moved, string? Substitute)
{
    /// <summary>Đường chân của từng dòng sau khi dồn chữ; null là vẫn một dòng ở chỗ cũ.</summary>
    public IReadOnlyList<double>? Baselines { get; init; }

    /// <summary>Số dòng sau khi tự tách.</summary>
    public int Rows { get; init; } = 1;

    /// <summary>Nội dung bên dưới phải dời xuống hoặc kéo dài, tính theo đối tượng của trang thật.</summary>
    public IReadOnlyList<(IntPtr Object, Matrix By)> Pushed { get; init; } = [];

    /// <summary>Khác null là trang hết chỗ: những gì thấp hơn mức này phải sang trang sau.</summary>
    public double? Spill { get; init; }

    /// <summary>Hình chữ nhật đặc che nội dung cũ, nằm dưới chữ mới (F14).</summary>
    public (Matrix Area, (uint R, uint G, uint B, uint A) Color)? Cover { get; init; }
}

/// <summary>Font Windows đã nhúng vào một file; mỗi font chỉ nhúng một lần.</summary>
internal sealed class EmbeddedFonts(IntPtr document)
{
    private readonly Dictionary<SystemFont, IntPtr> _fonts = [];

    public IntPtr Get(SystemFont font)
    {
        if (!_fonts.TryGetValue(font, out var handle))
        {
            handle = FPDFText_LoadFont(document, font.Data, (uint)font.Data.Length, FontTrueType, 1);
            _fonts[font] = handle != IntPtr.Zero ? handle : throw new InvalidOperationException($"Không nhúng được font {font.Family}.");
        }

        return handle;
    }

    public void Close()
    {
        foreach (var handle in _fonts.Values)
        {
            FPDFFont_Close(handle);
        }

        _fonts.Clear();
    }
}

/// <summary>
/// Sửa và thêm chữ (UC02). Chỉ thay những cụm có chữ đổi, cụm phía sau trong cùng dòng dịch theo, các dòng khác giữ nguyên (BR04).
/// </summary>
/// <param name="loss">Kết quả <see cref="PageLoss.Find"/> nếu nội dung trong file chưa được thay; rỗng nếu đã thay.</param>
/// <param name="nearbyPages">Mở lần lượt các trang gần đó, để biết font nhúng đang có những ký tự nào.</param>
internal sealed partial class PdfiumTextEditor(IntPtr document, int physicalPage, IntPtr page, PdfPageSize size, EmbeddedFonts fonts, PageLoss loss, Func<IEnumerable<IntPtr>> nearbyPages)
{
    private const double LineSpacing = 1.2;
    private const double SlantRatio = 0.21; // xiên 12 độ

    private readonly Dictionary<IntPtr, HashSet<char>> _available = [];
    private readonly HashSet<IntPtr> _searched = []; // font đã dò hết các trang gần
    private (PdfRect Area, (Matrix, (uint, uint, uint, uint)) Cover)? _covered; // xem trước hỏi lại ở mỗi phím gõ
    private bool _distrustOriginal;

    /// <summary>Khác null là vừa ghi quá cuối trang: nội dung thấp hơn mức này cần đưa sang trang mới.</summary>
    public double? Spill { get; private set; }

    public PdfTextResult Edit(PdfTextLine line, string text, PdfTextChange change, PdfTextFit fit, out PdfiumEdit? edit)
    {
        edit = null;
        var rows = PdfiumPageText.Rows(page);
        if (line.Id < 0 || line.Id >= rows.Count || rows[line.Id].Text != line.Text)
        {
            throw new InvalidOperationException("Dòng chữ đã thay đổi. Hãy chọn lại.");
        }

        var row = rows[line.Id];
        text = Normalize(text);
        if (text == row.Text && change == PdfTextChange.None)
        {
            return new PdfTextResult(PdfTextStatus.Unchanged);
        }

        if (row.Runs.Any(r => PdfTextStyle.IsLegacyFont(r.FontName)))
        {
            return new PdfTextResult(PdfTextStatus.LegacyFont);
        }

        TextPlan? plan;
        try
        {
            plan = Plan(rows, row, text, change, fit);
        }
        catch (MissingGlyphException ex)
        {
            return new PdfTextResult(PdfTextStatus.MissingGlyph, ex.Message);
        }

        var result = Finish(plan, [row], text, out edit);
        if (result.Status == PdfTextStatus.Unsafe && !_distrustOriginal && text.Length > 0)
        {
            // Có font gốc tự khai sai bảng ký tự nên chữ đặt vào bị mất: thử lại bằng font Windows tương tự.
            _distrustOriginal = true;
            return Edit(line, text, change, fit, out edit);
        }

        return result;
    }

    /// <summary>Thêm chữ; nhiều dòng thì cách nhau bằng ký tự xuống dòng.</summary>
    /// <param name="cover">Vùng cần che trước khi đặt chữ lên (F14); khi đó <paramref name="text"/> được phép rỗng.</param>
    public PdfTextResult Add(double x, double y, string text, PdfTextStyle style, PdfTextFit fit, PdfRect? cover, out PdfiumEdit? edit)
    {
        edit = null;
        var lines = text.ReplaceLineEndings("\n").Split('\n').Select(Normalize).ToList();
        if (lines.All(string.IsNullOrWhiteSpace) && cover is null)
        {
            return new PdfTextResult(PdfTextStatus.Unchanged);
        }

        try
        {
            return Lay(x, y, lines, style, fit, cover) is { } plan ? Finish(plan, null, string.Concat(lines), out edit) : new PdfTextResult(PdfTextStatus.Overflow);
        }
        catch (MissingGlyphException ex)
        {
            return new PdfTextResult(PdfTextStatus.MissingGlyph, ex.Message);
        }
    }

    /// <summary>Các đối tượng chữ gõ lên một mảnh hình, chưa đặt vào trang.</summary>
    /// <exception cref="MissingGlyphException">Không phông nào có một ký tự.</exception>
    public IEnumerable<IntPtr> Type(PdfPatchText text) =>
        Lay(text.X, text.Y, [Normalize(text.Text)], text.Style, PdfTextFit.Shrink, null, isFree: true) is { } plan ? ChangeObjects.ForText(document, page, fonts, null, plan, []).Added : [];

    /// <param name="isFree">Chỗ đặt đã tính sẵn, không cần dò chữ bên cạnh.</param>
    private TextPlan? Lay(double x, double y, List<string> lines, PdfTextStyle style, PdfTextFit fit, PdfRect? cover, bool isFree = false)
    {
        var origin = Origin(x, y, style);
        var plan = new TextPlan([], [], [], null) { Cover = cover is { } area ? CoverFor(area) : null };
        var limit = isFree ? double.MaxValue : lines.All(string.IsNullOrWhiteSpace) ? 0 : cover is null ? Limit(PdfiumPageText.Rows(page), null, origin) : Limit([], null, origin);
        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                origin = Down(origin, 1);
                continue;
            }

            var font = Pick(style.Family, style.Bold, style.Italic, line);
            if (Compose([(origin, -1, line, font, 1)], [], limit, fit, font.Family == style.Family ? null : font.Family) is not { } part)
            {
                return null;
            }

            plan = plan with { Added = [.. plan.Added, .. part.Added], Substitute = plan.Substitute ?? part.Substitute };
            origin = Down(origin, part.Rows);
        }

        return plan;
    }

    /// <summary>Cụm chữ rỗng ở chỗ sắp thêm chữ, đứng thẳng trên màn hình dù trang có bị xoay.</summary>
    private TextRun Origin(double x, double y, PdfTextStyle style)
    {
        var angle = FPDFPage_GetRotation(page) * Math.PI / 2;
        var (cos, sin) = ((float)Math.Round(Math.Cos(angle)), (float)Math.Round(Math.Sin(angle)));
        var (left, bottom) = PdfiumPageText.FromDisplay(page, size, x, y);
        var wide = (float)style.Stretch;
        var color = ((uint)style.Color >> 16 & 255, (uint)style.Color >> 8 & 255, (uint)style.Color & 255, 255u);
        var origin = new TextRun(IntPtr.Zero, -1, IntPtr.Zero, style.Family, (float)style.Size, new Matrix(cos * wide, sin * wide, -sin, cos, (float)left, (float)bottom), 0, color);
        origin.End = origin.TextEnd = origin.Start;
        return origin;
    }

    private static TextRun Down(TextRun run, int rows)
    {
        var step = rows * run.Height * LineSpacing;
        var moved = run with { Matrix = run.Matrix with { E = (float)(run.Matrix.E + step * run.Direction.Y), F = (float)(run.Matrix.F - step * run.Direction.X) } };
        moved.End = moved.Start;
        return moved;
    }

    // Màu che lấy theo giấy xung quanh, để trên trang scan ngả màu không lộ một mảng trắng.
    private (Matrix, (uint, uint, uint, uint)) CoverFor(PdfRect area)
    {
        if (_covered is { } known && known.Area == area)
        {
            return known.Cover;
        }

        var (x1, y1) = PdfiumPageText.FromDisplay(page, size, area.X, area.Y);
        var (x2, y2) = PdfiumPageText.FromDisplay(page, size, area.Right, area.Bottom);
        var (left, bottom) = (Math.Min(x1, x2), Math.Min(y1, y2));
        var (r, g, b) = PagePicture.PaperAround(page, size, area);
        var cover = (new Matrix((float)Math.Abs(x2 - x1), 0, 0, (float)Math.Abs(y2 - y1), (float)left, (float)bottom), (r, g, b, 255u));
        _covered = (area, cover);
        return cover;
    }

    internal static string Normalize(string text) => Regex.Replace(text.Normalize(NormalizationForm.FormC), "\\s", " ").TrimEnd();

    private PdfTextResult Finish(TextPlan? plan, IReadOnlyList<TextRow>? lines, string text, out PdfiumEdit? edit)
    {
        edit = null;
        if (plan is null)
        {
            return new PdfTextResult(PdfTextStatus.Overflow);
        }

        if (!IsSafe(plan, lines, text))
        {
            return new PdfTextResult(PdfTextStatus.Unsafe);
        }

        edit = ChangeObjects.ForText(document, page, fonts, lines is null ? null : Join(lines), plan, plan.Pushed);
        Spill = plan.Spill;
        return new PdfTextResult(PdfTextStatus.Success, plan.Substitute);
    }

    // ---- Lập kế hoạch ----

    private TextPlan? Plan(List<TextRow> rows, TextRow row, string text, PdfTextChange change, PdfTextFit fit)
    {
        var runs = row.Runs;
        if (text.Length == 0)
        {
            return new TextPlan([.. Enumerable.Range(0, runs.Count)], [], [], null);
        }

        var (before, now) = Align(runs, text);
        if (change == PdfTextChange.None)
        {
            var changed = Enumerable.Range(0, runs.Count).Select(i => before[i] != now[i]).ToArray();
            string? used = null;
            for (var i = 0; i < runs.Count; i++)
            {
                if (changed[i] && Resolve(runs[i], now[i], change) is not null)
                {
                    // Font gốc thiếu ký tự: thay cả đoạn liền nhau cùng kiểu để không lẫn hai font trong một cụm từ.
                    for (var j = i - 1; j >= 0 && SameLook(runs[j], runs[i]); j--)
                    {
                        changed[j] = true;
                    }

                    for (var j = i + 1; j < runs.Count && SameLook(runs[j], runs[i]); j++)
                    {
                        changed[j] = true;
                    }
                }
            }

            var (removed, added, moved) = (new List<int>(), new List<NewText>(), new List<(int, double)>());
            var shift = 0.0;
            var end = row.First.Start;
            for (var i = 0; i < runs.Count;)
            {
                var source = runs[i];
                if (!changed[i])
                {
                    moved.Add((i++, shift));
                    end = source.TextEnd + shift;
                    continue;
                }

                var piece = string.Empty;
                do
                {
                    removed.Add(i);
                    piece += now[i++];
                }
                while (i < runs.Count && changed[i] && SameLook(source, runs[i]));

                var start = source.Start + shift;
                var trimmed = piece.TrimEnd();
                var font = trimmed.Length == 0 ? null : Resolve(source, trimmed, change);
                used ??= font?.Family;
                if (trimmed.Length > 0)
                {
                    added.AddRange(Place(source, i - 1, trimmed, font, 1, start, 0));
                    end = start + Measure(source, trimmed, font);
                }

                if (i < runs.Count)
                {
                    // Giữ nguyên khoảng hở cũ trước cụm kế tiếp nếu người dùng không thêm bớt dấu cách ở đó.
                    var spaced = piece.Length > trimmed.Length;
                    var gap = spaced && before[i - 1].EndsWith(' ') ? runs[i].Start - runs[i - 1].TextEnd
                        : spaced ? SpaceWidth(source, font)
                        : before[i - 1].EndsWith(' ') || trimmed.Length == 0 ? 0
                        : runs[i].Start - runs[i - 1].TextEnd;
                    shift = (trimmed.Length == 0 ? start : end) + gap - runs[i].Start;
                }
            }

            if (end <= Math.Max(Limit(rows, row, row.First), row.End) + 0.5)
            {
                return new TextPlan(removed, added, moved, used);
            }
        }

        // Đổi kiểu chữ, thu nhỏ hoặc tách dòng: đặt lại cả dòng, gộp các cụm liền nhau cùng kiểu.
        var pieces = new List<(TextRun Source, int Index, string Text)>();
        for (var i = 0; i < runs.Count; i++)
        {
            if (pieces.Count > 0 && SameLook(pieces[^1].Source, runs[i]))
            {
                pieces[^1] = pieces[^1] with { Text = pieces[^1].Text + now[i] };
            }
            else if (now[i].Length > 0)
            {
                pieces.Add((runs[i], i, now[i]));
            }
        }

        string? substitute = null;
        var parts = new List<(TextRun, int, string, SystemFont?, double)>();
        foreach (var (source, index, part) in pieces)
        {
            var font = Resolve(source, part, change);
            if (font is not null && (change is { Family: null, Bold: null, Italic: null } || font.Family != (change.Family ?? SystemFont.FamilyFor(source.FontName))))
            {
                substitute = font.Family;
            }

            var color = change.Color is { } c ? ((uint)c >> 16 & 255, (uint)c >> 8 & 255, (uint)c & 255, source.Color.A) : source.Color;
            parts.Add((source with { Color = color }, index, part, font, change.Size is { } wanted ? wanted / source.Height : 1));
        }

        return Compose(parts, [.. Enumerable.Range(0, runs.Count)], Math.Max(Limit(rows, row, row.First), row.End), fit, substitute);
    }

    /// <summary>
    /// Chia chữ mới cho các cụm cũ bằng cách so từng từ, để phần không đổi giữ đúng vị trí và kiểu chữ,
    /// chữ gõ thay thì theo kiểu của chữ bị thay.
    /// </summary>
    internal static (string[] Before, string[] Now) Align(IReadOnlyList<TextRun> runs, string text)
    {
        var old = string.Concat(runs.Select(r => r.Text)).TrimEnd();
        var owner = runs.SelectMany((r, i) => Enumerable.Repeat(i, r.Text.Length)).Take(old.Length).ToArray();
        var target = new int[text.Length];

        var (oldWords, newWords) = (Regex.Matches(old, "[^ ]+"), Regex.Matches(text, "[^ ]+"));
        var common = new int[oldWords.Count + 1, newWords.Count + 1];
        for (var i = oldWords.Count - 1; i >= 0; i--)
        {
            for (var j = newWords.Count - 1; j >= 0; j--)
            {
                common[i, j] = oldWords[i].Value == newWords[j].Value
                    ? common[i + 1, j + 1] + 1 + oldWords[i].Length
                    : Math.Max(common[i + 1, j], common[i, j + 1]);
            }
        }

        var (o, n, oldAt, newAt) = (0, 0, 0, 0);
        while (o < oldWords.Count && n < newWords.Count)
        {
            if (oldWords[o].Value == newWords[n].Value)
            {
                Replace(oldWords[o].Index, newWords[n].Index);
                for (var k = 0; k < oldWords[o].Length; k++)
                {
                    target[newAt++] = owner[oldAt++];
                }

                o++;
                n++;
            }
            else if (common[o + 1, n] >= common[o, n + 1])
            {
                o++;
            }
            else
            {
                n++;
            }
        }

        Replace(old.Length, text.Length);
        var before = new string[runs.Count];
        var now = new string[runs.Count];
        for (var i = 0; i < runs.Count; i++)
        {
            before[i] = string.Concat(old.Where((_, k) => owner[k] == i));
            now[i] = string.Concat(text.Where((_, k) => target[k] == i));
        }

        return (before, now);

        void Replace(int oldEnd, int newEnd)
        {
            while (oldAt < oldEnd && newAt < newEnd && old[oldAt] == text[newAt])
            {
                target[newAt++] = owner[oldAt++];
            }

            var (oldTail, newTail) = (oldEnd, newEnd);
            while (oldTail > oldAt && newTail > newAt && old[oldTail - 1] == text[newTail - 1])
            {
                target[--newTail] = owner[--oldTail];
            }

            var style = oldAt < oldTail ? owner[oldAt] : newAt > 0 ? target[newAt - 1] : 0;
            Array.Fill(target, style, newAt, newTail - newAt);
            (oldAt, newAt) = (oldEnd, newEnd);
        }
    }

    private static bool SameLook(TextRun a, TextRun b) =>
        a.Font == b.Font && a.Color == b.Color && a.RenderMode == b.RenderMode && Math.Abs(a.Height - b.Height) < 0.05 && Math.Abs(a.Across - b.Across) < 0.1 * a.Height && Math.Abs(a.Stretch * a.FontSize - b.Stretch * b.FontSize) < 0.05;

    /// <summary>Đặt các cụm nối tiếp nhau từ đầu dòng. null nếu quá lề phải mà chưa được chọn cách xử lý.</summary>
    private TextPlan? Compose(List<(TextRun Source, int Index, string Text, SystemFont? Font, double Scale)> parts, int[] removed, double limit, PdfTextFit fit, string? substitute)
    {
        var start = parts[0].Source.Start;
        var width = parts.Sum(p => Measure(p.Source, p.Text, p.Font) * p.Scale);
        var shrink = 1.0;
        var wrap = false;
        if (start + width > limit + 0.5)
        {
            switch (fit)
            {
                case PdfTextFit.Ask:
                    return null;
                case PdfTextFit.Shrink:
                    shrink = Math.Max(0.2, (limit - start) / width);
                    break;
                default:
                    wrap = true;
                    break;
            }
        }

        var added = new List<NewText>();
        var x = start;
        var down = 0.0;
        var leading = parts.Max(p => p.Source.Height * p.Scale) * LineSpacing;
        foreach (var (source, index, text, font, ownScale) in parts)
        {
            var scale = ownScale * shrink;
            var chunk = new StringBuilder();
            var chunkStart = x;
            void Flush()
            {
                if (!string.IsNullOrWhiteSpace(chunk.ToString()))
                {
                    added.AddRange(Place(source, index, chunk.ToString().TrimEnd(), font, scale, chunkStart, down));
                }

                chunk.Clear();
            }

            foreach (Match word in Regex.Matches(text, " +|[^ ]+"))
            {
                var wide = Measure(source, word.Value, font) * scale;
                if (wrap && x > start && word.Value[0] != ' ' && x + wide > limit)
                {
                    Flush();
                    down += leading;
                    x = chunkStart = start;
                }

                chunk.Append(word.Value);
                x += wide;
            }

            Flush();
        }

        return new TextPlan(removed, added, [], substitute) { Rows = 1 + (int)Math.Round(down / leading) };
    }

    /// <summary>Chữ được đi tới đâu: lề phải của trang, hoặc chữ kế bên trên cùng dòng (ô khác của bảng).</summary>
    private double Limit(List<TextRow> rows, TextRow? own, TextRun at)
    {
        var same = rows.Where(r => Math.Abs(r.First.Direction.X - at.Direction.X) < 0.01 && Math.Abs(r.First.Direction.Y - at.Direction.Y) < 0.01).ToList();
        (double, double)[] corners = [(0, 0), (size.Width, 0), (0, size.Height), (size.Width, size.Height)];
        var edges = corners.Select(c => PdfiumPageText.FromDisplay(page, size, c.Item1, c.Item2)).Select(c => at.Along(c.X, c.Y)).ToList();
        var margin = same.Count > 0 ? Math.Clamp(same.Min(r => r.First.Start) - edges.Min(), 9, 72) : 36;
        var limit = edges.Max() - margin;
        if (same.Count > 0)
        {
            limit = Math.Clamp(same.Max(r => r.End), limit, Math.Max(limit, edges.Max() - 9));
        }

        foreach (var other in same.Where(r => r != own && Math.Abs(r.First.Across - at.Across) < 0.5 * at.Height && r.First.Start > at.Start + 1))
        {
            limit = Math.Min(limit, other.First.Start - 0.3 * at.Height);
        }

        // Vạch bên phải của ô bảng, và cột chữ bên cạnh.
        var middle = at.Across + 0.3 * at.Height;
        foreach (var edge in Things(at).Where(t => t.Plain && t.Low < middle && t.High > middle && t.To > at.Start + at.Height && t.High - t.Low < 0.8 * Math.Max(size.Width, size.Height)))
        {
            var right = edge.From > at.Start + 1 ? edge.From : edge.To;
            limit = Math.Min(limit, right - 0.3 * at.Height);
        }

        return own is not null && Gutters(rows, own) is (_, < double.MaxValue) gutters ? Math.Min(limit, gutters.Right - at.Height) : limit;
    }

    /// <summary>Đặt một cụm. Font gốc không có dấu cách (hay gặp ở file in từ trình duyệt) thì đặt từng từ, chừa khoảng hở.</summary>
    private List<NewText> Place(TextRun source, int index, string text, SystemFont? font, double scale, double along, double down)
    {
        // Nhiều file ghi dấu cách bằng U+00A0; gõ dấu cách thường vào font đó thì PDFium bỏ mất.
        if (font is null && !Available(source.Font).Contains(' ') && Available(source.Font).Contains('\u00A0'))
        {
            text = text.Replace(' ', '\u00A0');
        }

        var words = font is null && text.Contains(' ') && !Available(source.Font).Contains(' ');
        var result = new List<NewText>();
        foreach (Match part in Regex.Matches(text, words ? " +|[^ ]+" : ".+"))
        {
            if (!string.IsNullOrWhiteSpace(part.Value))
            {
                var (dx, dy) = source.Direction;
                var across = source.Across - down;
                var m = source.Matrix;
                var (c, d) = (m.C, m.D);
                if (font is { Slant: true })
                {
                    var height = Math.Sqrt(m.C * m.C + m.D * m.D);
                    (c, d) = ((float)(m.C + SlantRatio * height * dx), (float)(m.D + SlantRatio * height * dy));
                }

                var matrix = new Matrix((float)(m.A * scale), (float)(m.B * scale), (float)(c * scale), (float)(d * scale), (float)(along * dx - across * dy), (float)(along * dy + across * dx));
                result.Add(new NewText(part.Value, font, index, source.FontSize, matrix, source.Color));
            }

            along += Measure(source, part.Value, font) * scale;
        }

        return result;
    }

    private double Measure(TextRun source, string text, SystemFont? font)
    {
        var handle = font is null ? source.Font : fonts.Get(font);
        return text.Sum(c =>
        {
            if (c is ' ' or '\u00A0')
            {
                return SpaceWidth(source, font);
            }

            FPDFFont_GetGlyphWidth(handle, c, source.FontSize, out var width);
            return width * source.Stretch;
        });
    }

    private double SpaceWidth(TextRun source, SystemFont? font)
    {
        var own = Available(source.Font);
        if (font is null && !own.Contains(' ') && !own.Contains('\u00A0'))
        {
            return 0.25 * source.FontSize * source.Stretch;
        }

        FPDFFont_GetGlyphWidth(font is null ? source.Font : fonts.Get(font), font is null && !own.Contains(' ') ? '\u00A0' : ' ', source.FontSize, out var width);
        return width * source.Stretch;
    }

    // ---- Chọn font (BR05) ----

    /// <summary>null là dùng được font gốc; khác null là font Windows phải dùng.</summary>
    private SystemFont? Resolve(TextRun source, string text, PdfTextChange change)
    {
        if (!_distrustOriginal && change is { Family: null, Bold: null, Italic: null } && text.All(c => c == ' ' || Available(source.Font, text).Contains(c)))
        {
            return null;
        }

        var flags = FPDFFont_GetFlags(source.Font);
        var (bold, italic) = (change.Bold ?? source.Bold, change.Italic ?? source.Italic);
        var family = change.Family ?? SystemFont.FamilyFor(source.FontName);
        if (change.Family is null && family is not null && SystemFont.Get(family, bold, italic) is var same && !text.All(c => c == ' ' || same.Has(c)))
        {
            family = null; // có cài đúng font đó nhưng nó cũng thiếu ký tự: lấy font thông dụng cùng dáng
        }

        family ??= SystemFont.LatexFamily(source.FontName) ?? ((flags & FontFixedPitch) != 0 ? "Courier New" : (flags & FontSerif) != 0 ? "Times New Roman" : "Arial");
        return Pick(family, bold, italic, text);
    }

    internal static SystemFont Pick(string family, bool bold, bool italic, string text)
    {
        foreach (var name in new[] { family, "Segoe UI", "Arial", "Times New Roman", "Segoe UI Symbol" })
        {
            var font = SystemFont.Get(name, bold, italic);
            if (text.All(c => c == ' ' || font.Has(c)))
            {
                return font;
            }
        }

        var first = SystemFont.Get("Segoe UI", bold, italic);
        throw new MissingGlyphException(text.First(c => c != ' ' && !first.Has(c)).ToString());
    }

    /// <summary>
    /// Các ký tự chắc chắn có trong font gốc. Font nhúng thường chỉ chứa ký tự đã dùng, mà PDFium không báo khi thiếu,
    /// nên chỉ tin những ký tự đã thấy hiện ra bằng chính font đó ở trang này hoặc các trang gần.
    /// </summary>
    private HashSet<char> Available(IntPtr font, string? needed = null)
    {
        if (!_available.TryGetValue(font, out var known))
        {
            _available[font] = known = FPDFFont_GetIsEmbedded(font) == 1 ? [] : [.. Enumerable.Range(32, 95).Select(i => (char)i)];
            Collect(page);
        }

        if (needed is not null && !_searched.Contains(font) && needed.Any(c => c != ' ' && !known.Contains(c)))
        {
            var found = false;
            foreach (var other in nearbyPages())
            {
                Collect(other);
                if (needed.All(c => c == ' ' || known.Contains(c)))
                {
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                _searched.Add(font);
            }
        }

        return known;

        void Collect(IntPtr from)
        {
            var same = new Dictionary<IntPtr, bool>();
            foreach (var (obj, c) in PdfiumPageText.Characters(from))
            {
                if (obj != IntPtr.Zero && c != '\uFFFD')
                {
                    if (!same.TryGetValue(obj, out var match))
                    {
                        same[obj] = match = FPDFTextObj_GetFont(obj) == font;
                    }

                    if (match)
                    {
                        known.Add(c);
                    }
                }
            }
        }
    }

    // ---- Chạy thử trên bản sao ----

    private bool IsSafe(TextPlan plan, IReadOnlyList<TextRow>? lines, string text) => PdfiumTrial.Run(document, physicalPage, size, loss, (copy, target, copyFonts) =>
    {
        var same = lines is null ? null : Twin(target, lines);
        if (lines is not null && same is null)
        {
            return null;
        }

        var twins = plan.Pushed.Count == 0 ? null : PdfiumTrial.Twins(page, target);
        return plan.Pushed.Count > 0 && twins is null ? null : ChangeObjects.ForText(copy, target, copyFonts, same, plan, [.. plan.Pushed.Select(p => (twins![p.Object], p.By))]);
    }, lines is null ? string.Empty : string.Concat(lines.Select(l => l.Text)), text);
}

internal sealed class MissingGlyphException(string character) : Exception(character);

/// <summary>Font gốc không nhận chữ, dù bảng ký tự của nó khai là có.</summary>
internal sealed class TextRejectedException() : InvalidOperationException("PDFium không tạo được chữ mới.");

/// <summary>Ảnh chụp một trang để so trước và sau khi sửa.</summary>
internal sealed class PagePicture
{
    private const int Width = 1000;

    private readonly byte[] _pixels;
    private readonly bool[] _masked;
    private readonly int _height;

    private PagePicture(byte[] pixels, int height)
    {
        _pixels = pixels;
        _height = height;
        _masked = new bool[Width * height];
    }

    public static unsafe PagePicture Take(IntPtr page, PdfPageSize size)
    {
        var height = Math.Clamp((int)(Width * size.Height / size.Width), 1, 8000);
        var pixels = new byte[Width * height * 4];
        fixed (byte* data = pixels)
        {
            var bitmap = FPDFBitmap_CreateEx(Width, height, BitmapBgrx, (IntPtr)data, Width * 4);
            FPDFBitmap_FillRect(bitmap, 0, 0, Width, height, 0xFFFFFFFF);
            FPDF_RenderPageBitmap(bitmap, page, 0, 0, Width, height, 0, RenderAnnotations);
            FPDFBitmap_Destroy(bitmap);
        }

        return new PagePicture(pixels, height);
    }

    /// <summary>
    /// Màu giấy quanh mép một vùng. Chỉ chụp vùng đó, đủ nét kể cả trên bản vẽ khổ lớn, rồi lấy độ sáng chiếm nhiều điểm nhất:
    /// đường kẻ bảng hay nét chữ nằm sát mép chỉ là phần nhỏ nên không làm lệch màu.
    /// </summary>
    public static unsafe (uint R, uint G, uint B) PaperAround(IntPtr page, PdfPageSize size, PdfRect area)
    {
        const double band = 2; // lấy màu trong khoảng này ở cả hai phía của mép
        const int near = 8; // giấy scan lấm tấm, độ sáng lệch chừng này vẫn là giấy
        var scale = Math.Clamp(1600 / (Math.Max(area.Width, area.Height) + 2 * band), 0.5, 4);
        var (left, top) = ((int)Math.Floor((area.X - band) * scale), (int)Math.Floor((area.Y - band) * scale));
        var (width, height) = ((int)Math.Ceiling((area.Width + 2 * band) * scale), (int)Math.Ceiling((area.Height + 2 * band) * scale));
        var (pageWidth, pageHeight) = ((int)Math.Round(size.Width * scale), (int)Math.Round(size.Height * scale));
        var pixels = new byte[width * height * 4];
        fixed (byte* data = pixels)
        {
            var bitmap = FPDFBitmap_CreateEx(width, height, BitmapBgrx, (IntPtr)data, width * 4);
            FPDFBitmap_FillRect(bitmap, 0, 0, width, height, 0xFFFFFFFF);
            FPDF_RenderPageBitmap(bitmap, page, -left, -top, pageWidth, pageHeight, 0, RenderAnnotations);
            FPDFBitmap_Destroy(bitmap);
        }

        var edge = (int)Math.Ceiling(2 * band * scale);
        var samples = new List<(byte R, byte G, byte B, int Light)>();
        var count = new int[256];
        for (var y = Math.Max(0, -top); y < Math.Min(height, pageHeight - top); y++)
        {
            for (var x = Math.Max(0, -left); x < Math.Min(width, pageWidth - left); x++)
            {
                if (x >= edge && x < width - edge && y >= edge && y < height - edge)
                {
                    continue;
                }

                var at = (y * width + x) * 4;
                var (b, g, r) = (pixels[at], pixels[at + 1], pixels[at + 2]);
                var light = (r * 299 + g * 587 + b * 114) / 1000;
                samples.Add((r, g, b, light));
                count[light]++;
            }
        }

        if (samples.Count == 0)
        {
            return (255, 255, 255);
        }

        var paper = Enumerable.Range(0, 256).MaxBy(light => count[Math.Max(0, light - near)..Math.Min(256, light + near + 1)].Sum());
        var kept = samples.Where(s => Math.Abs(s.Light - paper) <= near).ToList();
        uint Middle(Func<(byte R, byte G, byte B, int Light), byte> channel) => kept.Select(channel).Order().ElementAt(kept.Count / 2);
        return (Middle(s => s.R), Middle(s => s.G), Middle(s => s.B));
    }

    public void Mask(IntPtr page, IEnumerable<IntPtr> objects)
    {
        const int margin = 4;
        foreach (var obj in objects)
        {
            FPDFPageObj_GetBounds(obj, out var left, out var bottom, out var right, out var top);
            FPDF_PageToDevice(page, 0, 0, Width, _height, 0, left, bottom, out var x1, out var y1);
            FPDF_PageToDevice(page, 0, 0, Width, _height, 0, right, top, out var x2, out var y2);
            for (var y = Math.Max(0, Math.Min(y1, y2) - margin); y <= Math.Min(_height - 1, Math.Max(y1, y2) + margin); y++)
            {
                for (var x = Math.Max(0, Math.Min(x1, x2) - margin); x <= Math.Min(Width - 1, Math.Max(x1, x2) + margin); x++)
                {
                    _masked[y * Width + x] = true;
                }
            }
        }
    }

    public bool SameAs(PagePicture other)
    {
        var different = 0;
        for (var i = 0; i < _masked.Length; i++)
        {
            if (!_masked[i] && (Far(i * 4) || Far(i * 4 + 1) || Far(i * 4 + 2)) && !(IsNudged(this, other, i) && IsNudged(other, this, i)))
            {
                different++;
            }
        }

        return different <= 5;

        bool Far(int at) => Math.Abs(_pixels[at] - other._pixels[at]) > 48;
    }

    // PDFium ghi toạ độ làm tròn nên mép chữ có thể lệch chưa tới một điểm ảnh, mắt không thấy: màu đó phải có ngay sát bên.
    private static bool IsNudged(PagePicture a, PagePicture b, int at)
    {
        var (x, y) = (at % Width, at / Width);
        for (var channel = 0; channel < 3; channel++)
        {
            var (least, most) = (255, 0);
            for (var row = Math.Max(0, y - 1); row <= Math.Min(a._height - 1, y + 1); row++)
            {
                for (var column = Math.Max(0, x - 1); column <= Math.Min(Width - 1, x + 1); column++)
                {
                    var value = b._pixels[(row * Width + column) * 4 + channel];
                    (least, most) = (Math.Min(least, value), Math.Max(most, value));
                }
            }

            if (a._pixels[at * 4 + channel] < least - 48 || a._pixels[at * 4 + channel] > most + 48)
            {
                return false;
            }
        }

        return true;
    }
}
