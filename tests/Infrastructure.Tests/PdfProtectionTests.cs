using System.Text;
using PdfTricc.Application.Common.Models;
using PdfTricc.Infrastructure.Pdf;

namespace PdfTricc.Infrastructure.Tests;

/// <summary>Đặt, đổi, gỡ mật khẩu và quyền.</summary>
public sealed class PdfProtectionTests : IDisposable
{
    private readonly PdfiumEngine _engine = new();
    // Đặt KEEP_PROTECTED_PDF là một thư mục thì giữ lại file ra để thử bằng phần mềm khác.
    private readonly string? _keep = Environment.GetEnvironmentVariable("KEEP_PROTECTED_PDF");
    private readonly string _dir = Directory.CreateTempSubdirectory("pdftricc").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static string Sample(string name) => Path.Combine(AppContext.BaseDirectory, "TestData", name);

    private string Target(string name = "ra.pdf") => Path.Combine(_dir, name);

    private async Task<PdfiumDocument> Open(string path, string? password = null)
    {
        var result = await _engine.OpenAsync(path, password);
        Assert.Equal(PdfOpenStatus.Success, result.Status);
        return (PdfiumDocument)result.Document!;
    }

    private async Task<PdfOpenStatus> Status(string path, string? password)
    {
        var result = await _engine.OpenAsync(path, password);
        if (result.Document is { } document)
        {
            await document.DisposeAsync();
        }

        return result.Status;
    }

    [Theory]
    [InlineData("thuong.pdf", null)]
    [InlineData("chu.pdf", null)]
    [InlineData("hinh.pdf", null)]
    [InlineData("bieu-mau.pdf", null)]
    [InlineData("o-ky-trong.pdf", null)]
    [InlineData("ky-so.pdf", null)]
    [InlineData("mat-khau.pdf", "chu456")]
    [InlineData("cam-sua.pdf", "chu456")]
    public async Task Protected_copy_needs_password_and_looks_the_same(string name, string? password)
    {
        await using var doc = await Open(Sample(name), password);
        Assert.Equal(PdfSaveStatus.Success, await doc.SaveProtectedAsync(Target(), new("mở nhé", "chủ")));
        if (_keep is not null)
        {
            File.Copy(Target(), Path.Combine(_keep, name), overwrite: true);
        }

        Assert.Equal(PdfOpenStatus.PasswordRequired, await Status(Target(), null));
        Assert.Equal(PdfOpenStatus.PasswordRequired, await Status(Target(), "sai"));
        await using var copy = await Open(Target(), "mở nhé");
        Assert.True(copy.IsProtected);
        Assert.Equal(doc.Pages, copy.Pages);
        for (var i = 0; i < doc.Pages.Count; i++)
        {
            Assert.Equal(await doc.RenderAsync(i, 400), await copy.RenderAsync(i, 400));
            Assert.Equal((await doc.ReadTextAsync(i)).Lines.Select(l => l.Text), (await copy.ReadTextAsync(i)).Lines.Select(l => l.Text));
        }

        Assert.Equal(await doc.ReadInfoAsync(), await copy.ReadInfoAsync());
    }

    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    public async Task Permissions_hold_until_owner_password(bool print, bool copy, bool edit)
    {
        await using var doc = await Open(Sample("thuong.pdf"));
        await doc.SaveProtectedAsync(Target(), new(string.Empty, "chủ", print, copy, edit));

        await using var viewer = await Open(Target());
        Assert.Equal((print, copy, edit, false), (viewer.CanPrint, viewer.CanCopy, viewer.CanEdit, viewer.CanChangeProtection));
        await Assert.ThrowsAsync<InvalidOperationException>(() => viewer.SaveProtectedAsync(Target("x.pdf"), null));

        await using var owner = await Open(Target(), "chủ");
        Assert.True(owner is { CanPrint: true, CanCopy: true, CanEdit: true, CanChangeProtection: true });
    }

    [Fact]
    public async Task Open_password_alone_gives_full_rights()
    {
        await using var doc = await Open(Sample("thuong.pdf"));
        await doc.SaveProtectedAsync(Target(), new("abc", string.Empty));

        await using var copy = await Open(Target(), "abc");
        Assert.True(copy.CanChangeProtection);
    }

    [Fact]
    public async Task Restriction_without_owner_password_is_refused()
    {
        await using var doc = await Open(Sample("thuong.pdf"));

        await Assert.ThrowsAsync<ArgumentException>(() => doc.SaveProtectedAsync(Target(), new("abc", string.Empty, AllowPrint: false)));
        Assert.False(File.Exists(Target()));
    }

    [Fact]
    public async Task Password_typed_with_separate_accents_still_opens()
    {
        await using var doc = await Open(Sample("thuong.pdf"));
        await doc.SaveProtectedAsync(Target(), new("Tiếng Việt", string.Empty));

        Assert.Equal(PdfOpenStatus.Success, await Status(Target(), "Tiếng Việt".Normalize(NormalizationForm.FormD)));
    }

    [Theory]
    [InlineData("mat-khau.pdf")]
    [InlineData("cam-sua.pdf")]
    public async Task Protection_can_be_removed(string name)
    {
        await using var doc = await Open(Sample(name), "chu456");
        Assert.True(doc is { IsProtected: true, CanChangeProtection: true });
        Assert.Equal(PdfSaveStatus.Success, await doc.SaveProtectedAsync(Target(), null));

        await using var plain = await Open(Target());
        Assert.True(plain is { IsProtected: false, CanEdit: true, CanCopy: true, CanPrint: true });
        Assert.Equal(await doc.RenderAsync(0, 400), await plain.RenderAsync(0, 400));
    }

    [Fact]
    public async Task Unsaved_edits_and_page_order_go_into_the_copy()
    {
        await using var doc = await Open(Sample("thuong.pdf"));
        await doc.MovePagesAsync([3], 0);
        await doc.DeletePagesAsync([1]);
        await doc.SaveProtectedAsync(Target(), new("abc", string.Empty));

        Assert.True(doc.HasUnsavedChanges);
        await using var copy = await Open(Target(), "abc");
        Assert.Equal(doc.Pages, copy.Pages);

        // File có mật khẩu vẫn sửa rồi lưu tiếp được, mật khẩu giữ nguyên.
        await copy.RotatePagesAsync([0], 1);
        Assert.Equal(PdfSaveStatus.Success, await copy.SaveAsync(Target("nua.pdf")));
        Assert.Equal(PdfOpenStatus.PasswordRequired, await Status(Target("nua.pdf"), null));
        await using var again = await Open(Target("nua.pdf"), "abc");
        Assert.Equal(copy.Pages, again.Pages);
    }
}
