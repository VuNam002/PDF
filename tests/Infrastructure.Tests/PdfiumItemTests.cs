using PdfTricc.Application.Common.Interfaces;
using PdfTricc.Application.Common.Models;
using PdfTricc.Infrastructure.Pdf;

namespace PdfTricc.Infrastructure.Tests;

/// <summary>UC03 (chọn, cắt, dán, kéo, đổi cỡ), UC04 (chữ ký, dấu), F14 (che và gõ đè), F15 (sao lưu). Các trang của hinh.pdf mô tả trong tools/make_test_pdfs.py.</summary>
public sealed class PdfiumItemTests : IDisposable
{
    private static readonly PdfTextStyle Style = new("Times New Roman", 13, false, false, 0);

    private readonly PdfiumEngine _engine = new();
    private readonly string _dir = Directory.CreateTempSubdirectory("pdftricc").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private async Task<IPdfDocument> Open(string file = "hinh.pdf")
    {
        var result = await _engine.OpenAsync(Path.Combine(AppContext.BaseDirectory, "TestData", file));
        Assert.Equal(PdfOpenStatus.Success, result.Status);
        return result.Document!;
    }

    /// <summary>Lưu, mở lại, trang trong file phải giống trên màn hình.</summary>
    private async Task<IPdfDocument> Reopen(IPdfDocument doc)
    {
        var path = Path.Combine(_dir, $"{Guid.NewGuid():N}.pdf");
        Assert.Equal(PdfSaveStatus.Success, await doc.SaveAsync(path));
        var saved = (await _engine.OpenAsync(path)).Document!;
        for (var i = 0; i < doc.Pages.Count; i++)
        {
            AssertSame((await doc.RenderAsync(i, 800))!, (await saved.RenderAsync(i, 800))!);
        }

        return saved;
    }

    private static void AssertSame(byte[] a, byte[] b, int allowed = 15)
    {
        Assert.Equal(a.Length, b.Length);
        Assert.InRange(a.Zip(b).Count(p => Math.Abs(p.First - p.Second) > 48), 0, allowed);
    }

    private static async Task<PdfPageItem> Image(IPdfDocument doc, int page, double x, double y) =>
        (await doc.ReadItemsAsync(page)).Last(i => i.Kind == PdfItemKind.Image && i.Bounds.Contains(x, y));

    private static async Task<PdfPageItem> Text(IPdfDocument doc, int page, double x, double y) =>
        (await doc.ReadItemsAsync(page)).Last(i => i.Kind == PdfItemKind.Text && i.Bounds.Contains(x, y));

    private static async Task<string[]> Lines(IPdfDocument doc, int page) => [.. (await doc.ReadTextAsync(page)).Lines.Select(l => l.Text)];

    private static async Task<(byte B, byte G, byte R)> Pixel(IPdfDocument doc, int page, double x, double y)
    {
        var p = (await doc.CaptureAsync(page, new PdfRect(x, y, 1, 1), 72)).Pixels;
        return (p[0], p[1], p[2]);
    }

    [Fact]
    public async Task Text_lines_and_pictures_can_be_picked_but_not_the_scan_background()
    {
        await using var doc = await Open();
        var items = await doc.ReadItemsAsync(0);
        Assert.Equal(3, items.Count(i => i.Kind == PdfItemKind.Image));
        Assert.Equal(2, items.Count(i => i.Kind == PdfItemKind.Text));
        var bounds = (await Image(doc, 0, 290, 190)).Bounds;
        Assert.Equal(100, bounds.X, 0);
        Assert.Equal(200, bounds.Width, 0);
        Assert.Empty(await doc.ReadItemsAsync(5));
        Assert.False(doc.CanUndo);
    }

    [Fact]
    public async Task Deleted_picture_comes_back_under_the_text_after_undo_and_save()
    {
        await using var doc = await Open();
        var before = (await doc.RenderAsync(0, 800))!;
        Assert.True(await doc.DeleteItemsAsync(0, [await Image(doc, 0, 290, 190)]));
        Assert.Equal((255, 255, 255), await Pixel(doc, 0, 290, 190));
        Assert.Contains("Chữ đè lên hình", await Lines(doc, 0));
        await using (await Reopen(doc))
        {
        }

        await doc.UndoAsync();
        AssertSame(before, (await doc.RenderAsync(0, 800))!, 0);
        await doc.RotatePagesAsync([1], 1); // để phải ghi lại file thay vì chép nguyên bản gốc
        await using var saved = await Reopen(doc);
        AssertSame(before, (await saved.RenderAsync(0, 800))!);
    }

    [Fact]
    public async Task Text_line_can_be_cut_and_pasted_on_another_page_as_real_text()
    {
        await using var doc = await Open();
        var item = await Text(doc, 0, 130, 146);
        var look = await doc.CaptureAsync(0, new PdfRect(72, 690, 200, 20));
        var last = await Text(doc, 0, 80, 696);
        var clip = await doc.CopyItemsAsync(0, [last]);
        Assert.Equal("Dòng cuối trang để kiểm tra", clip.Text);
        Assert.True(await doc.DeleteItemsAsync(0, [last, item]));
        Assert.Empty(await Lines(doc, 0));

        Assert.NotNull(await doc.PasteAsync([4], clip));
        Assert.NotNull(await doc.PasteAsync([0], clip));
        AssertSame(look.Pixels, (await doc.CaptureAsync(0, look.Bounds)).Pixels);
        await using var saved = await Reopen(doc);
        Assert.Contains("Dòng cuối trang để kiểm tra", await Lines(saved, 4));
        Assert.Equal(PdfTextStatus.Success, (await saved.EditTextAsync(4, (await saved.ReadTextAsync(4)).Lines.Single(l => l.Text.StartsWith("Dòng cuối")), "Dòng cuối", PdfTextChange.None)).Status);
        for (var i = 0; i < 3; i++)
        {
            await doc.UndoAsync();
        }

        Assert.Equal(2, (await Lines(doc, 0)).Length);
    }

    [Theory]
    [InlineData(290, 190)] // hình đặc
    [InlineData(440, 430)] // hình trong suốt
    [InlineData(450, 550)] // hình có khung cắt
    public async Task Pasted_picture_looks_like_the_original(double x, double y)
    {
        await using var doc = await Open();
        var item = await Image(doc, 0, x, y);
        await doc.DeleteItemsAsync(0, [.. (await doc.ReadItemsAsync(0)).Where(i => i.Kind == PdfItemKind.Text)]);
        item = await Image(doc, 0, x, y);
        var look = await doc.CaptureAsync(0, item.Bounds, 144);
        var clip = await doc.CopyItemsAsync(0, [item]);
        await doc.DeleteItemsAsync(0, [item]);

        var pasted = await doc.PasteAsync([2], clip, item.Bounds with { X = 300, Y = 300 });
        var now = Assert.Single(pasted!);
        Assert.Equal(item.Bounds.Width, now.Bounds.Width, 1);
        AssertSame(look.Pixels, (await doc.CaptureAsync(2, now.Bounds, 144)).Pixels, 400); // trang đích xoay 90 độ, hình vẫn đứng thẳng
        await using var saved = await Reopen(doc);
        var found = await Image(saved, 2, now.Bounds.X + 5, now.Bounds.Bottom - 5);
        Assert.Equal(now.Bounds.X, found.Bounds.X, 0);
    }

    [Fact]
    public async Task Paste_stays_inside_a_smaller_page_and_is_nudged_on_the_same_page()
    {
        await using var doc = await Open();
        var item = await Image(doc, 0, 440, 430);
        var clip = await doc.CopyItemsAsync(0, [item]);
        var small = (await doc.PasteAsync([1], clip))!.Single().Bounds;
        Assert.InRange(small.Right, 0, 300.01);
        Assert.InRange(small.Bottom, 0, 300.01);
        Assert.Equal(item.Bounds.Width, small.Width, 1);
        var same = (await doc.PasteAsync([0], clip, nudge: 12))!.Single().Bounds;
        Assert.Equal(item.Bounds.X + 12, same.X, 1);

        // Mục trả về dùng được ngay để kéo tiếp.
        var moved = await doc.PasteAsync([4], clip);
        Assert.True(await doc.TransformItemsAsync(4, moved!, moved![0].Bounds, new PdfRect(10, 10, 160, 80)));
        Assert.Equal(160, (await Image(doc, 4, 20, 80)).Bounds.Width, 0);
        await using var saved = await Reopen(doc);
    }

    [Theory]
    [InlineData(0, 290, 190)]
    [InlineData(0, 450, 550)]
    [InlineData(0, 80, 696)]
    [InlineData(2, 750, 80)]
    public async Task Items_can_be_moved_and_resized_and_undone_exactly(int page, double x, double y)
    {
        await using var doc = await Open();
        var before = (await doc.RenderAsync(page, 800))!;
        var item = (await doc.ReadItemsAsync(page)).Last(i => i.Bounds.Contains(x, y));
        var to = new PdfRect(150, 300, item.Bounds.Width * 1.5, item.Bounds.Height * 1.5);
        Assert.True(await doc.TransformItemsAsync(page, [item], item.Bounds, to));
        var now = (await doc.ReadItemsAsync(page)).Single(i => i.Objects.SequenceEqual(item.Objects)).Bounds;
        Assert.InRange(Math.Abs(now.X - to.X) + Math.Abs(now.Y - to.Y) + Math.Abs(now.Width - to.Width), 0, 1.5);
        await using (await Reopen(doc))
        {
        }

        await doc.UndoAsync();
        AssertSame(before, (await doc.RenderAsync(page, 800))!, 0);
        await doc.RedoAsync();
        await using var saved = await Reopen(doc);
    }

    [Fact]
    public async Task Signature_has_clear_background_and_keeps_its_colours()
    {
        await using var doc = await Open();
        var picture = (await doc.CaptureAsync(3, new PdfRect(150, 150, 150, 100))).RemoveBackground(40);
        Assert.InRange(picture.Width, 800, 860); // 400 dpi, đủ nét để in
        Assert.Equal(0, picture.Pixels[3]);
        int At(double x, double y) => ((int)((y - 150) / 100 * picture.Height) * picture.Width + (int)((x - 150) / 150 * picture.Width)) * 4;
        var red = At(200, 160);
        Assert.Equal(255, picture.Pixels[red + 3]);
        Assert.True(picture.Pixels[red + 2] > 200 && picture.Pixels[red] < 60);

        var clip = await doc.CopyPictureAsync(3, picture);
        await doc.PasteAsync([4], clip);
        await using var saved = await Reopen(doc);
        Assert.Equal(30, (await Lines(saved, 4)).Length); // chữ bên dưới còn nguyên
        var (b, _, r) = await Pixel(saved, 4, 200, 160);
        Assert.True(r > 200 && b < 60);
        var under = await saved.CaptureAsync(4, new PdfRect(155, 205, 20, 20), 100);
        Assert.Contains(under.Pixels.Chunk(4), p => p[0] > 250 && p[1] > 250); // nền giấy trắng không bị phủ màu
        Assert.Contains(under.Pixels.Chunk(4), p => p[0] < 100 && p[1] < 100); // chữ vẫn thấy
    }

    [Fact]
    public async Task Background_can_be_kept_and_picture_can_be_cropped()
    {
        await using var doc = await Open();
        var picture = await doc.CaptureAsync(3, new PdfRect(150, 150, 150, 100));
        Assert.Same(picture, picture.RemoveBackground(0));
        var part = picture.Crop(new PdfRect(0.5, 0.2, 0.25, 0.5));
        Assert.Equal(225, part.Bounds.X, 0);
        Assert.Equal(170, part.Bounds.Y, 0);
        Assert.InRange(part.Bounds.Width, 37.3, 37.7);
        Assert.Equal(part.Width * part.Height * 4, part.Pixels.Length);
    }

    [Fact]
    public async Task Pasting_on_many_pages_hits_exactly_those_pages_in_one_undo_step()
    {
        await using var doc = await Open();
        var clip = await doc.CopyPictureAsync(3, (await doc.CaptureAsync(3, new PdfRect(150, 150, 100, 100))).RemoveBackground(40));
        await doc.MovePagesAsync([3], 0); // thứ tự trang đã đổi thì vẫn phải đúng trang đang thấy
        var counts = await Counts();
        await doc.PasteAsync([1, 3, 5], clip);
        Assert.Equal([0, 1, 0, 1, 0, 1], (await Counts()).Zip(counts, (a, b) => a - b));

        var path = Path.Combine(_dir, "nhieu.pdf");
        await doc.SaveAsync(path);
        var three = new FileInfo(path).Length;
        await doc.UndoAsync();
        Assert.Equal(counts, await Counts());
        await doc.PasteAsync([1], clip);
        await doc.SaveAsync(path);
        Assert.InRange(three - new FileInfo(path).Length, 0, 5000); // hình chỉ lưu một lần

        async Task<int[]> Counts()
        {
            var counts = new int[doc.Pages.Count];
            for (var i = 0; i < counts.Length; i++)
            {
                counts[i] = (await doc.ReadItemsAsync(i)).Count(x => x.Kind == PdfItemKind.Image);
            }

            return counts;
        }
    }

    [Fact]
    public async Task Cover_uses_paper_colour_and_new_text_is_searchable()
    {
        await using var doc = await Open();
        var area = new PdfRect(95, 95, 215, 24);
        Assert.Equal(new PdfTextResult(PdfTextStatus.Success), await doc.CoverAsync(5, area, 100, 112, "Chữ thay thế", Style));
        Assert.Equal((210, 232, 240), await Pixel(doc, 5, 300, 105));
        await using (var saved = await Reopen(doc))
        {
            Assert.Equal(["Chữ thay thế"], await Lines(saved, 5));
        }

        await doc.UndoAsync();
        Assert.False(doc.CanUndo);
        Assert.Equal((20, 20, 20), await Pixel(doc, 5, 290, 105));
        Assert.Equal(PdfTextStatus.Success, (await doc.CoverAsync(2, area, 100, 112, "", Style)).Status); // chỉ che, trên trang xoay
        await using var again = await Reopen(doc);
    }

    [Fact]
    public async Task Pasted_plain_text_keeps_its_lines()
    {
        await using var doc = await Open();
        await doc.AddTextAsync(1, 20, 40, "Dòng một\r\n\r\nDòng ba", Style);
        var lines = (await doc.ReadTextAsync(1)).Lines;
        Assert.Equal(["Dòng một", "Dòng ba", "Trang nhỏ"], lines.Select(l => l.Text));
        Assert.Equal(2 * 1.2 * 13, lines[1].Y - lines[0].Y, 0);
        await doc.UndoAsync();
        Assert.Single((await doc.ReadTextAsync(1)).Lines);
    }

    [Fact]
    public async Task Page_that_cannot_be_rewritten_is_left_alone()
    {
        await using var doc = await Open("chu.pdf");
        var items = await doc.ReadItemsAsync(6);
        Assert.False(await doc.DeleteItemsAsync(6, [items.First(i => i.Kind == PdfItemKind.Text)]));
        Assert.False(doc.CanUndo);
        await using var saved = await Reopen(doc);
    }

    [Fact]
    public async Task Justified_text_pastes_with_its_spacing()
    {
        await using var doc = await Open("chu.pdf");
        var item = (await doc.ReadItemsAsync(2)).First(i => i.Kind == PdfItemKind.Text && i.Bounds.Contains(80, 138));
        var clip = await doc.CopyItemsAsync(2, [item]);
        Assert.Equal("The first justified line", clip.Text);
        var look = await doc.CaptureAsync(2, item.Bounds, 144);
        await doc.PasteAsync([4], clip);
        AssertSame(look.Pixels, (await doc.CaptureAsync(4, item.Bounds, 144)).Pixels, 60);
        await using var saved = await Reopen(doc);
        Assert.Equal(["The first justified line"], await Lines(saved, 4));
    }

    [Fact]
    public async Task Backup_restores_edits_and_still_counts_as_unsaved()
    {
        await using var doc = await Open();
        await doc.AddTextAsync(1, 20, 40, "Chưa lưu", Style);
        var backup = Path.Combine(_dir, "sao-luu.pdf");
        Assert.Equal(PdfSaveStatus.Success, await doc.BackupAsync(backup));
        Assert.True(doc.HasUnsavedChanges);

        await using var restored = (await _engine.OpenBackupAsync(backup, doc.Path)).Document!;
        Assert.Equal(doc.Path, restored.Path);
        Assert.True(restored.HasUnsavedChanges);
        Assert.False(restored.CanUndo);
        Assert.Contains("Chưa lưu", await Lines(restored, 1));
        Assert.Equal(PdfSaveStatus.Success, await restored.SaveAsync(Path.Combine(_dir, "xong.pdf")));
        Assert.False(restored.HasUnsavedChanges);
    }

    [Fact]
    public async Task Backup_keeps_page_order_and_deleted_pages()
    {
        await using var doc = await Open();
        await doc.MovePagesAsync([4], 0);
        await doc.DeletePagesAsync([2]);
        var backup = Path.Combine(_dir, "thu-tu.pdf");
        Assert.Equal(PdfSaveStatus.Success, await doc.BackupAsync(backup));
        await using var restored = (await _engine.OpenBackupAsync(backup, doc.Path)).Document!;
        Assert.Equal(doc.Pages, restored.Pages);
        for (var i = 0; i < doc.Pages.Count; i++)
        {
            AssertSame((await doc.RenderAsync(i, 400))!, (await restored.RenderAsync(i, 400))!);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Everything_mixes_in_history(int seed)
    {
        await using var doc = await Open();
        var random = new Random(seed);
        var states = new List<byte[][]> { await State() };
        PdfClip? clip = null;
        for (var step = 0; step < 25; step++)
        {
            var page = random.Next(doc.Pages.Count);
            var items = await doc.ReadItemsAsync(page);
            var item = items.Count > 0 ? items[random.Next(items.Count)] : null;
            var could = doc.CanUndo;
            switch (random.Next(7))
            {
                case 0 when item is not null:
                    await doc.DeleteItemsAsync(page, [item]);
                    break;
                case 1 when item is not null:
                    await doc.TransformItemsAsync(page, [item], item.Bounds, item.Bounds with { X = random.Next(100), Y = random.Next(200) });
                    break;
                case 2 or 3 when clip is not null:
                    await doc.PasteAsync(page == 0 ? [0] : [0, page], clip);
                    break;
                case 4:
                    await doc.MovePagesAsync([page], random.Next(doc.Pages.Count + 1));
                    break;
                case 5:
                    await doc.CoverAsync(page, new PdfRect(30, 30, 80, 20), 32, 45, $"Che {step}", Style);
                    break;
                default:
                    clip = item is null ? clip : await doc.CopyItemsAsync(page, [item]);
                    continue;
            }

            states.Add(await State());
        }

        await using (await Reopen(doc))
        {
        }

        while (doc.CanUndo)
        {
            await doc.UndoAsync();
        }

        Same(states[0], await State());
        while (doc.CanRedo)
        {
            await doc.RedoAsync();
        }

        Same(states[^1], await State());

        async Task<byte[][]> State()
        {
            var pages = new byte[doc.Pages.Count][];
            for (var i = 0; i < pages.Length; i++)
            {
                pages[i] = (await doc.RenderAsync(i, 300))!;
            }

            return pages;
        }

        static void Same(byte[][] a, byte[][] b)
        {
            for (var i = 0; i < a.Length; i++)
            {
                AssertSame(a[i], b[i], 5);
            }
        }
    }
}
