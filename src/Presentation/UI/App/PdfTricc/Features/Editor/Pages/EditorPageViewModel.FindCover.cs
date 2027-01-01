using System.Text.Json;
using System.Text.Json.Nodes;
using PdfTricc.Application.Common.Interfaces;
using PdfTricc.Application.Common.Models;

namespace PdfTricc.Features.Editor.Pages;

/// <summary>Thay chữ nằm trong ảnh: che chữ cũ rồi gõ chữ mới đúng chỗ. Chỗ của chữ lấy từ lớp chữ ẩn có sẵn trong file, không nhận dạng lại ảnh.</summary>
public sealed partial class EditorPageViewModel
{
    private const int CoverBatch = 20; // mỗi chỗ giữ một mảnh hình để so nét chữ; làm từng nhóm kẻo đầy bộ nhớ

    private (string Find, Dictionary<(string, Face), Typed?> Typed) _typedFor = (string.Empty, []); // thay lần lượt từng chỗ thì chỉ phải gõ thử một lần

    /// <summary>Các miếng che kèm số thứ tự các chỗ khớp nó thay; chỗ nào không rõ chữ cũ nằm tới đâu, dù chỉ một dòng, thì bỏ cả chỗ đó.</summary>
    private async Task<IReadOnlyList<(IReadOnlyList<int> Matches, PdfCover Cover)>> PlanHiddenCoversAsync(IPdfDocument document, IReadOnlyList<PdfTextMatch> matches, PdfFind find, string by, Action<int>? progress, CancellationToken cancel)
    {
        using var options = JsonDocument.Parse(new JsonObject { ["find"] = find.Text.Trim() }.ToJsonString());
        _typedFor = _typedFor.Find == find.Text ? _typedFor : (find.Text, []);
        var (plan, texts) = (new List<(IReadOnlyList<int> Matches, PdfCover Cover)>(), new Dictionary<int, PdfPageText>());
        for (int from = 0, to; from < matches.Count; from = to)
        {
            for (to = Math.Min(matches.Count, from + CoverBatch); to < matches.Count && to < from + 3 * CoverBatch && matches[to].Page == matches[to - 1].Page; to++)
            {
                // Các chỗ trên cùng một dòng phải tính chung, nên không cắt giữa trang, trừ trang có quá nhiều chỗ.
            }

            var (spots, owners) = (new List<Spot>(), new List<int>());
            for (var i = from; i < to; i++)
            {
                cancel.ThrowIfCancellationRequested();
                var page = matches[i].Page;
                var text = texts.TryGetValue(page, out var known) ? known : texts[page] = await document.ReadTextAsync(page);
                var found = HiddenSpots(matches[i], text, find, by, document.Pages[page].Width, i);
                spots.AddRange(found);
                owners.AddRange(found.Select(_ => i));
            }

            foreach (var line in Enumerable.Range(0, spots.Count).GroupBy(i => (spots[i].Page, spots[i].Tail!.Value.Line)).ToList())
            {
                var isAlone = line.Count() == 1 && spots[line.First()].Tail!.Value.Share == 0; // cuối dòng thì không có gì phải dời
                foreach (var i in line)
                {
                    spots[i] = isAlone ? spots[i] with { Tail = null } : spots[i] with { Centered = false, Tail = spots[i].Tail!.Value with { Share = line.Count() } };
                }
            }

            var laid = await LayCoversAsync(document, spots, by, options.RootElement, null, cancel, _typedFor.Typed);

            // Trong dòng có chỗ phải dời mà chỗ khác lại quá mờ để đo thì không biết dời từ đâu: bỏ chỗ mờ đó.
            var moving = laid.Where(l => l?.Spot.Tail is not null).Select(l => (l!.Spot.Page, l.Spot.Tail!.Value.Line)).ToHashSet();
            var unsure = owners.Where((_, i) => laid[i] is null || (laid[i]!.Spot.Tail is null && spots[i].Tail is { } tail && moving.Contains((spots[i].Page, tail.Line)))).ToHashSet();
            var sure = owners.Zip(laid).Where(p => !unsure.Contains(p.First)).Select(p => (Match: p.First, Laid: p.Second!)).ToList();
            plan.AddRange(sure.Where(s => s.Laid.Spot.Tail is null).Select(s => ((IReadOnlyList<int>)[s.Match], s.Laid.Cover)));
            foreach (var line in sure.Where(s => s.Laid.Spot.Tail is not null).GroupBy(s => (s.Laid.Spot.Page, s.Laid.Spot.Tail!.Value.Line, s.Laid.Spot.Tail!.Value.End)))
            {
                var parts = line.OrderBy(s => s.Laid.Spot.Box.X).ToList();
                plan.Add(([.. parts.Select(s => s.Match)], await Task.Run(() => MoveLine([.. parts.Select(s => s.Laid)]), cancel)));
            }

            progress?.Invoke(to);
        }

        return plan;
    }

    /// <summary>Máy đọc có khi tách một dòng thành vài mảnh đứng sát nhau: gộp lại, từ trái sang phải.</summary>
    private static List<PdfTextLine> WholeRow(PdfTextLine line, IReadOnlyList<PdfTextLine> all)
    {
        var beside = all.Where(l => l != line && l.Turn == 0 && Math.Abs(l.Y + l.Height / 2 - line.Y - line.Height / 2) < 0.4 * line.Height).ToList();
        bool Touches(PdfTextLine left, PdfTextLine right) => right.X > left.X && right.X - left.X - left.Width is var gap && gap > -0.6 * line.Height && gap < 0.5 * line.Height;
        var row = new List<PdfTextLine> { line };
        while (beside.Find(l => !row.Contains(l) && Touches(row[^1], l)) is { } next)
        {
            row.Add(next);
        }

        while (beside.Find(l => !row.Contains(l) && Touches(l, row[0])) is { } previous)
        {
            row.Insert(0, previous);
        }

        return row;
    }

    /// <summary>Chỗ của một chữ tìm thấy trong lớp chữ ẩn, mỗi dòng một chỗ; rỗng là chữ chạy dọc hoặc không thấy lại được.</summary>
    private static IReadOnlyList<Spot> HiddenSpots(PdfTextMatch match, PdfPageText text, PdfFind find, string by, double pageWidth, int group)
    {
        var rows = match.IsWrapped ? match.Parts.Select(p => text.Hidden.FirstOrDefault(l => l.Contains(p.X + p.Width / 2, p.Y + p.Height / 2))).ToList() : [text.Hidden.FirstOrDefault(l => l.Id == match.LineId)];
        if (rows.Exists(r => r is null || r.Turn != 0))
        {
            return [];
        }

        var lines = rows.Select(r => r!).ToList();
        if ((match.IsWrapped ? Pieces(lines, find) : [(match.Start, match.Length)]) is not { } pieces)
        {
            return [];
        }

        var (chunks, all) = (match.IsWrapped ? Spread(by, [.. pieces.Select(p => p.Length)]) : [by], text.Hidden.Concat(text.Lines).ToList());
        return [.. lines.Select((line, i) =>
        {
            var (start, end) = (pieces[i].At, pieces[i].At + pieces[i].Length);
            if (match.IsWrapped)
            {
                // Khung ở mỗi dòng tính cả từ, nên chữ cũng phải lấy trọn từ.
                while (start > 0 && !char.IsWhiteSpace(line.Text[start - 1]))
                {
                    start--;
                }

                while (end < line.Text.Length && !char.IsWhiteSpace(line.Text[end]))
                {
                    end++;
                }
            }

            var (part, middle) = (match.Parts[i], line.Y + line.Height / 2);
            var row = WholeRow(line, all);
            if (row.SkipWhile(l => l != line).Skip(1).FirstOrDefault() is { } next && next.X < part.Right && next.X > part.X + 0.5 * part.Width)
            {
                part = part with { Width = next.X - part.X }; // khung chữ cuối lấn sang mảnh kế bên
            }

            var rowEnd = row.Max(l => l.X + l.Width);
            var hasTail = line.Text[end..].Trim().Length > 0 || row[^1] != line;
            var beside = all.Where(l => !row.Contains(l) && l.X >= part.Right && l.Y < middle && l.Y + l.Height > middle).Select(l => l.X - 2);
            var limit = beside.Append(pageWidth - 14).Min();
            var isWhole = line.Text[..start].Trim().Length == 0 && line.Text[end..].Trim().Length == 0;
            var centered = isWhole && all.Exists(l => l != line && Math.Abs(l.Y - line.Y) < 10 * line.Height && Math.Abs(l.X + l.Width / 2 - line.X - line.Width / 2) < 0.5 * line.Height && Math.Abs(l.X - line.X) > line.Height);
            var spot = new Spot(match.Page, new PdfRect(part.X, line.Y, part.Width, line.Height), limit - part.X, line.Text[start..end], pieces[i].At - start, pieces[i].Length, true, line.Text, centered)
            {
                Tail = (row[0].Id, rowEnd, Math.Max(rowEnd, limit - 0.4 * line.Height), hasTail ? 1 : 0),
            };
            return match.IsWrapped ? spot with { Old = line.Text.Substring(pieces[i].At, pieces[i].Length), New = chunks[i], Group = group } : spot;
        })];
    }
}
