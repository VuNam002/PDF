using PdfTricc.Application.Common.Interfaces;
using PdfTricc.Application.Common.Models;
using PdfTricc.Application.Common.Ocr;
using PdfTricc.Diagnostics;

namespace PdfTricc.Features.Editor.Pages;

/// <summary>Chữ trong trang scan cho trợ lý AI: đọc khi cần rồi nhớ lại, chỉ giữ trong bộ nhớ, file không đổi.</summary>
public sealed partial class EditorPageViewModel
{
    private const int ScanBatch = 4; // số trang đọc cùng lúc; máy ít RAM đọc nhiều hơn là dễ treo
    private const long ScanCost = 150L << 20; // một trang đang đọc: hình chụp và bộ nhớ của máy nhận dạng, ước lượng dư

    private ScanPages? _scans;

    // Sửa chữ, che, hoàn tác thì ảnh vẫn vậy nên giữ các trang đã đọc.
    private ScanPages ScansOf(IPdfDocument document) => _scans is { } scans && ReferenceEquals(scans.Document, document) ? scans : _scans = new ScanPages(document);

    /// <summary>Nhận dạng từng nhóm nhỏ, thiếu bộ nhớ thì đọc từng trang; không đủ cho một trang thì báo lại thay vì làm treo máy.</summary>
    private async Task<IReadOnlyList<(int Page, IReadOnlyList<OcrLine> Lines)>> ReadScansAsync(IPdfDocument document, IReadOnlyList<int> pages, CancellationToken cancel, bool spares = false)
    {
        var read = new List<(int Page, IReadOnlyList<OcrLine> Lines)>();
        while (read.Count < pages.Count)
        {
            cancel.ThrowIfCancellationRequested();
            var size = await Task.Run(() => MemoryGuard.HasRoomFor(ScanBatch * ScanCost) ? ScanBatch : MemoryGuard.HasRoomFor(ScanCost) ? 1 : 0, cancel);
            if (size == 0)
            {
                throw new ToolProblem("Máy sắp hết bộ nhớ nên chưa đọc được chữ trong ảnh scan. Nhờ người dùng đóng bớt tab hoặc phần mềm khác rồi làm lại.");
            }

            read.AddRange(await OcrPages.ReadAsync(document, [.. pages.Skip(read.Count).Take(size)], ocr, OcrLanguage.Vietnamese, null, cancel, spares));
        }

        return read;
    }

    private sealed class ScanPages(IPdfDocument document)
    {
        public IPdfDocument Document => document;

        private readonly Dictionary<(int Id, PdfPageSize Size), IReadOnlyList<OcrLine>> _lines = [];

        public IReadOnlyList<OcrLine>? LinesOf(int page) => page < document.Pages.Count ? _lines.GetValueOrDefault((document.PageIds[page], document.Pages[page])) : null;

        public void Keep(IReadOnlyList<(int Page, IReadOnlyList<OcrLine> Lines)> read)
        {
            foreach (var (page, lines) in read)
            {
                _lines[(document.PageIds[page], document.Pages[page])] = [.. lines.OrderBy(l => l.Bounds.Y)]; // chỗ sau trên trang thì số dòng lớn hơn
            }
        }

        /// <summary>Thêm các chỗ khớp trong ảnh. Lớp chữ ẩn sẵn có trong file hay có khung lệch, nên trùng chỗ thì lấy chỗ đọc từ ảnh.</summary>
        public List<PdfTextMatch> Add(int page, PdfFind find, IReadOnlyList<PdfTextMatch> real)
        {
            var seen = OcrSearch.Find(LinesOf(page) ?? [], find)
                .Select(s => new PdfTextMatch(page, 2 * PdfPageText.FirstHidden + s.Order, s.At, s.Length, s.Box) { Parts = s.Parts })
                .Where(m => !real.Any(r => !r.IsHidden && Same(r, m))).ToList();
            return [.. real.Where(r => !r.IsHidden || !seen.Exists(m => Same(r, m))), .. seen];
        }

        private static bool Same(PdfTextMatch a, PdfTextMatch b) => a.Parts.Any(x => b.Parts.Any(y => OcrSearch.IsSame(x, y)));
    }

    private static string SizeText(long bytes) =>
        bytes < 1_000_000 ? (bytes / 1000.0).ToString("0.# KB", Vietnamese) : (bytes / 1_000_000.0).ToString("0.## MB", Vietnamese);
}
