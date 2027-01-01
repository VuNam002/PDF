using PdfTricc.Application.Common.Models;

namespace PdfTricc.Infrastructure.Pdf;

/// <summary>Kiểu đoạn trước khi sửa. Sửa nhiều đoạn thì phải đo hết trước, vì sửa đoạn này làm đổi căn cứ để đoán đoạn kia.</summary>
/// <param name="Left">Mép trái của cột chữ chứa đoạn.</param>
/// <param name="Leading">Khoảng cách dòng.</param>
/// <param name="Trail">Giãn dòng thì nội dung bên dưới cũng lùi ra; false khi bên cạnh có đoạn khác đã làm việc đó.</param>
internal sealed record ParagraphSetting(PdfAlign Align, double Left, double Right, double Leading, bool Trail = true);

/// <summary>Căn lề, giãn dòng, dấu đầu dòng (UC02).</summary>
internal sealed partial class PdfiumTextEditor
{
    /// <param name="First">Chỗ bắt đầu của dòng đầu; <paramref name="Body"/> là của các dòng sau.</param>
    /// <param name="Hang">Từ dấu đầu dòng tới chữ; null là không có dấu.</param>
    /// <param name="After">Phần giãn thêm sau dòng cuối.</param>
    /// <param name="Changed">Phải đặt lại mọi dòng.</param>
    private sealed record Layout(PdfAlign Align, double First, double Body, double Right, double Leading, double? Hang, double After, bool Respaced, bool Changed);

    private Layout Arrange(TextBlock block, List<Word> words, double body, double height, double leading, PdfParagraphFormat? format, ParagraphSetting? setting)
    {
        var lines = block.Lines;
        var first = lines[0].First.Start;
        var (right, justified) = RightEdge(block);
        var single = lines.Count == 1;

        // ---- Dấu đầu dòng ----
        var marked = words.Count > 1 && PdfParagraph.IsMarker(words[0].Text);
        var before = block.Fresh is null && TextAfterMarker(lines[0]) is { } text ? text - first : (double?)null;
        double? hang = null;
        if (marked && format?.List is PdfList.Bullet or PdfList.Number)
        {
            // Hở quá một cỡ chữ thì lần sau đọc lại, dấu và chữ bị coi là hai ô khác nhau.
            var least = words[0].Width + 0.3 * height;
            hang = Math.Max(before ?? Math.Min((format!.List == PdfList.Bullet ? 1.2 : 1.7) * height, words[0].Width + 0.9 * height), least);
            first = before is null ? Math.Min(first, body) : first;
            body = first + hang.Value;
        }
        else if (format?.List is not null)
        {
            body = before is null ? body : first;
        }
        else if (marked && before is not null)
        {
            hang = Math.Max(before.Value, words[0].Width);
            body = single ? first + before.Value : body;
        }

        var old = lines[0].Text.Split(' ')[0];
        var changed = format?.List is not null && block.Fresh is null && (PdfParagraph.IsMarker(old) ? old : null) != (marked ? words[0].Text : null);
        if (format is null && single)
        {
            return new Layout(PdfAlign.Left, first, body, right, leading, hang, 0, false, false);
        }

        // ---- Căn lề ----
        var was = setting?.Align ?? AlignOf(block);
        var align = format?.Align ?? was;
        if (align != was || was is PdfAlign.Center or PdfAlign.Right)
        {
            var column = setting is null ? Column(block) : (setting.Left, setting.Right);
            right = justified ? right : column.Right;
            if (was is PdfAlign.Center or PdfAlign.Right)
            {
                (first, body) = (column.Left, column.Left + (hang ?? 0));
            }

            if (align == was)
            {
                // Giữ đúng trục cũ, dù cột chữ đoán có lệch.
                var widest = lines.Max(l => l.End - l.First.Start);
                if (was == PdfAlign.Center)
                {
                    var middle = lines.Average(l => (l.First.Start + l.End) / 2);
                    var half = Math.Max(Math.Min(middle - column.Left, column.Right - middle), widest / 2);
                    (first, right) = (middle - half, middle + half);
                }
                else
                {
                    right = lines.Max(l => l.End);
                    first = Math.Min(column.Left, right - widest);
                }
            }

            changed |= align != was;
        }

        if (align is PdfAlign.Center or PdfAlign.Right)
        {
            first = body = Math.Min(first, body);
        }

        // ---- Giãn dòng ----
        var after = 0.0;
        var respaced = false;
        if (format?.Spacing is { } spacing)
        {
            var from = setting?.Leading ?? leading;
            var to = spacing * PdfParagraphFormat.Single * height;
            respaced = Math.Abs(to - from) > 0.02 * height;
            if (respaced)
            {
                leading = to;
                after = block.Fresh is null && setting is not { Trail: false } ? to - from : 0;
            }
        }

        return new Layout(align, first, body, right, leading, hang, after, respaced, changed || respaced);
    }

    /// <summary>Chỗ chữ bắt đầu sau dấu đầu dòng, khi nó cách dấu xa hơn một dấu cách thường; null là không có dấu như thế.</summary>
    private static double? TextAfterMarker(TextRow line)
    {
        var length = PdfParagraph.MarkerLength(line.Text);
        var at = 0;
        for (var i = 0; length > 0 && i < line.Runs.Count; at += line.Runs[i++].Text.Length)
        {
            if (at >= length)
            {
                return i > 0 && line.Runs[i].Start - line.Runs[i - 1].TextEnd > 0.29 * line.First.Height ? line.Runs[i].Start : null;
            }
        }

        return null;
    }

    public ParagraphSetting SettingOf(PdfTextPlace place, bool trail)
    {
        var block = Find(place);
        var (left, right) = Column(block);
        var lines = block.Lines;
        var leading = lines.Count > 1 ? (lines[0].First.Across - lines[^1].First.Across) / (lines.Count - 1) : LeadingNear(block.Rows, lines[0]);
        return new ParagraphSetting(AlignOf(block), left, right, leading, trail);
    }

    private PdfAlign AlignOf(TextBlock block)
    {
        var lines = block.Lines;
        if (block.Fresh is not null)
        {
            return PdfAlign.Left;
        }

        if (lines.Count > 1)
        {
            var align = PdfParagraph.AlignOf([.. lines.Select(l => (l.First.Start, l.End))], PdfParagraph.MarkerLength(lines[0].Text) > 0);
            return align == PdfAlign.Left && RightEdge(block).Justified ? PdfAlign.Justify : align;
        }

        var line = lines[0];
        return Along(block).Any(r => Math.Abs(r.First.Start - line.First.Start) < 1) ? PdfAlign.Left
            : PdfParagraph.AlignOf((line.First.Start, line.End), Column(block), line.First.Height);
    }

    /// <summary>Các dòng khác cùng hướng chữ.</summary>
    private static List<TextRow> Along(TextBlock block)
    {
        var at = block.Lines[0].First;
        return [.. block.Rows.Where(r => !block.Lines.Contains(r) && Math.Abs(r.First.Direction.X - at.Direction.X) < 0.01 && Math.Abs(r.First.Direction.Y - at.Direction.Y) < 0.01)];
    }

    /// <summary>Hai mép của chỗ được căn chữ: ô bảng, cột chữ, hoặc lề trang.</summary>
    private (double Left, double Right) Column(TextBlock block)
    {
        const double padding = 5.4; // điểm, lề trong ô bảng của Word
        var at = block.Lines[0].First;
        if (block.Frame is { } frame)
        {
            return (Math.Min(frame.Left, at.Start), frame.Right);
        }

        if (block.Cover is { } area)
        {
            var (x1, y1) = PdfiumPageText.FromDisplay(page, size, area.X, area.Y);
            var (x2, y2) = PdfiumPageText.FromDisplay(page, size, area.Right, area.Bottom);
            var (a, b) = (at.Along(x1, y1), at.Along(x2, y2));
            return (Math.Min(a, b) + 2, Math.Max(a, b) - 2);
        }

        var edges = Edges(at);
        var (start, end) = (block.Lines.Min(l => l.First.Start), block.Lines.Max(l => l.End));
        var shapes = Things(at).Where(t => t.Plain && !(Math.Abs(t.From - start) < 4 && Math.Abs(t.To - end) < 4)).ToList(); // mảng tô sáng của chính dòng này không phải ô
        if (Cell(shapes, at, end, edges.Low) is var (cellLeft, cellRight, _))
        {
            return (Math.Min(cellLeft + padding, start), Math.Max(cellRight - padding, end));
        }

        var others = Along(block);
        var gutters = Gutters(block.Rows, block.Lines[0]);
        var inside = others.Where(r => gutters is not var (from, to) || (r.First.Start > from && r.First.Start < to)).ToList();
        var left = PdfParagraph.LeftEdge([.. inside.Select(r => r.First.Start)]) ?? Math.Min(inside.Select(r => r.First.Start).DefaultIfEmpty(start).Min(), edges.Left + 72);
        foreach (var other in others.Where(r => r.End <= start && block.Lines.Any(l => Math.Abs(l.First.Across - r.First.Across) < 0.5 * at.Height)))
        {
            left = Math.Max(left, other.End + at.Height);
        }

        var own = block.Fresh is null ? block.Lines[0] : null;
        var right = Limit(block.Rows, own, at);
        if (left - edges.Left < 0.3 * (edges.Right - edges.Left))
        {
            // Lề phải bằng lề trái, trừ khi có dòng đi xa hơn: như vậy chữ căn giữa mới đúng giữa trang.
            right = Math.Min(right, Math.Max(edges.Right - (left - edges.Left), inside.Select(r => r.End).DefaultIfEmpty(0).Max()));
        }

        return (Math.Min(left, start), Math.Max(right, end));
    }
}
