using PdfTricc.Application.Common.Interfaces;
using PdfTricc.Application.Common.Models;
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
    public static async Task<WordDraft> ReadAsync(IPdfDocument document, Action<int> progress, CancellationToken cancel)
    {
        var layouts = new List<PdfPageLayout>();
        for (var i = 0; i < document.Pages.Count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            layouts.Add(await document.ReadLayoutAsync(i));
            progress(i + 1);
        }

        var outline = await document.ReadOutlineAsync();
        cancel.ThrowIfCancellationRequested();
        return new WordDraft(document, await Task.Run(() => DocumentReader.Read(layouts, outline), cancel));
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
