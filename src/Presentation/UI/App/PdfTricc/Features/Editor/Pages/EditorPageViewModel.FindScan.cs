using PdfTricc.Application.Common.Interfaces;
using PdfTricc.Application.Common.Models;
using PdfTricc.Application.Common.Ocr;

namespace PdfTricc.Features.Editor.Pages;

/// <summary>Tìm cả trong trang scan: đọc chữ trong ảnh ngầm khi đang tìm, chỉ giữ trong bộ nhớ, file không đổi.</summary>
public sealed partial class EditorPageViewModel
{
    private const int ScanBatch = 8; // đọc xong từng ấy trang thì thêm kết quả một lần

    private CancellationTokenSource? _scanning;
    private ScanPages? _scans;
    private bool _showFound; // vừa gõ chữ cần tìm, chưa nhảy tới chỗ nào

    [ObservableProperty]
    private string _scanStatus = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FindStatus))]
    [NotifyPropertyChangedFor(nameof(CanReplaceAll))]
    private bool _isReadingScans;

    // Sửa chữ, che, hoàn tác thì ảnh vẫn vậy nên giữ các trang đã đọc, chỉ xem lại có trang nào chưa đọc.
    private ScanPages ScansOf(IPdfDocument document)
    {
        if (_scans is null || !ReferenceEquals(_scans.Document, document))
        {
            _scanning?.Cancel();
            _scans = new ScanPages(document);
        }

        if (_scans.Version != ContentVersion)
        {
            _scanning?.Cancel();
            (_scans.Version, _scans.IsStarted) = (ContentVersion, false);
        }

        return _scans;
    }

    private async Task ReadScansAsync(IPdfDocument document, ScanPages scans)
    {
        scans.IsStarted = true;
        var stop = _scanning = new CancellationTokenSource();
        try
        {
            var count = document.Pages.Count;
            var pages = new List<int>();
            for (var i = 0; i < count; i++)
            {
                var page = (CurrentPage + i) % count; // trang đang xem trước
                if (scans.LinesOf(page) is null && await document.ReadTextAsync(page) is { IsHiddenThorough: false } text && IsScan(text))
                {
                    pages.Add(page);
                    ScanStatus = "Đang đọc chữ trong ảnh scan…";
                    IsReadingScans = true;
                }

                stop.Token.ThrowIfCancellationRequested();
            }

            var done = 0;
            foreach (var batch in pages.Chunk(ScanBatch))
            {
                ScanStatus = $"Đang đọc chữ trong ảnh scan {done}/{pages.Count} trang…";
                IsReadingScans = true;
                var read = await OcrPages.ReadAsync(document, batch, ocr, OcrLanguage.Vietnamese, null, stop.Token);
                stop.Token.ThrowIfCancellationRequested();
                scans.Keep(read);
                done += batch.Length;
                IsReadingScans = done < pages.Count;
                await FindAsync(show: false);
            }
        }
        catch (Exception ex)
        {
            if (ex is not (OperationCanceledException or ObjectDisposedException))
            {
                Log.Error(ex, "Không đọc được chữ trong trang scan khi tìm"); // hỏng thật thì đừng thử mãi
            }
            else if (ReferenceEquals(_scanning, stop))
            {
                scans.IsStarted = false; // lần tìm sau đọc tiếp các trang còn lại
            }
        }
        finally
        {
            if (ReferenceEquals(_scanning, stop))
            {
                IsReadingScans = false;
            }
        }
    }

    private sealed class ScanPages(IPdfDocument document)
    {
        public IPdfDocument Document => document;

        public int Version { get; set; } = -1;

        public bool IsStarted { get; set; }

        private readonly Dictionary<(int Id, PdfPageSize Size), IReadOnlyList<OcrLine>> _lines = [];

        public IReadOnlyList<OcrLine>? LinesOf(int page) => page < document.Pages.Count ? _lines.GetValueOrDefault((document.PageIds[page], document.Pages[page])) : null;

        public void Keep(IReadOnlyList<(int Page, IReadOnlyList<OcrLine> Lines)> read)
        {
            foreach (var (page, lines) in read)
            {
                _lines[(document.PageIds[page], document.Pages[page])] = lines;
            }
        }

        /// <summary>Thêm các chỗ khớp trong ảnh. Lớp chữ ẩn sẵn có trong file hay có khung lệch, nên trùng chỗ thì lấy chỗ đọc từ ảnh.</summary>
        public List<PdfTextMatch> Add(int page, PdfFind find, IReadOnlyList<PdfTextMatch> real)
        {
            var seen = (LinesOf(page) ?? [])
                .SelectMany((line, i) => find.In(line.Text).Select(at => new PdfTextMatch(page, 2 * PdfPageText.FirstHidden + i, at, find.Length, line.PartOf(at, find.Length))))
                .Where(m => !real.Any(r => !r.IsHidden && Overlaps(r.Bounds, m.Bounds))).ToList();
            return [.. real.Where(r => !r.IsHidden || !seen.Exists(m => Overlaps(r.Bounds, m.Bounds))), .. seen];
        }

        public static bool Overlaps(PdfRect a, PdfRect b) =>
            Math.Min(a.Right, b.Right) - Math.Max(a.X, b.X) > 0.3 * Math.Min(a.Width, b.Width)
            && Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Y, b.Y) > 0.3 * Math.Min(a.Height, b.Height);
    }
}
