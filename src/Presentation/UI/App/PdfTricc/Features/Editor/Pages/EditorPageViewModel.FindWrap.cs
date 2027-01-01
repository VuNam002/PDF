using PdfTricc.Application.Common.Interfaces;
using PdfTricc.Application.Common.Models;

namespace PdfTricc.Features.Editor.Pages;

/// <summary>Thay đoạn chữ nằm trên nhiều dòng: chữ mới rải vào đúng các dòng cũ, dòng không dùng tới thì để trống.</summary>
public sealed partial class EditorPageViewModel
{
    /// <summary>Chia chữ mới cho từng dòng theo sức chứa của dòng đó.</summary>
    /// <param name="sizes">Số ký tự của phần chữ cũ ở từng dòng.</param>
    private static string[] Spread(string by, IReadOnlyList<int> sizes)
    {
        var words = by.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var (parts, next) = (new string[sizes.Count], 0);
        var rate = Math.Max(1, by.Length / (double)Math.Max(1, sizes.Sum())); // chữ mới dài hơn thì các dòng cùng chật thêm như nhau
        for (var i = 0; i < parts.Length; i++)
        {
            var line = string.Empty;
            while (next < words.Length && (i == parts.Length - 1 || line.Length + 1 + words[next].Length <= sizes[i] * rate * 1.1 + 1))
            {
                line = line.Length == 0 ? words[next] : $"{line} {words[next]}";
                next++;
            }

            parts[i] = line;
        }

        return parts;
    }

    /// <summary>Đổi các chỗ khớp trong chữ thật ra nội dung mới của từng dòng.</summary>
    /// <returns>Missed: số đoạn xuống dòng không ghép lại được nên để nguyên.</returns>
    private static async Task<(Dictionary<(int Page, int Line), string> Lines, int Missed)> RewordAsync(IPdfDocument document, IReadOnlyList<PdfTextMatch> matches, PdfFind find, string by)
    {
        var (edits, missed) = (new List<(int Page, PdfTextLine Line, int At, int Length, string Text)>(), 0);
        foreach (var page in matches.GroupBy(m => m.Page))
        {
            var lines = (await document.ReadTextAsync(page.Key)).Lines;
            foreach (var match in page)
            {
                if (!match.IsWrapped)
                {
                    if (lines.FirstOrDefault(l => l.Id == match.LineId) is { } line)
                    {
                        edits.Add((page.Key, line, match.Start, find.Length, by));
                    }

                    continue;
                }

                var rows = match.Parts.Select(p => lines.FirstOrDefault(l => l.Contains(p.X + p.Width / 2, p.Y + p.Height / 2))).ToList();
                if (rows.Contains(null) || Pieces(rows!, find) is not { } pieces)
                {
                    missed++;
                    continue;
                }

                var chunks = Spread(by, [.. pieces.Select(p => p.Length)]);
                edits.AddRange(pieces.Select((p, i) => (page.Key, rows[i]!, p.At, p.Length, chunks[i])));
            }
        }

        var texts = edits.GroupBy(e => (e.Page, e.Line.Id)).ToDictionary(g => g.Key, g =>
        {
            var text = g.First().Line.Text;
            foreach (var edit in g.OrderByDescending(e => e.At))
            {
                text = text[..edit.At] + edit.Text + text[(edit.At + edit.Length)..];
            }

            return g.Any(e => e.Text.Length == 0) ? text.Trim() : text;
        });
        return (texts, missed);
    }

    // Dòng đầu kết thúc bằng mấy từ đầu của đoạn cần tìm, các dòng giữa trọn dòng, dòng cuối bắt đầu bằng phần còn lại.
    private static List<(int At, int Length)>? Pieces(IReadOnlyList<PdfTextLine> rows, PdfFind find)
    {
        var words = find.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var (pieces, from) = (new List<(int At, int Length)>(), 0);
        for (var i = 0; i < rows.Count; i++)
        {
            var (text, last, found) = (rows[i].Text, i == rows.Count - 1, false);
            for (var count = words.Length - from - (rows.Count - 1 - i); count > 0 && !found; count--)
            {
                var part = find with { Text = string.Join(' ', words.Skip(from).Take(count)) };
                var spots = part.In(text).Where(at => last ? from + count == words.Length && text[..at].Trim().Length == 0 : at + part.Length == text.TrimEnd().Length).ToList();
                if (spots.Count > 0)
                {
                    pieces.Add((spots[0], part.Length));
                    (from, found) = (from + count, true);
                }
            }

            if (!found)
            {
                return null;
            }
        }

        return from == words.Length ? pieces : null;
    }
}
