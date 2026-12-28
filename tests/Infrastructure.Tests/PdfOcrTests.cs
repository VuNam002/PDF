using System.Diagnostics;
using PdfTricc.Application.Common.Export;
using PdfTricc.Application.Common.Interfaces;
using PdfTricc.Application.Common.Models;
using PdfTricc.Application.Common.Ocr;
using PdfTricc.Infrastructure.Ocr;
using PdfTricc.Infrastructure.Pdf;

namespace PdfTricc.Infrastructure.Tests;

/// <summary>Nhận dạng chữ trong ảnh scan. scan.pdf: trang sạch, trang nghiêng và tối một bên, trang xoay, trang có chữ thật đè lên, trang tiếng Anh.</summary>
public sealed class PdfOcrTests : IDisposable
{
    private static readonly string[] Vietnamese =
    [
        "CỘNG HÒA XÃ HỘI CHỦ NGHĨA VIỆT NAM",
        "Độc lập - Tự do - Hạnh phúc",
        "Căn cứ nhu cầu thực tế và khả năng đáp ứng của hai bên, chúng tôi gồm có:",
        "Bên A: Công ty Trách nhiệm hữu hạn Xây dựng Trường Thịnh",
        "Địa chỉ: 45 Nguyễn Huệ, phường Bến Nghé, quận 1, Thành phố Hồ Chí Minh",
        "Người đại diện: Ông Lưu Quỳnh Đức, chức vụ: Giám đốc kỹ thuật",
        "Điều 1. Bên B cung cấp phần mềm quản lý kho, hướng dẫn sử dụng và bảo hành",
        "trong thời hạn mười hai tháng kể từ ngày nghiệm thu bàn giao.",
        "Tổng giá trị hợp đồng là 250.000.000 đồng, đã bao gồm thuế giá trị gia tăng.",
    ];

    private readonly PdfiumEngine _engine = new();
    private readonly TesseractOcr _ocr = new();
    private readonly string? _keep = Environment.GetEnvironmentVariable("KEEP_OCR_PDF"); // thư mục giữ lại file ra để thử bằng phần mềm khác
    private readonly string _dir = Directory.CreateTempSubdirectory("pdftricc").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static string Sample(string name) => Path.Combine(AppContext.BaseDirectory, "TestData", name);

    private async Task<IPdfDocument> Open(string path)
    {
        var result = await _engine.OpenAsync(path);
        Assert.Equal(PdfOpenStatus.Success, result.Status);
        return result.Document!;
    }

    private async Task Recognize(IPdfDocument doc, OcrLanguage language, params int[] pages)
    {
        var read = await OcrPages.ReadAsync(doc, pages, _ocr, language);
        Assert.Empty(await doc.SetHiddenTextAsync(read));
    }

    private static string[] Words(IEnumerable<string> lines) => string.Join(' ', lines).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Phần từ đúng cả dấu, theo đúng thứ tự.</summary>
    private static double Accuracy(string[] expected, string[] actual)
    {
        var best = new int[expected.Length + 1, actual.Length + 1];
        for (var i = 1; i <= expected.Length; i++)
        {
            for (var j = 1; j <= actual.Length; j++)
            {
                best[i, j] = expected[i - 1] == actual[j - 1] ? best[i - 1, j - 1] + 1 : Math.Max(best[i - 1, j], best[i, j - 1]);
            }
        }

        return (double)best[expected.Length, actual.Length] / expected.Length;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task Vietnamese_scan_becomes_searchable(int page)
    {
        await using var doc = await Open(Sample("scan.pdf"));
        Assert.True((await doc.ReadTextAsync(page)).IsPicture);
        var before = await doc.RenderAsync(page, 900);

        await Recognize(doc, OcrLanguage.Vietnamese, page);

        var hidden = (await doc.ReadTextAsync(page)).Hidden;
        var accuracy = Accuracy(Words(Vietnamese), Words(hidden.Select(l => l.Text)));
        Assert.True(accuracy >= 0.93, $"{accuracy:P1}: {string.Join(" | ", hidden.Select(l => l.Text))}");
        Assert.Equal(before, await doc.RenderAsync(page, 900)); // nhìn không đổi một điểm ảnh nào
    }

    [Fact]
    public async Task Found_text_lies_on_the_picture()
    {
        await using var doc = await Open(Sample("scan.pdf"));
        await Recognize(doc, OcrLanguage.Vietnamese, 0, 1, 2);
        foreach (var page in new[] { 0, 1, 2 })
        {
            // Dòng thứ 7 vẽ ở x = 160, y = 200 + 70 * 6 trên ảnh 200 dpi.
            var match = Assert.Single(await doc.FindTextAsync(page, new PdfFind("phần mềm", false, false, false)));
            Assert.True(match.IsHidden);
            var area = match.Bounds;
            var paper = await doc.CaptureAsync(page, area with { X = area.X - 1, Width = area.Width + 2 }, 150);
            var ink = Enumerable.Range(0, paper.Width * paper.Height).Count(i => paper.Pixels[i * 4] < 110) / (double)(paper.Width * paper.Height);
            Assert.True(ink > 0.08, $"trang {page + 1}: khung {area} không nằm trên chữ, mực {ink:P0}");
            Assert.InRange(area.Y, 220, 240);
            Assert.InRange(area.Width, 40, 70);
        }
    }

    [Fact]
    public async Task Text_layer_survives_saving_and_adds_little()
    {
        await using var doc = await Open(Sample("scan.pdf"));
        await Recognize(doc, OcrLanguage.Vietnamese, 0, 1, 2, 3);
        var path = Path.Combine(_dir, "ra.pdf");
        Assert.Equal(PdfSaveStatus.Success, await doc.SaveAsync(path));
        if (_keep is not null)
        {
            File.Copy(path, Path.Combine(_keep, "ocr.pdf"), overwrite: true);
        }

        await using var again = await Open(path);
        for (var page = 0; page < 4; page++)
        {
            Assert.Equal((await doc.ReadTextAsync(page)).Hidden.Select(l => l.Text), (await again.ReadTextAsync(page)).Hidden.Select(l => l.Text));
        }

        var added = new FileInfo(path).Length - new FileInfo(Sample("scan.pdf")).Length;
        Assert.True(added < 150_000, $"nặng thêm {added / 1000} KB");
    }

    [Fact]
    public async Task Reading_again_replaces_and_undo_removes()
    {
        await using var doc = await Open(Sample("scan.pdf"));
        await Recognize(doc, OcrLanguage.Vietnamese, 0);
        var once = (await doc.ReadTextAsync(0)).Hidden.Select(l => l.Text).ToList();
        await Recognize(doc, OcrLanguage.Vietnamese, 0);
        Assert.Equal(once, (await doc.ReadTextAsync(0)).Hidden.Select(l => l.Text));
        await doc.UndoAsync();
        Assert.Equal(once, (await doc.ReadTextAsync(0)).Hidden.Select(l => l.Text));
        await doc.UndoAsync();
        Assert.Empty((await doc.ReadTextAsync(0)).Hidden);
        Assert.False(doc.HasUnsavedChanges);
        await doc.RedoAsync();
        Assert.Equal(once, (await doc.ReadTextAsync(0)).Hidden.Select(l => l.Text));
    }

    [Fact]
    public async Task Real_text_on_a_scan_stays_editable_and_is_not_doubled()
    {
        await using var doc = await Open(Sample("scan.pdf"));
        await Recognize(doc, OcrLanguage.Vietnamese, 3);
        var text = await doc.ReadTextAsync(3);
        Assert.Equal(["Trang bốn"], text.Lines.Select(l => l.Text));
        Assert.DoesNotContain(text.Hidden, l => l.Text.Contains("bốn"));
        Assert.Contains("Trang bốn", TextExport.ToText([text.WithHidden()]));
        Assert.Contains("Độc lập", TextExport.ToText([text.WithHidden()]));
    }

    [Fact]
    public async Task English_scan_reads_with_English()
    {
        await using var doc = await Open(Sample("scan.pdf"));
        await Recognize(doc, OcrLanguage.English, 4);
        Assert.Equal(
        [
            "This agreement is made between the supplier and the customer.",
            "The supplier shall deliver all software modules within sixty working days.",
            "Any change request must be approved in writing by both project managers.",
        ], (await doc.ReadTextAsync(4)).Hidden.Select(l => l.Text));
    }

    [Fact]
    public async Task Pictures_become_a_new_searchable_file()
    {
        await using var scan = await Open(Sample("scan.pdf"));
        var pictures = new List<PdfPicture>();
        foreach (var page in new[] { 0, 2 })
        {
            pictures.Add(await scan.CaptureAsync(page, new PdfRect(0, 0, 595, 842), 150));
        }

        await using var doc = await _engine.CreateAsync(Path.Combine(_dir, "anh.pdf"), pictures);
        Assert.Equal(2, doc.Pages.Count);
        Assert.Equal(595, doc.Pages[0].Width, 0);
        await Recognize(doc, OcrLanguage.Vietnamese, 0, 1);
        Assert.Contains((await doc.ReadTextAsync(1)).Hidden, l => l.Text.Contains("Nguyễn Huệ"));
    }

    /// <summary>Ảnh chụp giấy tờ hay nằm ngang hoặc lộn ngược.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task Sideways_page_is_read_and_text_lies_on_it(int turns)
    {
        await using var scan = await Open(Sample("scan.pdf"));
        var picture = await scan.CaptureAsync(0, new PdfRect(0, 0, 595, 842), 175);
        for (var i = 0; i < turns; i++)
        {
            picture = Turn(picture);
        }

        await using var doc = await _engine.CreateAsync(Path.Combine(_dir, "ngang.pdf"), [picture]);
        await Recognize(doc, OcrLanguage.Vietnamese, 0);

        var text = TextExport.ToText([(await doc.ReadTextAsync(0)).WithHidden()]);
        var accuracy = Accuracy(Words(Vietnamese), Words([text]));
        Assert.True(accuracy >= 0.93, $"{accuracy:P1}: {text}");
        var area = Assert.Single(await doc.FindTextAsync(0, new PdfFind("phần mềm", false, false, false))).Bounds;
        Assert.InRange(turns % 2 == 0 ? area.Width : area.Height, 40, 70);
        Assert.InRange(turns switch { 1 => 595 * 842 / 595.0 - area.Right, 2 => 842 - area.Bottom, _ => area.X }, 218, 242);
        var paper = await doc.CaptureAsync(0, area, 150);
        var ink = Enumerable.Range(0, paper.Width * paper.Height).Count(i => paper.Pixels[i * 4] < 110) / (double)(paper.Width * paper.Height);
        Assert.True(ink > 0.08, $"khung {area} không nằm trên chữ, mực {ink:P0}");
    }

    /// <summary>Một góc vuông theo chiều kim đồng hồ.</summary>
    private static PdfPicture Turn(PdfPicture picture)
    {
        var pixels = new byte[picture.Pixels.Length];
        for (var y = 0; y < picture.Height; y++)
        {
            for (var x = 0; x < picture.Width; x++)
            {
                picture.Pixels.AsSpan(4 * (y * picture.Width + x), 4).CopyTo(pixels.AsSpan(4 * (x * picture.Height + picture.Height - 1 - y)));
            }
        }

        return picture with { Pixels = pixels, Width = picture.Height, Height = picture.Width, Jpeg = null, Bounds = new PdfRect(0, 0, picture.Bounds.Height, picture.Bounds.Width) };
    }

    [Fact]
    public async Task Cancelling_the_writing_changes_nothing()
    {
        await using var doc = await Open(Sample("scan.pdf"));
        var read = await OcrPages.ReadAsync(doc, [0, 1], _ocr, OcrLanguage.Vietnamese);
        using var cancel = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => doc.SetHiddenTextAsync(read, _ => cancel.Cancel(), cancel.Token));
        Assert.False(doc.CanUndo);
        Assert.Empty((await doc.ReadTextAsync(0)).Hidden);
        await doc.SetHiddenTextAsync(read);
        Assert.NotEmpty((await doc.ReadTextAsync(1)).Hidden);
    }

    [Fact]
    public async Task Blank_and_text_pages_are_left_alone()
    {
        await using var blank = await _engine.CreateAsync(Path.Combine(_dir, "trang.pdf"));
        Assert.Empty(Assert.Single(await OcrPages.ReadAsync(blank, [0], _ocr, OcrLanguage.Vietnamese)).Lines);
        await using var text = await Open(Sample("thuong.pdf"));
        Assert.False((await text.ReadTextAsync(0)).IsPicture);
    }

    [Fact]
    public async Task Cancelling_stops_early()
    {
        await using var doc = await Open(Sample("scan.pdf"));
        using var cancel = new CancellationTokenSource();
        var clock = Stopwatch.StartNew();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            OcrPages.ReadAsync(doc, [.. Enumerable.Repeat(0, 200)], _ocr, OcrLanguage.Vietnamese, _ => cancel.Cancel(), cancel.Token));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(15));
    }
}
