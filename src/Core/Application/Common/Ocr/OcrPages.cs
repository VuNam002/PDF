namespace PdfTricc.Application.Common.Ocr;

/// <summary>Đọc chữ của nhiều trang cùng lúc.</summary>
public static class OcrPages
{
    /// <summary>Nét hơn mức này không đọc đúng hơn (đã đo), chỉ chậm hơn.</summary>
    private const double Dpi = 175;

    /// <param name="spares">Lấy cả các lượt đọc phụ, chỉ dùng khi tìm.</param>
    /// <returns>Chữ của từng trang trong <paramref name="pages"/>; trang không có chữ thì danh sách rỗng.</returns>
    public static async Task<IReadOnlyList<(int Page, IReadOnlyList<OcrLine> Lines)>> ReadAsync(
        IPdfDocument document, IReadOnlyList<int> pages, IOcrEngine ocr, OcrLanguage language, Action<int>? done = null, CancellationToken cancellationToken = default, bool spares = false)
    {
        var results = new IReadOnlyList<OcrLine>[pages.Count];
        var finished = 0;

        // Chừa lại một nửa số nhân để máy vẫn dùng được việc khác.
        var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 8), CancellationToken = cancellationToken };
        await Parallel.ForEachAsync(Enumerable.Range(0, pages.Count), options, async (i, cancel) =>
        {
            var size = document.Pages[pages[i]];
            var picture = await document.CaptureAsync(pages[i], new PdfRect(0, 0, size.Width, size.Height), Dpi);
            results[i] = await ocr.ReadAsync(picture, language, cancel, spares);
            done?.Invoke(Interlocked.Increment(ref finished));
        });
        return [.. pages.Select((p, i) => (p, results[i]))];
    }
}
