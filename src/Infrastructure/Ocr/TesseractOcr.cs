using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;
using PdfTricc.Application.Common.Models;
using static PdfTricc.Infrastructure.Ocr.TesseractNative;

namespace PdfTricc.Infrastructure.Ocr;

/// <summary>Nhận dạng chữ bằng Tesseract.</summary>
public sealed class TesseractOcr : IOcrEngine
{
    private const float LeastSure = 30;      // dưới mức này là vết bẩn, hoa văn chứ không phải chữ
    private const float LeastSureSigns = 60; // chỉ có dấu, không có chữ hay số

    // Trang đứng đúng chiều thì phần lớn chữ được đọc chắc chắn; nằm ngang hay lộn ngược thì ra chữ vô nghĩa với độ chắc thấp.
    private const float QuiteSure = 75;
    private const double MostlySure = 0.35;
    private const int FewLetters = 12;
    private const double MuchMore = 1.1; // lượt tìm chữ rải rác đọc được nhiều hơn hẳn: trang là bảng hoặc bản vẽ

    private readonly ConcurrentDictionary<OcrLanguage, Lazy<byte[]>> _data = new();

    public Task<IReadOnlyList<OcrLine>> ReadAsync(PdfPicture picture, OcrLanguage language, CancellationToken cancellationToken = default) =>
        Task.Run(() => Read(picture, language, cancellationToken), cancellationToken);

    private IReadOnlyList<OcrLine> Read(PdfPicture picture, OcrLanguage language, CancellationToken cancel)
    {
        var dpi = picture.Width * 72 / Math.Max(1, picture.Bounds.Width);
        var gray = PagePaper.Whiten(picture, dpi);
        cancel.ThrowIfCancellationRequested();

        // Mỗi lần đọc một bộ máy riêng, không dùng chung giữa các luồng. Dữ liệu nhỏ nên dựng lại không đáng kể.
        var api = TessBaseAPICreate();
        try
        {
            // Đưa dữ liệu qua bộ nhớ: Tesseract không mở được file trong thư mục có dấu tiếng Việt.
            var data = _data.GetOrAdd(language, l => new Lazy<byte[]>(() => Load(l))).Value;
            if (TessBaseAPIInit5(api, data, data.Length, Code(language), NeuralNetOnly, IntPtr.Zero, 0, IntPtr.Zero, IntPtr.Zero, 0, 0) != 0)
            {
                throw new InvalidOperationException("Tesseract không đọc được dữ liệu ngôn ngữ.");
            }

            var best = ReadTurned(0);
            if (best.Sure >= FewLetters && best.Sure >= MostlySure * best.All)
            {
                return WithScattered(best);
            }

            // Có thể trang nằm ngang hoặc lộn ngược: thử các hướng còn lại, chỉ đổi khi đọc được rõ ràng hơn hẳn.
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

            return WithScattered(best);
        }
        finally
        {
            TessBaseAPIDelete(api);
        }

        // Cách đọc thường coi bảng kẻ, bản vẽ là tranh nên bỏ sót chữ trong khung tên, trong bảng: đọc thêm một lượt tìm chữ rải rác.
        IReadOnlyList<OcrLine> WithScattered((List<OcrLine> Lines, int Sure, int All, int Turn) read)
        {
            cancel.ThrowIfCancellationRequested();
            var scattered = ReadTurned(read.Turn, SegmentSparse);
            foreach (var side in new[] { 1, 3 })
            {
                // Bản vẽ dày nét có khi làm Tesseract tưởng cả trang là chữ chạy dọc: xoay ảnh đi thì lại đọc được.
                if (scattered.Sure < MostlySure * scattered.All)
                {
                    cancel.ThrowIfCancellationRequested();
                    var turned = ReadTurned((read.Turn + side) % 4, SegmentSparse);
                    scattered = turned.Sure > scattered.Sure ? turned : scattered;
                }
            }

            return scattered.Sure > MuchMore * read.Sure ? Fill(scattered.Lines, read.Lines) : Fill(read.Lines, scattered.Lines);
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

            var (lines, sure, all) = Collect(api, picture, turn);
            return (lines, sure, all, turn);
        }
    }

    /// <summary>Thêm vào <paramref name="lines"/> những từ của <paramref name="more"/> nằm ở chỗ chưa có chữ.</summary>
    private static List<OcrLine> Fill(List<OcrLine> lines, List<OcrLine> more)
    {
        var taken = lines.SelectMany(l => l.Words).Select(w => w.Bounds).ToList();
        foreach (var line in more)
        {
            var words = line.Words.Where(w => w.Text.Any(char.IsLetterOrDigit) && !taken.Exists(t => Shared(t, w.Bounds) > 0.2)).ToList();
            if (words.Count > 0)
            {
                lines.Add(line with { Words = words, Bounds = words.Select(w => w.Bounds).Aggregate((a, b) => a.Union(b)) });
            }
        }

        return lines;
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
    private static (List<OcrLine> Lines, int Sure, int All) Collect(IntPtr api, PdfPicture picture, int turn)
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
                if (text.Length > 0 && sure >= (text.Any(char.IsLetterOrDigit) ? LeastSure : LeastSureSigns) && Box(LevelWord) is { Width: > 0, Height: > 0 } box)
                {
                    words.Add(new OcrWord(text, box));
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
