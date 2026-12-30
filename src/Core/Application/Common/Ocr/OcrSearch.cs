namespace PdfTricc.Application.Common.Ocr;

/// <summary>Tìm chữ trong kết quả nhận dạng, kể cả ở các lượt đọc phụ và đoạn chữ nằm trên nhiều dòng.</summary>
public static class OcrSearch
{
    /// <summary>Một chỗ khớp.</summary>
    /// <param name="Order">Dòng thứ mấy của trang.</param>
    /// <param name="Line">Dòng chứa nó; có thể ghép từ nhiều lượt đọc, nhiều dòng.</param>
    /// <param name="Length">Số ký tự trên trang, có thể khác chữ cần tìm vài dấu cách.</param>
    /// <param name="Parts">Khung ở từng dòng; đoạn chữ xuống dòng thì có nhiều khung.</param>
    public sealed record Hit(int Order, OcrLine Line, int At, int Length, IReadOnlyList<PdfRect> Parts)
    {
        public PdfRect Box => Parts.Aggregate((a, b) => a.Union(b));

        public bool IsWrapped => Parts.Count > 1;
    }

    /// <summary>Một chỗ trên trang chỉ tính một lần: ưu tiên dòng khớp hẳn, rồi khác dấu cách, rồi gần đúng, rồi ghép từ nhiều lượt đọc, nhiều dòng.</summary>
    public static IReadOnlyList<Hit> Find(IReadOnlyList<OcrLine> lines, PdfFind find)
    {
        var hits = new List<Hit>();
        foreach (var search in new Func<string, IEnumerable<(int At, int Length)>>[] { t => find.In(t).Select(at => (at, find.Length)), find.InLoose, find.InScan })
        {
            foreach (var spare in new[] { false, true })
            {
                for (var i = 0; i < lines.Count; i++)
                {
                    if (lines[i].IsSpare == spare)
                    {
                        foreach (var (at, length) in search(lines[i].Text))
                        {
                            Add(new Hit(i, lines[i], at, length, [lines[i].PartOf(at, length)]));
                        }
                    }
                }
            }
        }

        foreach (var hit in Pieced(lines, find, find.AllowedSlip))
        {
            Add(hit);
        }

        return [.. hits.OrderBy(h => h.Order).ThenBy(h => h.At)];

        void Add(Hit hit)
        {
            if (!hits.Exists(h => h.Parts.Any(a => hit.Parts.Any(b => IsSame(a, b)))))
            {
                hits.Add(hit);
            }
        }
    }

    /// <summary>Chỉ các chỗ khớp hẳn mà nằm trên nhiều dòng; dùng cho chữ thật, không phải chữ đọc từ ảnh.</summary>
    public static IEnumerable<Hit> Wrapped(IReadOnlyList<OcrLine> lines, PdfFind find) => Pieced(lines, find, 0).Where(h => h.IsWrapped);

    /// <summary>Hai khung là cùng một chỗ trên trang.</summary>
    public static bool IsSame(PdfRect a, PdfRect b) =>
        Math.Min(a.Right, b.Right) - Math.Max(a.X, b.X) > 0.3 * Math.Min(a.Width, b.Width)
        && Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Y, b.Y) > 0.3 * Math.Min(a.Height, b.Height);

    // Mỗi lượt đọc hỏng một từ khác nhau: lấy từng từ ở lượt đọc đúng nó, miễn là các từ nối tiếp nhau trên trang.
    private static IEnumerable<Hit> Pieced(IReadOnlyList<OcrLine> lines, PdfFind find, double allowed)
    {
        var wanted = find.Text.Normalize(System.Text.NormalizationForm.FormC).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (wanted.Length < 2)
        {
            return [];
        }

        var words = lines.SelectMany((line, i) => line.Turn == 0 ? line.Words.Select(w => (Line: i, Word: w)) : []).ToList();
        var page = lines.Where(l => l.Turn == 0 && !l.IsSpare).SelectMany(l => l.Words).Select(w => w.Bounds).ToList();
        var paths = new List<Path>();
        for (var step = 0; step < wanted.Length && (step == 0 || paths.Count > 0); step++)
        {
            var next = new List<Path>();
            foreach (var (line, word) in words)
            {
                if (find.SlipOf(wanted[step], word.Text, mayStart: step == 0, mayEnd: step == wanted.Length - 1) is not var (slip, at, length) || slip > allowed)
                {
                    continue;
                }

                if (step == 0)
                {
                    next.Add(new Path(null, line, word, at, length, slip, false));
                    continue;
                }

                var before = paths.Where(p => IsNext(p.Word.Bounds, word.Bounds)).MinBy(p => p.Slip);
                var wraps = before is null;
                before ??= paths.Where(p => slip + p.Slip <= allowed && IsBelow(page, p.Word.Bounds, word.Bounds)).MinBy(p => p.Slip);
                if (before is not null && slip + before.Slip <= allowed)
                {
                    next.Add(new Path(before, line, word, at, length, slip + before.Slip, wraps));
                }
            }

            paths = next;
        }

        return paths.OrderBy(p => p.Slip).Select(path =>
        {
            var (found, parts, first) = (new List<OcrWord>(), new List<PdfRect>(), path);
            var ended = true;
            for (var step = path; step is not null; step = step.Before)
            {
                found.Insert(0, step.Word);
                if (ended)
                {
                    parts.Insert(0, step.Word.Bounds);
                }
                else
                {
                    parts[0] = parts[0].Union(step.Word.Bounds);
                }

                (ended, first) = (step.Wraps, step);
            }

            var line = new OcrLine(found, parts.Aggregate((a, b) => a.Union(b)), lines[first.Line].From, lines[first.Line].To) { IsSpare = true };
            var length = line.Text.Length - first.At - (path.Word.Text.Length - path.At - path.Length);
            return new Hit(first.Line, line, first.At, length, parts);
        });
    }

    private static bool IsNext(PdfRect left, PdfRect right)
    {
        var height = Math.Max(left.Height, right.Height);
        return IsBeside(left, right, 1.2) && Math.Abs(Middle(left) - Middle(right)) < 0.4 * height;
    }

    // Từ cuối dòng trên và từ đầu dòng ngay dưới, hai dòng thuộc cùng một khối chữ (thẳng lề hoặc căn giữa).
    private static bool IsBelow(List<PdfRect> page, PdfRect last, PdfRect first)
    {
        var (height, down) = (Math.Max(last.Height, first.Height), Middle(first) - Middle(last));
        if (down < 0.7 * height || down > 2.8 * height || Math.Min(last.Height, first.Height) < 0.5 * height)
        {
            return false;
        }

        var (above, below) = (RowOf(page, last), RowOf(page, first));
        return above.Right - last.Right < 0.5 * last.Height && (first.X - below.X < 0.5 * first.Height || Math.Abs(first.X - above.X) < height) // vết bẩn, hình vẽ dính trước đầu dòng thì so với lề dòng trên
            && Shares(above, below)
            && !page.Exists(w => Middle(w) > Middle(last) + 0.5 * height && Middle(w) < Middle(first) - 0.5 * height && w.Height > 0.5 * height && Shares(w, below));

        static bool Shares(PdfRect a, PdfRect b) => Math.Min(a.Right, b.Right) - Math.Max(a.X, b.X) > 0.3 * Math.Min(a.Width, b.Width);
    }

    /// <summary>Cả đoạn chữ liền nhau trên dòng có từ này; cột bên cạnh cách xa nên không tính.</summary>
    private static PdfRect RowOf(List<PdfRect> page, PdfRect word)
    {
        var (row, rest) = (word, page.Where(w => Math.Abs(Middle(w) - Middle(word)) < 0.5 * Math.Max(w.Height, word.Height)).ToList());
        while (rest.FindIndex(w => IsBeside(row, w, 1.5) || IsBeside(w, row, 1.5)) is >= 0 and var i)
        {
            row = row.Union(rest[i]);
            rest.RemoveAt(i);
        }

        return row;
    }

    private static bool IsBeside(PdfRect left, PdfRect right, double most)
    {
        var (gap, height) = (right.X - left.Right, Math.Max(left.Height, right.Height));
        return gap > -0.3 * height && gap < most * height;
    }

    private static double Middle(PdfRect box) => box.Y + box.Height / 2;

    private sealed record Path(Path? Before, int Line, OcrWord Word, int At, int Length, double Slip, bool Wraps);
}
