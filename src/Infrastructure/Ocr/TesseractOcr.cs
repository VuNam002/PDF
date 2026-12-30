using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;
using PdfTricc.Application.Common.Models;
using static PdfTricc.Infrastructure.Ocr.TesseractNative;

namespace PdfTricc.Infrastructure.Ocr;

/// <summary>Nhận dạng chữ bằng Tesseract.</summary>
public sealed class TesseractOcr : IOcrEngine
{
    private const float LeastSure = 30;      
    private const float LeastSureInCell = 8; 
    private const float LeastSureSigns = 60; 

    private const float QuiteSure = 75;
    private const double MostlySure = 0.35;
    private const int FewLetters = 12;
    private const double MuchMore = 1.1; 

    private static readonly double[] Stretches = [1, 1.6, 2]; 

    private readonly ConcurrentDictionary<OcrLanguage, Lazy<byte[]>> _data = new();

    public Task<IReadOnlyList<OcrLine>> ReadAsync(PdfPicture picture, OcrLanguage language, CancellationToken cancellationToken = default, bool spares = false) =>
        Task.Run(() => Read(picture, language, spares, cancellationToken), cancellationToken);

    private IReadOnlyList<OcrLine> Read(PdfPicture picture, OcrLanguage language, bool spares, CancellationToken cancel)
    {
        var dpi = picture.Width * 72 / Math.Max(1, picture.Bounds.Width);
        var red = PagePaper.Red(picture);
        var gray = PagePaper.Whiten(picture, dpi, keepRed: false);
        cancel.ThrowIfCancellationRequested();

        var others = new List<OcrLine>();
        var sureness = new Dictionary<OcrWord, float>(ReferenceEqualityComparer.Instance);

        var api = TessBaseAPICreate();
        try
        {
            var data = _data.GetOrAdd(language, l => new Lazy<byte[]>(() => Load(l))).Value;
            if (TessBaseAPIInit5(api, data, data.Length, Code(language), NeuralNetOnly, IntPtr.Zero, 0, IntPtr.Zero, IntPtr.Zero, 0, 0) != 0)
            {
                throw new InvalidOperationException("Tesseract không đọc được dữ liệu ngôn ngữ.");
            }

            var best = ReadTurned(0);
            if (best.Sure >= FewLetters && best.Sure >= MostlySure * best.All)
            {
                return WithCells(WithScattered(best), best.Turn);
            }

            var upright = best.Sure;
            foreach (var turn in new[] { 1, 3, 2 })
            {
                cancel.ThrowIfCancellationRequested();
                var other = ReadTurned(turn);
                if (other.Sure > best.Sure && other.Sure >= FewLetters && other.Sure > 1.5 * upright)
                {
                    best = other;
                }
            }

            return WithCells(WithScattered(best), best.Turn);
        }
        finally
        {
            TessBaseAPIDelete(api);
        }

        List<OcrLine> WithScattered((List<OcrLine> Lines, int Sure, int All, int Turn) read)
        {
            cancel.ThrowIfCancellationRequested();
            var scattered = ReadTurned(read.Turn, SegmentSparse);
            foreach (var side in new[] { 1, 3 })
            {
                if (scattered.Sure < MostlySure * scattered.All)
                {
                    cancel.ThrowIfCancellationRequested();
                    var turned = ReadTurned((read.Turn + side) % 4, SegmentSparse);
                    scattered = turned.Sure > scattered.Sure ? turned : scattered;
                }
            }

            var (first, second) = scattered.Sure > MuchMore * read.Sure ? (scattered.Lines, read.Lines) : (read.Lines, scattered.Lines);
            others.AddRange(second);
            return Fill(first, second);
        }

        (List<OcrLine> Lines, int Sure, int All, int Turn) ReadTurned(int turn, int mode = SegmentAuto)
        {
            TessBaseAPISetPageSegMode(api, mode);
            var (width, height) = turn % 2 == 0 ? (picture.Width, picture.Height) : (picture.Height, picture.Width);
            TessBaseAPISetImage(api, Turned(gray, picture.Width, picture.Height, turn), width, height, 1, width);
            TessBaseAPISetSourceResolution(api, (int)Math.Clamp(dpi, 70, 1200));
            if (TessBaseAPIRecognize(api, IntPtr.Zero) != 0)
            {
                throw new InvalidOperationException("Tesseract không đọc được ảnh.");
            }

            var (lines, sure, all) = Collect(api, picture, turn, sureness);
            return (lines, sure, all, turn);
        }

        List<OcrLine> WithCells(List<OcrLine> lines, int turn)
        {
            if (turn == 0)
            {
                foreach (var cell in TableCells.Find(gray, picture.Width, picture.Height, dpi))
                {
                    cancel.ThrowIfCancellationRequested();
                    var place = BoundsOf(cell);
                    var inside = lines.SelectMany(l => l.Words).Where(w => Shared(place, w.Bounds) > 0.5).ToHashSet(ReferenceEqualityComparer.Instance);
                    var readings = lines.Select(l => Keep(l, [.. l.Words.Where(inside.Contains)])).OfType<OcrLine>()
                        .Concat(Stretches.SelectMany(stretch => ReadPart(gray, cell, stretch, SegmentBlock))).OrderByDescending(l => l.Words.Sum(Worth)).ToList();

                    var best = new List<OcrLine>();
                    foreach (var line in readings)
                    {
                        Fill(best, [line]);
                    }

                    lines = [.. lines.Select(l => Keep(l, [.. l.Words.Where(w => !inside.Contains(w))])).OfType<OcrLine>(), .. Joined(best)];
                    others.AddRange(readings);
                }

                if (red is { } marks)
                {
                    cancel.ThrowIfCancellationRequested();
                    lines = Fill(lines, ReadPart(PagePaper.Whiten(picture, dpi), marks, 1, SegmentSparse));
                }
            }

            return spares ? [.. lines, .. others.Select(l => l with { IsSpare = true })] : lines;
        }

        double Worth(OcrWord word) => word.Text.Count(char.IsLetterOrDigit) * Math.Max(0, sureness.GetValueOrDefault(word) - 40) / 60;

        PdfRect BoundsOf((int Left, int Top, int Width, int Height) part)
        {
            var (sx, sy) = (picture.Bounds.Width / picture.Width, picture.Bounds.Height / picture.Height);
            return new PdfRect(picture.Bounds.X + part.Left * sx, picture.Bounds.Y + part.Top * sy, part.Width * sx, part.Height * sy);
        }

        List<OcrLine> ReadPart(byte[] from, (int Left, int Top, int Width, int Height) part, double stretch, int mode)
        {
            var width = (int)(part.Width * stretch);
            TessBaseAPISetPageSegMode(api, mode);
            TessBaseAPISetImage(api, Cut(from, picture.Width, part, width), width, part.Height, 1, width);
            TessBaseAPISetSourceResolution(api, (int)Math.Clamp(dpi, 70, 1200));
            return TessBaseAPIRecognize(api, IntPtr.Zero) == 0 ? Collect(api, new PdfPicture(width, part.Height, [], BoundsOf(part)), 0, sureness, mode == SegmentBlock ? LeastSureInCell : LeastSure).Lines : [];
        }
    }

    /// <summary>Thêm vào <paramref name="lines"/> những từ của <paramref name="more"/> nằm ở chỗ chưa có chữ.</summary>
    private static List<OcrLine> Fill(List<OcrLine> lines, List<OcrLine> more)
    {
        var taken = lines.SelectMany(l => l.Words).Select(w => w.Bounds).ToList();
        foreach (var line in more)
        {
            var words = line.Words.Where(w => w.Text.Any(char.IsLetterOrDigit) && !taken.Exists(t => Shared(t, w.Bounds) > 0.2)).ToList();
            if (Keep(line, words) is { } kept)
            {
                lines.Add(kept);
            }
        }

        return lines;
    }

    /// <summary>Nối các mẩu nằm liền nhau trên cùng một dòng, vì từng mẩu có thể lấy từ lượt đọc khác nhau.</summary>
    private static List<OcrLine> Joined(List<OcrLine> lines)
    {
        var result = new List<OcrLine>();
        foreach (var line in lines.OrderBy(l => l.Bounds.X))
        {
            var (first, height) = (line.Words[0].Bounds, line.Words.Max(w => w.Bounds.Height));
            var at = result.FindIndex(l => l.Turn == line.Turn && l.Words[^1].Bounds is var last && first.X - last.Right > -0.3 * height && first.X - last.Right < height
                && Math.Abs(first.Bottom - last.Bottom) < 0.35 * height && Math.Abs(l.To.Y - line.From.Y) < 0.35 * height);
            if (at < 0)
            {
                result.Add(line);
            }
            else
            {
                result[at] = new OcrLine([.. result[at].Words, .. line.Words], result[at].Bounds.Union(line.Bounds), result[at].From, line.To, line.Turn);
            }
        }

        return result;
    }

    private static OcrLine? Keep(OcrLine line, List<OcrWord> words) =>
        words.Count == 0 ? null : line with { Words = words, Bounds = words.Select(w => w.Bounds).Aggregate((a, b) => a.Union(b)) };

    /// <summary>Cắt một phần ảnh, kéo giãn ngang tới bề rộng <paramref name="wide"/>.</summary>
    private static byte[] Cut(byte[] gray, int width, (int Left, int Top, int Width, int Height) part, int wide)
    {
        var result = new byte[wide * part.Height];
        for (var y = 0; y < part.Height; y++)
        {
            for (var x = 0; x < wide; x++)
            {
                var at = Math.Clamp((x + 0.5) * part.Width / wide - 0.5, 0, part.Width - 1);
                var (left, start) = ((int)at, (part.Top + y) * width + part.Left);
                result[y * wide + x] = (byte)(gray[start + left] + (gray[start + Math.Min(left + 1, part.Width - 1)] - gray[start + left]) * (at - left) + 0.5);
            }
        }

        return result;
    }

    /// <summary>Phần chung của hai khung, tính theo khung nhỏ hơn.</summary>
    private static double Shared(PdfRect a, PdfRect b)
    {
        var (width, height) = (Math.Min(a.Right, b.Right) - Math.Max(a.X, b.X), Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Y, b.Y));
        return width <= 0 || height <= 0 ? 0 : width * height / Math.Max(0.01, Math.Min(a.Width * a.Height, b.Width * b.Height));
    }

    /// <summary>Xoay ảnh theo chiều kim đồng hồ <paramref name="turn"/> góc vuông.</summary>
    private static byte[] Turned(byte[] gray, int width, int height, int turn)
    {
        if (turn == 0)
        {
            return gray;
        }

        var result = new byte[gray.Length];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                result[turn switch
                {
                    1 => x * height + height - 1 - y,
                    2 => (height - 1 - y) * width + width - 1 - x,
                    _ => (width - 1 - x) * height + y,
                }] = gray[y * width + x];
            }
        }

        return result;
    }

    /// <returns>Các dòng, số ký tự đọc chắc chắn, và số ký tự của mọi từ kể cả từ bị bỏ.</returns>
    private static (List<OcrLine> Lines, int Sure, int All) Collect(IntPtr api, PdfPicture picture, int turn, Dictionary<OcrWord, float> sureness, float least = LeastSure)
    {
        var lines = new List<OcrLine>();
        var (letters, all) = (0, 0);
        var iterator = TessBaseAPIGetIterator(api);
        if (iterator == IntPtr.Zero)
        {
            return (lines, 0, 0); // trang không có chữ
        }

        try
        {
            var page = TessResultIteratorGetPageIterator(iterator); // cùng một đối tượng, không phải xoá riêng
            var (sx, sy) = (picture.Bounds.Width / picture.Width, picture.Bounds.Height / picture.Height);

            // Từ ảnh đã xoay về trang.
            (double X, double Y) Point(int x, int y)
            {
                var (left, top) = turn switch
                {
                    1 => (y, picture.Height - x),
                    2 => (picture.Width - x, picture.Height - y),
                    3 => (picture.Width - y, x),
                    _ => (x, y),
                };
                return (picture.Bounds.X + left * sx, picture.Bounds.Y + top * sy);
            }

            PdfRect Box(int level)
            {
                if (TessPageIteratorBoundingBox(page, level, out var left, out var top, out var right, out var bottom) == 0)
                {
                    return default;
                }

                var (a, b) = (Point(left, top), Point(right, bottom));
                return new PdfRect(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
            }

            var words = new List<OcrWord>();
            do
            {
                if (TessPageIteratorIsAtBeginningOf(page, LevelLine) != 0)
                {
                    words = [];
                    var bounds = Box(LevelLine);
                    if (TessPageIteratorBaseline(page, LevelLine, out var x1, out var y1, out var x2, out var y2) != 0 && (x1, y1) != (x2, y2))
                    {
                        // Tesseract tự đọc được một phần chữ chạy dọc: hướng dòng lấy theo đường chân chữ.
                        var along = Math.Abs(x2 - x1) >= Math.Abs(y2 - y1) ? (x2 > x1 ? 0 : 2) : (y2 > y1 ? 3 : 1);
                        lines.Add(new OcrLine(words, bounds, Point(x1, y1), Point(x2, y2), (turn + along) % 4));
                    }
                }

                var text = Text(iterator).Normalize(NormalizationForm.FormC).Trim();
                var sure = TessResultIteratorConfidence(iterator, LevelWord);
                all += text.Length;
                letters += sure >= QuiteSure && text.Count(char.IsLetterOrDigit) >= 2 ? text.Length : 0;
                if (text.Length > 0 && sure >= (text.Any(char.IsLetterOrDigit) ? least : LeastSureSigns) && Box(LevelWord) is { Width: > 0, Height: > 0 } box)
                {
                    var word = new OcrWord(text, box);
                    words.Add(word);
                    sureness[word] = sure;
                }
            }
            while (TessResultIteratorNext(iterator, LevelWord) != 0);
        }
        finally
        {
            TessResultIteratorDelete(iterator);
        }

        lines.RemoveAll(l => l.Words.Count == 0);
        return (lines, letters, all);
    }

    private static string Text(IntPtr iterator)
    {
        var text = TessResultIteratorGetUTF8Text(iterator, LevelWord);
        if (text == IntPtr.Zero)
        {
            return string.Empty;
        }

        try
        {
            return Marshal.PtrToStringUTF8(text) ?? string.Empty;
        }
        finally
        {
            TessDeleteText(text);
        }
    }

    private static string Code(OcrLanguage language) => language == OcrLanguage.English ? "eng" : "vie";

    private static byte[] Load(OcrLanguage language) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "tessdata", $"{Code(language)}.traineddata"));
}
