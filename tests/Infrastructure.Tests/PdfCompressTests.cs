using PdfTricc.Application.Common.Models;
using PdfTricc.Features.Editor.Services;
using PdfTricc.Infrastructure.Pdf;

namespace PdfTricc.Infrastructure.Tests;

/// <summary>Giảm dung lượng: nhẹ hơn mà nhìn vẫn như cũ.</summary>
public sealed class PdfCompressTests : IDisposable
{
    private readonly PdfiumEngine _engine = new();
    private readonly JpegEncoder _jpeg = new();
    // Đặt KEEP_COMPRESSED_PDF là một thư mục thì giữ lại file ra để thử bằng phần mềm khác.
    private readonly string? _keep = Environment.GetEnvironmentVariable("KEEP_COMPRESSED_PDF");
    private readonly string _dir = Directory.CreateTempSubdirectory("pdftricc").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static string Sample(string name) => Path.Combine(AppContext.BaseDirectory, "TestData", name);

    private async Task<PdfiumDocument> Open(string path, string? password = null)
    {
        var result = await _engine.OpenAsync(path, password);
        Assert.Equal(PdfOpenStatus.Success, result.Status);
        return (PdfiumDocument)result.Document!;
    }

    private async Task<(PdfCompressed Result, PdfiumDocument Copy)> Compress(PdfiumDocument doc, PdfCompression level, string name = "ra.pdf")
    {
        var result = await doc.CompressAsync(level, _jpeg);
        var path = Path.Combine(_dir, name);
        Assert.Equal(PdfSaveStatus.Success, await _engine.WriteAsync(path, result.Content));
        if (_keep is not null)
        {
            File.Copy(path, Path.Combine(_keep, $"{level}-{name}"), overwrite: true);
        }

        return (result, await Open(path));
    }

    /// <summary>Chênh lệch trung bình của mỗi điểm màu, 0 tới 255.</summary>
    private static double Difference(byte[] a, byte[] b)
    {
        Assert.Equal(a.Length, b.Length);
        return a.Zip(b, (x, y) => (double)Math.Abs(x - y)).Average();
    }

    [Theory]
    [InlineData("thuong.pdf", null)]
    [InlineData("chu.pdf", null)]
    [InlineData("hinh.pdf", null)]
    [InlineData("bieu-mau.pdf", null)]
    [InlineData("o-ky-trong.pdf", null)]
    [InlineData("ky-so.pdf", null)]
    [InlineData("anh.pdf", null)]
    [InlineData("mat-khau.pdf", "chu456")]
    public async Task Lossless_copy_is_identical_on_screen(string name, string? password)
    {
        await using var doc = await Open(Sample(name), password);
        var (_, copy) = await Compress(doc, PdfCompression.Lossless, name);
        await using var _ = copy;

        Assert.Equal(doc.Pages, copy.Pages);
        Assert.Equal(await doc.ReadInfoAsync(), await copy.ReadInfoAsync());
        for (var i = 0; i < doc.Pages.Count; i++)
        {
            Assert.Equal(await doc.RenderAsync(i, 500), await copy.RenderAsync(i, 500));
            Assert.Equal((await doc.ReadTextAsync(i)).Lines.Select(l => l.Text), (await copy.ReadTextAsync(i)).Lines.Select(l => l.Text));
        }
    }

    [Fact]
    public async Task Images_shrink_but_pages_look_the_same()
    {
        await using var doc = await Open(Sample("anh.pdf"));
        var sizes = new List<int>();
        foreach (var level in new[] { PdfCompression.Lossless, PdfCompression.Print, PdfCompression.Balanced, PdfCompression.Smallest })
        {
            var (result, copy) = await Compress(doc, level, "anh.pdf");
            await using var _ = copy;
            sizes.Add(result.Content.Length);
            Assert.Equal(new FileInfo(Sample("anh.pdf")).Length, result.Before);
            for (var i = 0; i < doc.Pages.Count; i++)
            {
                var difference = Difference((await doc.RenderAsync(i, 595))!, (await copy.RenderAsync(i, 595))!);
                Assert.True(difference < 0.5, $"{level}, trang {i}: lệch {difference:0.00}");
            }
        }

        Assert.Equal(sizes.OrderByDescending(s => s), sizes);
        Assert.True(sizes[2] < 0.5 * sizes[0], string.Join(", ", sizes));
        Assert.False(doc.HasUnsavedChanges);
    }

    [Theory]
    [InlineData(3)] // màu in ấn
    [InlineData(6)] // chụp màn hình
    public async Task Print_colors_and_screenshots_are_untouched(int page)
    {
        await using var doc = await Open(Sample("anh.pdf"));
        var (_, copy) = await Compress(doc, PdfCompression.Print);
        await using var _ = copy;

        Assert.Equal(await doc.RenderAsync(page, 1200), await copy.RenderAsync(page, 1200));
    }

    [Fact]
    public async Task Unsaved_edits_are_included_and_copy_can_be_edited_again()
    {
        await using var doc = await Open(Sample("anh.pdf"));
        await doc.MovePagesAsync([6], 0);
        await doc.DeletePagesAsync([2]);
        var (_, copy) = await Compress(doc, PdfCompression.Balanced);
        await using var _ = copy;
        Assert.Equal(doc.Pages, copy.Pages);

        await copy.RotatePagesAsync([0], 1);
        Assert.Equal(PdfSaveStatus.Success, await copy.SaveAsync(Path.Combine(_dir, "nua.pdf")));
        await using var again = await Open(Path.Combine(_dir, "nua.pdf"));
        Assert.Equal(copy.Pages, again.Pages);
    }

    [Fact]
    public async Task Restricted_file_needs_owner_password()
    {
        await using var doc = await Open(Sample("cam-sua.pdf"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => doc.CompressAsync(PdfCompression.Balanced, _jpeg));
    }

    [Fact]
    public async Task Cancelling_stops_and_file_still_works()
    {
        await using var doc = await Open(Sample("anh.pdf"));
        using var cancel = new CancellationTokenSource();
        var progress = new Stop(cancel);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => doc.CompressAsync(PdfCompression.Balanced, _jpeg, progress, cancel.Token));
        Assert.NotNull(await doc.RenderAsync(0, 200));
    }

    private sealed class Stop(CancellationTokenSource cancel) : IProgress<double>
    {
        public void Report(double value) => cancel.Cancel();
    }
}
