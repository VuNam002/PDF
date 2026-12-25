using PdfTricc.Application.Common.Models;
using PdfTricc.Infrastructure.Pdf;

namespace PdfTricc.Infrastructure.Tests;

/// <summary>UC07: lưu thành file mới, hoàn tác, làm lại.</summary>
public sealed class PdfiumSaveTests : IDisposable
{
    private readonly PdfiumEngine _engine = new();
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

    private async Task AddPage(PdfiumDocument doc)
    {
        await using var source = await Open(Sample("thuong.pdf"));
        await doc.InsertPagesAsync(source, [3], doc.Pages.Count);
    }

    [Fact]
    public async Task Undo_and_redo_walk_through_every_edit()
    {
        await using var doc = await Open(Sample("thuong.pdf"));
        var original = await doc.RenderAsync(0, 300);
        await doc.RotatePagesAsync([0], 1);
        var rotated = await doc.RenderAsync(0, 300);
        await AddPage(doc);

        Assert.Equal(5, doc.Pages.Count);
        Assert.Equal(new(842, 595), doc.Pages[0]);
        Assert.NotEqual(original, rotated);

        await doc.UndoAsync();
        Assert.Equal(4, doc.Pages.Count);
        await doc.UndoAsync();
        Assert.Equal(original, await doc.RenderAsync(0, 300));
        Assert.False(doc.CanUndo);
        await doc.UndoAsync(); // hết bước để hoàn tác: không làm gì

        await doc.RedoAsync();
        Assert.Equal(rotated, await doc.RenderAsync(0, 300));
        await doc.RedoAsync();
        Assert.Equal(5, doc.Pages.Count);
        Assert.False(doc.CanRedo);
    }

    [Fact]
    public async Task New_edit_after_undo_drops_redo()
    {
        await using var doc = await Open(Sample("thuong.pdf"));
        await AddPage(doc);
        await doc.UndoAsync();
        await doc.RotatePagesAsync([0], 1);

        Assert.False(doc.CanRedo);
        Assert.Equal(4, doc.Pages.Count);
    }

    [Fact]
    public async Task Failed_edit_is_not_recorded()
    {
        await using var doc = await Open(Sample("thuong.pdf"));

        await Assert.ThrowsAsync<IOException>(() => doc.ExecuteAsync(new Broken()));

        Assert.False(doc.CanUndo);
        Assert.False(doc.HasUnsavedChanges);
    }

    [Fact]
    public async Task Restricted_file_refuses_edits()
    {
        await using var doc = await Open(Sample("cam-sua.pdf"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => doc.RotatePagesAsync([0], 1));
    }

    [Fact]
    public async Task Unsaved_flag_follows_the_saved_point()
    {
        await using var doc = await Open(Sample("thuong.pdf"));
        Assert.False(doc.HasUnsavedChanges);
        await doc.RotatePagesAsync([0], 1);
        Assert.True(doc.HasUnsavedChanges);
        Assert.Equal(PdfSaveStatus.Success, await doc.SaveAsync(Target()));
        Assert.False(doc.HasUnsavedChanges);
        Assert.True(doc.CanUndo); // BR10: lưu xong vẫn hoàn tác được

        await doc.UndoAsync();
        Assert.True(doc.HasUnsavedChanges);
        await doc.RedoAsync();
        Assert.False(doc.HasUnsavedChanges);

        // Bỏ bước đã lưu để sửa hướng khác: số bước bằng nhau nhưng nội dung không còn là bản đã lưu.
        await doc.UndoAsync();
        await AddPage(doc);
        Assert.True(doc.HasUnsavedChanges);
    }

    [Fact]
    public async Task Saved_file_has_the_edits_and_source_is_untouched()
    {
        var source = Target("goc.pdf");
        File.Copy(Sample("thuong.pdf"), source);
        var before = File.ReadAllBytes(source);
        await using var doc = await Open(source);
        await doc.RotatePagesAsync([0], 1);

        Assert.Equal(PdfSaveStatus.Success, await doc.SaveAsync(Target()));

        Assert.Equal(before, File.ReadAllBytes(source));
        await using var saved = await Open(Target());
        Assert.Equal(doc.Pages, saved.Pages);
        for (var i = 0; i < doc.Pages.Count; i++)
        {
            Assert.Equal(await doc.RenderAsync(i, 300), await saved.RenderAsync(i, 300));
        }

        Assert.Equal(2, Directory.GetFiles(_dir).Length); // không sót file tạm
    }

    [Fact]
    public async Task Overwriting_the_open_file_works()
    {
        File.Copy(Sample("thuong.pdf"), Target());
        await using var doc = await Open(Target());
        await AddPage(doc);

        Assert.Equal(PdfSaveStatus.Success, await doc.SaveAsync(Target()));

        await using var saved = await Open(Target());
        Assert.Equal(5, saved.Pages.Count);
        await doc.UndoAsync();
        Assert.Equal(4, doc.Pages.Count);
    }

    [Theory]
    [InlineData("ky-so.pdf")]
    [InlineData("cam-sua.pdf")]
    public async Task Unedited_file_is_copied_byte_for_byte(string name)
    {
        await using var doc = await Open(Sample(name));

        Assert.Equal(PdfSaveStatus.Success, await doc.SaveAsync(Target()));

        Assert.Equal(File.ReadAllBytes(Sample(name)), File.ReadAllBytes(Target()));
    }

    [Fact]
    public async Task Password_and_restrictions_survive_saving()
    {
        await using (var doc = await Open(Sample("mat-khau.pdf"), "chu456"))
        {
            await doc.RotatePagesAsync([0], 1);
            Assert.Equal(PdfSaveStatus.Success, await doc.SaveAsync(Target("mk.pdf")));
        }

        await using (var doc = await Open(Sample("cam-sua.pdf"), "chu456"))
        {
            await doc.RotatePagesAsync([0], 1);
            Assert.Equal(PdfSaveStatus.Success, await doc.SaveAsync(Target("cs.pdf")));
        }

        Assert.Equal(PdfOpenStatus.PasswordRequired, (await _engine.OpenAsync(Target("mk.pdf"))).Status);
        await using var opened = await Open(Target("mk.pdf"), "mo123");
        await using var restricted = await Open(Target("cs.pdf"));
        await using var owner = await Open(Target("cs.pdf"), "chu456");
        Assert.Equal(new(842, 595), opened.Pages[0]);
        Assert.False(restricted.CanEdit);
        Assert.True(owner.CanEdit);
    }

    [Theory]
    [InlineData(FileShare.None)]
    [InlineData(FileShare.Read)]
    [InlineData(FileShare.ReadWrite)]
    public async Task Target_open_elsewhere_reports_in_use_and_keeps_everything(FileShare share)
    {
        File.WriteAllText(Target(), "cũ");
        await using var doc = await Open(Sample("thuong.pdf"));
        await doc.RotatePagesAsync([0], 1);

        using (new FileStream(Target(), FileMode.Open, FileAccess.Read, share))
        {
            Assert.Equal(PdfSaveStatus.FileInUse, await doc.SaveAsync(Target()));
        }

        Assert.Equal("cũ", File.ReadAllText(Target()));
        Assert.True(doc.HasUnsavedChanges);
        Assert.True(doc.CanUndo);
        Assert.Single(Directory.GetFiles(_dir));
    }

    [Fact]
    public async Task Read_only_target_and_missing_folder_report_failure()
    {
        File.WriteAllText(Target(), "cũ");
        File.SetAttributes(Target(), FileAttributes.ReadOnly);
        await using var doc = await Open(Sample("thuong.pdf"));
        await doc.RotatePagesAsync([0], 1);

        Assert.Equal(PdfSaveStatus.AccessDenied, await doc.SaveAsync(Target()));
        Assert.Equal(PdfSaveStatus.Failed, await doc.SaveAsync(Path.Combine(_dir, "khong-co", "a.pdf")));

        File.SetAttributes(Target(), FileAttributes.Normal);
        Assert.Equal("cũ", File.ReadAllText(Target()));
    }

    [Fact]
    public void Disk_full_while_writing_keeps_old_file()
    {
        File.WriteAllText(Target(), "cũ");

        var status = PdfiumWriter.Save(Target(), output =>
        {
            output.Write(new byte[2_000_000]);
            throw new IOException("đầy", unchecked((int)0x80070070));
        });

        Assert.Equal(PdfSaveStatus.DiskFull, status);
        Assert.Equal("cũ", File.ReadAllText(Target()));
        Assert.Single(Directory.GetFiles(_dir));
    }

    [Fact]
    public async Task Error_inside_native_write_is_reported()
    {
        await using var doc = await Open(Sample("thuong.pdf"));

        await doc.ExecuteAsync(new WriteToFullDisk());
    }

    private sealed class Broken : PdfiumEdit
    {
        public override void Apply(IntPtr document) => throw new IOException("hỏng");

        public override void Revert(IntPtr document) => throw new NotSupportedException();
    }

    private sealed class WriteToFullDisk : PdfiumEdit
    {
        public override void Apply(IntPtr document) =>
            Assert.Throws<IOException>(() => PdfiumWriter.WriteDocument(document, new FullStream()));

        public override void Revert(IntPtr document)
        {
        }
    }

    private sealed class FullStream : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => 0;
        public override long Position { get; set; }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new IOException("đầy", unchecked((int)0x80070070));
    }
}
