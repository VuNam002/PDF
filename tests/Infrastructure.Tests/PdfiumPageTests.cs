using PdfTricc.Application.Common.Interfaces;
using PdfTricc.Application.Common.Models;
using PdfTricc.Infrastructure.Pdf;

namespace PdfTricc.Infrastructure.Tests;

/// <summary>UC05, UC06: ghép, xoá, xoay, đổi thứ tự trang. Mỗi trang được nhận ra bằng ảnh vẽ của nó.</summary>
public sealed class PdfiumPageTests : IDisposable
{
    private readonly PdfiumEngine _engine = new();
    private readonly string _dir = Directory.CreateTempSubdirectory("pdftricc").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static string Sample(string name) => Path.Combine(AppContext.BaseDirectory, "TestData", name);

    private async Task<IPdfDocument> Open(string path, string? password = null)
    {
        var result = await _engine.OpenAsync(path, password);
        Assert.Equal(PdfOpenStatus.Success, result.Status);
        return result.Document!;
    }

    private static async Task<List<string>> Looks(IPdfDocument doc)
    {
        var looks = new List<string>();
        for (var i = 0; i < doc.Pages.Count; i++)
        {
            looks.Add(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData((await doc.RenderAsync(i, 400))!)));
        }

        return looks;
    }

    /// <summary>Lưu rồi mở lại: file phải giống hệt trên màn hình.</summary>
    private async Task AssertSavedLooksLike(IPdfDocument doc, IEnumerable<string> expected, string? password = null)
    {
        var path = Path.Combine(_dir, $"{Guid.NewGuid():N}.pdf");
        Assert.Equal(PdfSaveStatus.Success, await doc.SaveAsync(path));
        await using var saved = await Open(path, password);
        Assert.Equal(expected, await Looks(saved));
        Assert.Equal(doc.Pages, saved.Pages);
    }

    [Theory]
    [InlineData(new[] { 0 }, 4, new[] { 1, 2, 3, 0 })]
    [InlineData(new[] { 3 }, 0, new[] { 3, 0, 1, 2 })]
    [InlineData(new[] { 2, 0 }, 4, new[] { 1, 3, 0, 2 })]
    [InlineData(new[] { 0, 3 }, 2, new[] { 1, 0, 3, 2 })]
    [InlineData(new[] { 1 }, 3, new[] { 0, 2, 1, 3 })]
    public async Task Move_reorders_and_undoes(int[] pages, int position, int[] expected)
    {
        await using var doc = await Open(Sample("thuong.pdf"));
        var before = await Looks(doc);
        Assert.Equal(4, before.Distinct().Count());

        await doc.MovePagesAsync(pages, position);
        var after = expected.Select(i => before[i]).ToList();
        Assert.Equal(after, await Looks(doc));
        await AssertSavedLooksLike(doc, after);

        await doc.UndoAsync();
        Assert.Equal(before, await Looks(doc));
        await doc.RedoAsync();
        Assert.Equal(after, await Looks(doc));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Move_to_same_place_is_not_a_change(int position)
    {
        await using var doc = await Open(Sample("thuong.pdf"));
        await doc.MovePagesAsync([1], position);
        Assert.False(doc.CanUndo);
    }

    [Fact]
    public async Task Delete_can_be_undone_even_after_saving()
    {
        await using var doc = await Open(Sample("bieu-mau.pdf"));
        await using var other = await Open(Sample("thuong.pdf"));
        await doc.InsertPagesAsync(other, [0, 1], 1);
        var before = await Looks(doc);

        await doc.DeletePagesAsync([0, 2]); // trang 0 có ô biểu mẫu
        await AssertSavedLooksLike(doc, [before[1]]);
        await doc.UndoAsync();

        Assert.Equal(before, await Looks(doc));
        await AssertSavedLooksLike(doc, before);
    }

    [Fact]
    public async Task Last_page_cannot_be_deleted()
    {
        await using var doc = await Open(Sample("thuong.pdf"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => doc.DeletePagesAsync([0, 1, 2, 3]));
        Assert.Equal(4, doc.Pages.Count);
        Assert.False(doc.CanUndo);
    }

    [Fact]
    public async Task Rotate_many_pages_both_ways()
    {
        await using var doc = await Open(Sample("thuong.pdf"));
        var before = await Looks(doc);

        await doc.RotatePagesAsync([0, 1], 1);
        Assert.Equal([new(842, 595), new(595, 842), new(595, 842), new(842, 1191)], doc.Pages);
        await doc.RotatePagesAsync([0, 1], -1);
        Assert.Equal(before, await Looks(doc));
        await doc.UndoAsync();
        await AssertSavedLooksLike(doc, await Looks(doc));
        await doc.UndoAsync();
        Assert.Equal(before, await Looks(doc));
    }

    [Fact]
    public async Task Insert_keeps_order_size_and_works_after_source_is_closed()
    {
        await using var doc = await Open(Sample("bieu-mau.pdf"));
        var source = await Open(Sample("thuong.pdf"));
        var own = await Looks(doc);
        var theirs = await Looks(source);

        await doc.InsertPagesAsync(source, [3, 1], 0);
        await source.DisposeAsync();

        List<string> expected = [theirs[3], theirs[1], own[0]];
        Assert.Equal([new(842, 1191), new(842, 595), new(595, 842)], doc.Pages);
        Assert.Equal(expected, await Looks(doc));
        await AssertSavedLooksLike(doc, expected);
        await doc.UndoAsync();
        await doc.RedoAsync();
        Assert.Equal(expected, await Looks(doc));
        await AssertSavedLooksLike(doc, expected);
    }

    [Fact]
    public async Task Inserted_form_page_still_shows_its_fields()
    {
        await using var doc = await Open(Sample("thuong.pdf"));
        await using var source = await Open(Sample("bieu-mau.pdf"));

        await doc.InsertPagesAsync(source, [0], 4);

        var bmp = (await doc.RenderAsync(4, 595))!;
        Assert.Equal(new byte[] { 255, 0, 0 }, bmp.AsSpan(BitConverter.ToInt32(bmp, 10) + (332 * 595 + 390) * 4, 3).ToArray());
    }

    [Fact]
    public async Task Source_that_forbids_copying_is_refused_until_owner_password()
    {
        await using var doc = await Open(Sample("thuong.pdf"));
        await using var locked = await Open(Sample("cam-sua.pdf"));
        await using var owner = await Open(Sample("cam-sua.pdf"), "chu456");

        await Assert.ThrowsAsync<InvalidOperationException>(() => doc.InsertPagesAsync(locked, [0], 0));
        Assert.False(doc.CanUndo);
        await doc.InsertPagesAsync(owner, [0], 0);
        Assert.Equal(5, doc.Pages.Count);
    }

    [Fact]
    public async Task Page_edits_keep_password()
    {
        await using var doc = await Open(Sample("mat-khau.pdf"), "chu456");
        await using var source = await Open(Sample("thuong.pdf"));
        await doc.InsertPagesAsync(source, [3], 1);
        await doc.DeletePagesAsync([0]);

        await AssertSavedLooksLike(doc, await Looks(doc), "mo123");
    }

    [Fact]
    public async Task Long_mixed_history_undoes_and_redoes_exactly()
    {
        await using var doc = await Open(Sample("thuong.pdf"));
        await using var source = await Open(Sample("ky-so.pdf"));
        var random = new Random(7);
        var states = new List<List<string>> { await Looks(doc) };
        while (states.Count < 25)
        {
            var count = doc.Pages.Count;
            int[] some = [.. Enumerable.Range(0, count).Where(_ => random.Next(3) == 0).DefaultIfEmpty(0)];
            await (random.Next(4) switch
            {
                0 => doc.RotatePagesAsync(some, random.Next(1, 4)),
                1 when some.Length < count => doc.DeletePagesAsync(some),
                2 => doc.MovePagesAsync(some, random.Next(count + 1)),
                _ => doc.InsertPagesAsync(source, [2, 0], random.Next(count + 1)),
            });
            var now = await Looks(doc);
            if (!now.SequenceEqual(states[^1]))
            {
                states.Add(now);
            }
        }

        await AssertSavedLooksLike(doc, states[^1]);
        var steps = 0;
        for (; doc.CanUndo; steps++)
        {
            await doc.UndoAsync();
        }

        Assert.Equal(states[0], await Looks(doc));
        for (; steps > 0; steps--)
        {
            await doc.RedoAsync();
        }

        Assert.Equal(states[^1], await Looks(doc));
    }

    [Fact]
    public async Task New_file_has_one_blank_a4_page_and_can_collect_other_files()
    {
        var path = Path.Combine(_dir, "moi.pdf");
        await using var doc = await _engine.CreateAsync(path);
        Assert.False(File.Exists(path));
        Assert.True(doc is { CanEdit: true, CanCopy: true, HasUnsavedChanges: false });
        Assert.Equal((595, 842), ((int)Math.Round(doc.Pages.Single().Width), (int)Math.Round(doc.Pages[0].Height)));

        var expected = new List<string>();
        foreach (var name in new[] { "thuong.pdf", "chu.pdf" })
        {
            await using var source = await Open(Sample(name));
            expected.AddRange(await Looks(source));
            await doc.InsertPagesAsync(source, [.. Enumerable.Range(0, source.Pages.Count)], doc.Pages.Count);
        }

        await doc.DeletePagesAsync([0]);
        await AssertSavedLooksLike(doc, expected);
    }
}
