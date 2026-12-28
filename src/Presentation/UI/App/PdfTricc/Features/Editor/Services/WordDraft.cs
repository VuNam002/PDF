using PdfTricc.Application.Common.Interfaces;
using PdfTricc.Application.Common.Models;
using PdfTricc.Application.Common.Ocr;
using PdfTricc.Application.Common.Word;

namespace PdfTricc.Features.Editor.Services;

/// <summary>Bản Word đang chuẩn bị từ một file PDF: nội dung đã nhận ra cùng các lựa chọn của người dùng.</summary>
public sealed class WordDraft(IPdfDocument document, WordContent content)
{
    public WordContent Content { get; } = content;

    public WordOptions Options { get; set; } = new();

    public bool Tables { get; set; } = true;

    /// <summary>Các trang không đưa sang.</summary>
    public HashSet<int> Skipped { get; } = [];

    public Dictionary<(int Page, PdfRect Area), WordChoice> Choices { get; } = [];

    public int PageCount => Content.Pages.Count - Skipped.Count;

    /// <param name="progress">Số trang đã đọc.</param>
    /// <param name="ocr">Có thì tự nhận dạng chữ cho trang scan chưa có lớp chữ, để Word ra chữ thật. null là không.</param>
    public static async Task<WordDraft> ReadAsync(IPdfDocument document, Action<int> progress, CancellationToken cancel,
        IOcrEngine? ocr = null, OcrLanguage? language = null, Action<string>? recognizing = null)
    {
        var layouts = new List<PdfPageLayout>();
        var toOcr = new List<int>();
        for (var i = 0; i < document.Pages.Count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            var layout = await document.ReadLayoutAsync(i);
            if (layout.Kind == PdfPageTextKind.Scan)
            {
                // Trang scan đã nhận dạng chữ (OCR): dùng lớp chữ ẩn làm chữ thật, bỏ ảnh scan, để sửa được trong Word.
                var hidden = (await document.ReadTextAsync(i)).Hidden;
                if (hidden.Count > 0)
                {
                    layout = FromOcr(layout, hidden);
                }
                else if (ocr is not null && language is not null)
                {
                    toOcr.Add(i); // chưa có chữ: để nhận dạng theo lô bên dưới cho nhanh
                }
            }

            layouts.Add(layout);
            progress(i + 1);
        }

        // Nhận dạng cả loạt trang scan một lần (chạy song song), rồi thay bằng chữ vừa đọc.
        if (toOcr.Count > 0 && ocr is not null && language is { } lang)
        {
            recognizing?.Invoke($"Đang nhận dạng chữ 0/{toOcr.Count}");
            var read = await OcrPages.ReadAsync(document, toOcr, ocr, lang, n => recognizing?.Invoke($"Đang nhận dạng chữ {n}/{toOcr.Count}"), cancel);
            await document.SetHiddenTextAsync([.. read.Where(p => p.Lines.Count > 0)], cancellationToken: cancel);
            foreach (var page in read.Where(p => p.Lines.Count > 0).Select(p => p.Page))
            {
                var hidden = (await document.ReadTextAsync(page)).Hidden;
                if (hidden.Count > 0)
                {
                    layouts[page] = FromOcr(layouts[page], hidden);
                }
            }
        }

        var outline = await document.ReadOutlineAsync();
        cancel.ThrowIfCancellationRequested();
        return new WordDraft(document, await Task.Run(() => DocumentReader.Read(layouts, outline), cancel));
    }

    private static PdfPageLayout FromOcr(PdfPageLayout layout, IReadOnlyList<PdfTextLine> hidden) =>
        new(PdfPageTextKind.Editable, layout.Size, [.. hidden.Select(OcrLine)], [], [], []);

    /// <summary>Đổi một dòng chữ ẩn OCR thành dòng chữ thật cho Word: font đọc được, màu đen.</summary>
    private static PdfLayoutLine OcrLine(PdfTextLine line)
    {
        var style = line.Style with { Family = "Times New Roman", Color = 0, Size = Math.Clamp(line.Style.Size, 7, 40) };
        return new PdfLayoutLine(line with { Style = style }, [new PdfLayoutRun(line.Text, line.X, line.Width, style)], 0);
    }

    public async Task<byte[]> ToDocxAsync()
    {
        var content = WordEdits.Apply(Content, Skipped.ToHashSet(), new Dictionary<(int, PdfRect), WordChoice>(Choices), Tables);
        using var output = new MemoryStream();
        var writer = new WordWriter(content, Options, p => p.Image is { } image
            ? document.ReadImageAsync(p.Page, image)
            : document.DrawAreaAsync(p.Page, p.Bounds, p.WithText, p.WithImages));
        await Task.Run(() => writer.WriteAsync(output));
        return output.ToArray();
    }
}
