using PdfTricc.Application.Common.Interfaces;
using PdfTricc.Application.Common.Models;
using PdfTricc.Infrastructure.Pdf;

namespace PdfTricc.Infrastructure.Tests;

/// <summary>UC01: mỗi trường hợp mở file phải được phân biệt đúng. File mẫu tạo bằng tools/make_test_pdfs.py.</summary>
public class PdfiumEngineTests
{
    private readonly PdfiumEngine _engine = new();

    private static string Sample(string name) => Path.Combine(AppContext.BaseDirectory, "TestData", name);

    private async Task<IPdfDocument> OpenOk(string name, string? password = null)
    {
        var result = await _engine.OpenAsync(Sample(name), password);
        Assert.Equal(PdfOpenStatus.Success, result.Status);
        return result.Document!;
    }

    [Fact]
    public async Task Normal_file_opens_with_page_sizes_after_rotation()
    {
        await using var doc = await OpenOk("thuong.pdf");

        Assert.Equal([new(595, 842), new(842, 595), new(595, 842), new(842, 1191)], doc.Pages);
        Assert.True(doc.CanEdit);
        Assert.True(doc.CanCopy);
        Assert.False(doc.IsSigned);
    }

    [Theory]
    [InlineData("mat-khau.pdf", null, PdfOpenStatus.PasswordRequired)]
    [InlineData("mat-khau.pdf", "sai", PdfOpenStatus.PasswordRequired)]
    [InlineData("hong.pdf", null, PdfOpenStatus.Corrupted)]
    [InlineData("rong.pdf", null, PdfOpenStatus.Corrupted)]
    [InlineData("khong-co.pdf", null, PdfOpenStatus.Unreadable)]
    public async Task Problem_files_report_their_own_status(string name, string? password, PdfOpenStatus expected)
    {
        var result = await _engine.OpenAsync(Sample(name), password);

        Assert.Equal(expected, result.Status);
        Assert.Null(result.Document);
    }

    [Fact]
    public async Task Correct_password_opens_file()
    {
        await using var user = await OpenOk("mat-khau.pdf", "mo123");
        await using var owner = await OpenOk("mat-khau.pdf", "chu456");

        Assert.Equal(3, user.Pages.Count);
        Assert.True(owner.CanEdit);
    }

    [Fact]
    public async Task Restricted_file_is_view_only_until_owner_password()
    {
        await using var viewer = await OpenOk("cam-sua.pdf");
        await using var owner = await OpenOk("cam-sua.pdf", "chu456");

        Assert.False(viewer.CanEdit);
        Assert.False(viewer.CanCopy);
        Assert.True(owner.CanEdit);
        Assert.True(owner.CanCopy);
    }

    [Fact]
    public async Task Only_signed_field_counts_as_signature()
    {
        await using var signed = await OpenOk("ky-so.pdf");
        await using var blank = await OpenOk("o-ky-trong.pdf");

        Assert.True(signed.IsSigned);
        Assert.False(blank.IsSigned);
    }

    [Fact]
    public async Task Render_returns_bmp_with_page_content()
    {
        await using var doc = await OpenOk("thuong.pdf");

        var bmp = await doc.RenderAsync(0, 595);

        Assert.NotNull(bmp);
        Assert.Equal("BM"u8.ToArray(), bmp[..2]);
        Assert.Equal(595, BitConverter.ToInt32(bmp, 18));
        Assert.Equal(-842, BitConverter.ToInt32(bmp, 22));
        Assert.Equal(new byte[] { 255, 255, 255 }, Pixel(20, 20));
        Assert.Equal(new byte[] { 0, 0, 255 }, Pixel(170, 180)); // ô đỏ, thứ tự BGR

        byte[] Pixel(int x, int y) => bmp.AsSpan(BitConverter.ToInt32(bmp, 10) + (y * 595 + x) * 4, 3).ToArray();
    }

    [Fact]
    public async Task Form_fields_are_drawn()
    {
        await using var doc = await OpenOk("bieu-mau.pdf");

        var bmp = (await doc.RenderAsync(0, 595))!;

        Assert.Equal(new byte[] { 255, 0, 0 }, bmp.AsSpan(BitConverter.ToInt32(bmp, 10) + (332 * 595 + 390) * 4, 3).ToArray()); // nền ô xanh, BGR
    }

    [Fact]
    public async Task Huge_zoom_is_capped()
    {
        await using var doc = await OpenOk("thuong.pdf");

        var bmp = await doc.RenderAsync(0, 40_000);

        Assert.InRange(bmp!.Length, 1, 100_000_000);
    }

    [Fact]
    public async Task Open_file_is_not_locked_and_render_after_close_is_safe()
    {
        var copy = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.pdf");
        File.Copy(Sample("thuong.pdf"), copy);
        var doc = (await _engine.OpenAsync(copy)).Document!;

        File.Delete(copy);
        Assert.False(File.Exists(copy));
        Assert.NotNull(await doc.RenderAsync(2, 100));

        await doc.DisposeAsync();
        await doc.DisposeAsync();
        Assert.Null(await doc.RenderAsync(0, 100));
    }
}
