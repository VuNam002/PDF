using System.IO.Compression;
using PdfTricc.Application.Common.Export;
using PdfTricc.Application.Common.Interfaces;
using PdfTricc.Application.Common.Models;
using PdfTricc.Application.Common.Word;
using PdfTricc.Infrastructure.Pdf;

namespace PdfTricc.Infrastructure.Tests;

/// <summary>Các chức năng kiểu Word: tìm thay, đổi kiểu nhiều dòng, vẽ hình, số trang, hình mờ, ghi chú, liên kết, trang trắng, xuất.</summary>
public sealed class PdfiumMarkupTests : IDisposable
{
    private readonly PdfiumEngine _engine = new();
    private readonly string _dir = Directory.CreateTempSubdirectory("pdftricc").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private async Task<IPdfDocument> Open(string file = "thuong.pdf")
    {
        var result = await _engine.OpenAsync(Path.IsPathRooted(file) ? file : Path.Combine(AppContext.BaseDirectory, "TestData", file));
        Assert.Equal(PdfOpenStatus.Success, result.Status);
        return result.Document!;
    }

    private async Task<IPdfDocument> Reopen(IPdfDocument doc)
    {
        var path = Path.Combine(_dir, $"{Guid.NewGuid():N}.pdf");
        Assert.Equal(PdfSaveStatus.Success, await doc.SaveAsync(path));
        var saved = await Open(path);
        Assert.Equal(doc.Pages.Count, saved.Pages.Count);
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

    private static async Task<string[]> Lines(IPdfDocument doc, int page) => [.. (await doc.ReadTextAsync(page)).Lines.Select(l => l.Text)];

    private static async Task<(byte B, byte G, byte R)> Pixel(IPdfDocument doc, int page, double x, double y)
    {
        var p = (await doc.CaptureAsync(page, new PdfRect(x, y, 1, 1), 72)).Pixels;
        return (p[0], p[1], p[2]);
    }

    private static async Task<PdfPageItem> FirstText(IPdfDocument doc, int page = 0) => (await doc.ReadItemsAsync(page)).First(i => i.Kind == PdfItemKind.Text);

    [Theory]
    [InlineData("hợp đồng", false, false, false, 1)]
    [InlineData("hop dong", false, false, false, 0)]
    [InlineData("HOP DONG", false, false, true, 1)]
    [InlineData("TRANG", true, false, false, 0)]
    [InlineData("văn", false, true, false, 1)]
    [InlineData("vă", false, true, false, 0)]
    public async Task Find_follows_the_chosen_options(string text, bool matchCase, bool word, bool bare, int expected)
    {
        await using var doc = await Open();
        var found = await doc.FindTextAsync(1, new PdfFind(text, matchCase, word, bare));
        Assert.Equal(expected, found.Count);
        Assert.False(doc.CanUndo);
    }

    [Fact]
    public async Task Found_place_covers_the_word()
    {
        await using var doc = await Open();
        var match = Assert.Single(await doc.FindTextAsync(0, new PdfFind("công văn")));
        var line = (await doc.ReadTextAsync(0)).Lines[0];
        Assert.Equal("công văn", line.Text.Substring(match.Start, match.Length));
        Assert.InRange(match.Bounds.X, line.X + 0.35 * line.Width, line.X + 0.6 * line.Width);
        Assert.InRange(match.Bounds.Width, 45, 75);
    }

    [Fact]
    public async Task Replace_everywhere_is_one_undo_step()
    {
        await using var doc = await Open();
        var before = await doc.RenderAsync(2, 800);
        var find = new PdfFind("hop dong", IgnoreAccents: true);
        var result = await doc.RewriteTextAsync([0, 1, 2], null, (_, l) => find.In(l.Text).Any() ? new PdfTextRewrite(find.Replace(l.Text, "phụ lục"), PdfTextChange.None) : null, PdfTextFit.Shrink);
        Assert.Equal((3, 0), (result.Changed, result.Failed));
        Assert.Equal("Trang 3: phụ lục, công văn tiếng Việt", Assert.Single(await Lines(doc, 2)));
        await using (var saved = await Reopen(doc))
        {
            Assert.Equal("Trang 1: phụ lục, công văn tiếng Việt", Assert.Single(await Lines(saved, 0)));
        }

        await doc.UndoAsync();
        Assert.False(doc.CanUndo);
        AssertSame(before!, (await doc.RenderAsync(2, 800))!, 0);
        await doc.RedoAsync();
        Assert.Contains("phụ lục", (await Lines(doc, 0))[0]);
    }

    [Fact]
    public async Task Many_lines_on_one_page_change_together_and_stay_selected()
    {
        await using var doc = await Open("chu.pdf");
        var texts = await Lines(doc, 0);
        var items = (await doc.ReadItemsAsync(0)).Where(i => i.Kind == PdfItemKind.Text).ToList();
        var result = await doc.RewriteTextAsync([0], items, (_, l) => new PdfTextRewrite(l.Text, new PdfTextChange(Color: 0xFF0000, Bold: true)), PdfTextFit.Shrink);
        Assert.Equal((items.Count, 0), (result.Changed, result.Failed));
        Assert.Equal(items.Count, result.Items.Count);
        var after = (await doc.ReadTextAsync(0)).Lines;
        Assert.Equal(texts.Order(), after.Select(l => l.Text).Order());
        Assert.All(after, l => Assert.Equal((0xFF0000, true), (l.Style.Color, l.Style.Bold)));
        await using (await Reopen(doc))
        {
        }

        await doc.UndoAsync();
        Assert.False(doc.CanUndo);
        Assert.Equal(texts, await Lines(doc, 0));
    }

    [Fact]
    public async Task Too_long_line_changes_nothing_until_a_fit_is_chosen()
    {
        await using var doc = await Open();
        PdfTextRewrite Big(int page, PdfTextLine line) => new(line.Text, new PdfTextChange(Size: 40));
        var result = await doc.RewriteTextAsync([0], [await FirstText(doc)], Big, PdfTextFit.Ask);
        Assert.Equal((PdfTextStatus.Overflow, 0), (result.Problem, result.Changed));
        Assert.False(doc.CanUndo);
        result = await doc.RewriteTextAsync([0], [await FirstText(doc)], Big, PdfTextFit.Wrap);
        Assert.Equal(1, result.Changed);
        Assert.True(result.Items.Count > 1);
    }

    [Theory]
    [InlineData(PdfShapeKind.Rectangle)]
    [InlineData(PdfShapeKind.Ellipse)]
    [InlineData(PdfShapeKind.Line)]
    [InlineData(PdfShapeKind.Arrow)]
    [InlineData(PdfShapeKind.Pen)]
    [InlineData(PdfShapeKind.Table)]
    public async Task Shape_can_be_drawn_picked_moved_and_undone_even_on_a_turned_page(PdfShapeKind kind)
    {
        await using var doc = await Open();
        await doc.RotatePagesAsync([0], 1);
        var before = (await doc.RenderAsync(0, 800))!;
        var shape = new PdfShape(kind, [new PdfPoint(300, 400), new PdfPoint(350, 420), new PdfPoint(400, 460)]) { Stroke = 0x0000FF, Width = 3, Rows = 2, Columns = 2 };
        Assert.True(await doc.AddShapesAsync(0, [shape]));
        var item = (await doc.ReadItemsAsync(0)).Single(i => i.Kind == PdfItemKind.Shape && i.IsAt(kind == PdfShapeKind.Ellipse ? 350 : 300, 400));
        Assert.InRange(item.Bounds.X, 290, 301);
        Assert.InRange(item.Bounds.Bottom, 458, 470);
        Assert.Equal(kind == PdfShapeKind.Table, item.IsAt(320, 430)); // bấm giữa hình rỗng không trúng, trừ đường kẻ giữa bảng
        var to = item.Bounds with { X = 100, Y = 200 };
        Assert.True(await doc.TransformItemsAsync(0, [item], item.Bounds, to));
        Assert.Contains(await doc.ReadItemsAsync(0), i => i.Kind == PdfItemKind.Shape && Math.Abs(i.Bounds.X - 100) < 1 && Math.Abs(i.Bounds.Y - 200) < 1);
        await using (await Reopen(doc))
        {
        }

        await doc.UndoAsync();
        await doc.UndoAsync();
        AssertSame(before, (await doc.RenderAsync(0, 800))!, 0);
    }

    [Fact]
    public async Task Highlight_keeps_the_text_readable()
    {
        await using var doc = await Open();
        var line = (await doc.ReadTextAsync(0)).Lines[0];
        var area = new PdfRect(line.X, line.Y, line.Width, line.Height);
        static int Dark(PdfPicture p) => Enumerable.Range(0, p.Pixels.Length / 4).Count(i => p.Pixels[i * 4 + 2] < 100);
        var ink = Dark(await doc.CaptureAsync(0, area, 144));
        Assert.True(await doc.AddShapesAsync(0, [PdfShape.Box(PdfShapeKind.Rectangle, area) with { Stroke = null, Fill = 0xFFFF00, Multiply = true }]));
        Assert.Equal((0, 255, 255), await Pixel(doc, 0, line.X + 1, line.Y + 1));
        Assert.Equal(ink, Dark(await doc.CaptureAsync(0, area, 144)));
        await using var saved = await Reopen(doc);
        Assert.Equal((0, 255, 255), await Pixel(saved, 0, line.X + 1, line.Y + 1));
    }

    [Fact]
    public async Task Items_are_arranged_and_turned_in_single_steps()
    {
        await using var doc = await Open("hinh.pdf");
        var images = (await doc.ReadItemsAsync(0)).Where(i => i.Kind == PdfItemKind.Image).ToList();
        Assert.True(await doc.ArrangeItemsAsync(0, [.. images.Select(i => (i, i.Bounds with { X = 50 }))]));
        Assert.Equal(images.Count, (await doc.ReadItemsAsync(0)).Count(i => i.Kind == PdfItemKind.Image && Math.Abs(i.Bounds.X - 50) < 0.5));
        await doc.UndoAsync();
        Assert.False(doc.CanUndo);
        Assert.True(await doc.RotateItemsAsync(0, [images[0]], 1));
        var turned = (await doc.ReadItemsAsync(0)).Where(i => i.Kind == PdfItemKind.Image).ToList();
        Assert.Contains(turned, i => Math.Abs(i.Bounds.Width - images[0].Bounds.Height) < 0.5 && Math.Abs(i.Bounds.Height - images[0].Bounds.Width) < 0.5);
        await using (await Reopen(doc))
        {
        }
    }

    [Theory]
    [InlineData(PdfItemKind.Image)]
    [InlineData(PdfItemKind.Text)]
    public async Task Undone_move_is_also_undone_in_the_saved_file(PdfItemKind kind)
    {
        await using var doc = await Open("hinh.pdf");
        var before = (await doc.RenderAsync(0, 800))!;
        foreach (var item in (await doc.ReadItemsAsync(0)).Where(i => i.Kind == kind))
        {
            Assert.True(await doc.TransformItemsAsync(0, [item], item.Bounds, item.Bounds with { X = 40, Y = 300 }));
            await doc.UndoAsync();
        }

        await doc.RotatePagesAsync([1], 1); // để phải ghi lại file
        await using var saved = await Reopen(doc);
        AssertSame(before, (await saved.RenderAsync(0, 800))!);
    }

    private static PdfPageMark Number(int page, PdfPageSize size) => new([new PdfStamp($"Trang {page + 1}/3", new PdfTextStyle("Times New Roman", 11, false, false, 0), PdfSide.Center, PdfLevel.Bottom)], []);

    [Fact]
    public async Task Page_numbers_are_replaced_and_removed_even_after_reopening()
    {
        await using var doc = await Open();
        await doc.RotatePagesAsync([1], 1);
        Assert.Equal(new PdfMarkResult(3, 0), await doc.MarkPagesAsync(PdfMarkKind.PageNumber, [0, 1, 2], Number));
        for (var i = 0; i < 3; i++)
        {
            var line = (await doc.ReadTextAsync(i)).Lines.Single(l => l.Text == $"Trang {i + 1}/3");
            Assert.Equal(doc.Pages[i].Width / 2, line.X + line.Width / 2, 0);
            Assert.InRange(line.Y, doc.Pages[i].Height - 45, doc.Pages[i].Height - 28);
        }

        await using var saved = await Reopen(doc);
        await saved.MarkPagesAsync(PdfMarkKind.PageNumber, [0, 1, 2], (i, s) => i == 0 ? null : Number(i + 4, s));
        Assert.Single(await Lines(saved, 0));
        Assert.Contains("Trang 6/3", await Lines(saved, 1));
        Assert.DoesNotContain("Trang 2/3", await Lines(saved, 1));
        await saved.UndoAsync();
        Assert.Contains("Trang 1/3", await Lines(saved, 0));
        Assert.Contains("Trang 2/3", await Lines(saved, 1));
        await doc.UndoAsync();
        Assert.Single(await Lines(doc, 0));
    }

    [Fact]
    public async Task Watermark_and_border_do_not_disturb_other_marks()
    {
        await using var doc = await Open();
        await doc.MarkPagesAsync(PdfMarkKind.PageNumber, [0], Number);
        await doc.MarkPagesAsync(PdfMarkKind.Watermark, [0], (_, _) => new PdfPageMark([new PdfStamp("BẢN NHÁP", new PdfTextStyle("Tahoma", 500, true, true, 0xFF0000), PdfSide.Center, PdfLevel.Middle) { Angle = 45, Opacity = 0.3 }], []));
        await doc.MarkPagesAsync(PdfMarkKind.Border, [0], (_, s) => new PdfPageMark([], [PdfShape.Box(PdfShapeKind.Rectangle, new PdfRect(20, 20, s.Width - 40, s.Height - 40)) with { Width = 4 }]));
        Assert.Equal((0, 0, 0), await Pixel(doc, 0, 20, 400));
        var mark = (await doc.ReadTextAsync(0)).Lines.Single(l => l.Text == "BẢN NHÁP");
        Assert.InRange(mark.X, 0, 100);
        Assert.InRange(mark.X + mark.Width, 495, 595);
        await using var saved = await Reopen(doc);
        await saved.MarkPagesAsync(PdfMarkKind.Watermark, [0, 1, 2], (_, _) => null);
        Assert.DoesNotContain("BẢN NHÁP", await Lines(saved, 0));
        Assert.Contains("Trang 1/3", await Lines(saved, 0));
        Assert.Equal((0, 0, 0), await Pixel(saved, 0, 20, 400));
    }

    [Fact]
    public async Task Character_without_a_font_stops_the_whole_job()
    {
        await using var doc = await Open();
        var result = await doc.MarkPagesAsync(PdfMarkKind.HeaderFooter, [0, 1], (_, _) => new PdfPageMark([new PdfStamp("A\u1A5B", new PdfTextStyle("Arial", 11, false, false, 0), PdfSide.Left, PdfLevel.Top)], []));
        Assert.Equal("\u1A5B", result.MissingGlyph);
        Assert.False(doc.CanUndo);
    }

    [Fact]
    public async Task Blank_and_copied_pages_go_where_asked()
    {
        await using var doc = await Open();
        var count = doc.Pages.Count;
        await doc.InsertBlankPageAsync(1, new PdfPageSize(842, 595));
        Assert.Equal((count + 1, 842), (doc.Pages.Count, Math.Round(doc.Pages[1].Width)));
        await doc.DuplicatePagesAsync([0, 2], 3);
        Assert.Equal(count + 3, doc.Pages.Count);
        AssertSame((await doc.RenderAsync(0, 600))!, (await doc.RenderAsync(3, 600))!);
        AssertSame((await doc.RenderAsync(2, 600))!, (await doc.RenderAsync(4, 600))!);

        // Bản sao độc lập với trang gốc.
        await doc.DeleteItemsAsync(3, [await FirstText(doc, 3)]);
        Assert.Empty(await Lines(doc, 3));
        Assert.Single(await Lines(doc, 0));
        Assert.True((await doc.AddTextAsync(1, 100, 100, "Trang mới", new PdfTextStyle("Arial", 12, false, false, 0))).Status == PdfTextStatus.Success);
        await using (await Reopen(doc))
        {
        }

        for (var i = 0; i < 4; i++)
        {
            await doc.UndoAsync();
        }

        Assert.Equal(count, doc.Pages.Count);
        Assert.False(doc.CanUndo);
    }

    [Fact]
    public async Task Copied_form_page_looks_the_same()
    {
        await using var doc = await Open("bieu-mau.pdf");
        await doc.DuplicatePagesAsync([0], 1);
        AssertSame((await doc.RenderAsync(0, 600))!, (await doc.RenderAsync(1, 600))!, 400); // khử răng cưa hơi khác khi ô nhập thành nội dung thường
    }

    [Fact]
    public async Task Notes_can_be_added_changed_deleted_and_kept_in_the_file()
    {
        await using var doc = await Open();
        await doc.RotatePagesAsync([0], 1);
        await doc.AddNoteAsync(0, 300, 200, "Kiểm tra lại số tiền");
        var note = Assert.Single(await doc.ReadNotesAsync(0));
        Assert.Equal((300, 200, true, "Kiểm tra lại số tiền"), (Math.Round(note.Bounds.X), Math.Round(note.Bounds.Y), note.CanChange, note.Text));
        var (b, g, r) = await Pixel(doc, 0, 303, 203);
        Assert.True(r > 200 && g > 150 && b < 120);
        await doc.AddNoteAsync(0, 400, 200, "Thứ hai");
        await doc.ChangeNoteAsync(0, note, "Đã sửa");
        await using (var saved = await Reopen(doc))
        {
            Assert.Equal(["Thứ hai", "Đã sửa"], (await saved.ReadNotesAsync(0)).Select(n => n.Text));
        }

        await doc.ChangeNoteAsync(0, note, null);
        Assert.Equal("Thứ hai", Assert.Single(await doc.ReadNotesAsync(0)).Text);
        for (var i = 0; i < 3; i++)
        {
            await doc.UndoAsync();
        }

        Assert.Equal("Kiểm tra lại số tiền", Assert.Single(await doc.ReadNotesAsync(0)).Text);
        await doc.UndoAsync();
        Assert.Empty(await doc.ReadNotesAsync(0));
    }

    [Fact]
    public async Task Link_is_written_with_its_underline()
    {
        await using var doc = await Open();
        var item = await FirstText(doc);
        Assert.True(await doc.AddLinkAsync(0, [item.Bounds], "https://example.com/a", [new PdfShape(PdfShapeKind.Line, [new PdfPoint(item.Bounds.X, item.Bounds.Bottom), new PdfPoint(item.Bounds.Right, item.Bounds.Bottom)])]));
        var path = Path.Combine(_dir, "lien-ket.pdf");
        await doc.SaveAsync(path);
        Assert.Contains("https://example.com/a", System.Text.Encoding.Latin1.GetString(await File.ReadAllBytesAsync(path)));
        await doc.UndoAsync();
        Assert.False(doc.CanUndo);
    }

    [Fact]
    public async Task Jpeg_goes_in_as_it_is()
    {
        // Ảnh JPEG 1x1 nhỏ nhất, màu xám.
        var jpeg = Convert.FromBase64String("/9j/4AAQSkZJRgABAQEASABIAAD/2wBDAP//////////////////////////////////////////////////////////////////////////////////////wgALCAABAAEBAREA/8QAFBABAAAAAAAAAAAAAAAAAAAAAP/aAAgBAQABPxA=");
        await using var doc = await Open();
        var clip = await doc.CopyPictureAsync(0, new PdfPicture(1, 1, [], new PdfRect(300, 300, 100, 100)) { Jpeg = jpeg });
        Assert.NotNull(await doc.PasteAsync([0], clip));
        await using (await Reopen(doc))
        {
        }
    }

    [Fact]
    public async Task Pages_are_exported_without_marking_the_file_as_saved()
    {
        await using var doc = await Open();
        await doc.MovePagesAsync([2], 0);
        var parts = new (string, IReadOnlyList<int>)[] { (Path.Combine(_dir, "a.pdf"), [0]), (Path.Combine(_dir, "b.pdf"), [1, 2]) };
        Assert.Equal(PdfSaveStatus.Success, await doc.ExportPagesAsync(parts));
        Assert.True(doc.HasUnsavedChanges);
        await using var a = await Open(parts[0].Item1);
        await using var b = await Open(parts[1].Item1);
        Assert.StartsWith("Trang 3", Assert.Single(await Lines(a, 0)));
        Assert.Equal(2, b.Pages.Count);
        Assert.StartsWith("Trang 1", Assert.Single(await Lines(b, 0)));
    }

    [Fact]
    public async Task Text_is_exported_row_by_row_and_to_word()
    {
        await using var doc = await Open("chu.pdf");
        var page = await doc.ReadTextAsync(0);
        var text = TextExport.ToText([page]);
        Assert.All(page.Lines, l => Assert.Contains(l.Text, text));
        Assert.Contains('\t', text); // các ô cùng hàng của bảng
        using var file = new MemoryStream();
        TextExport.WriteDocx(file, [page, page], [doc.Pages[0], doc.Pages[0]]);
        using var zip = new ZipArchive(file, ZipArchiveMode.Read);
        var xml = System.Xml.Linq.XDocument.Load(zip.GetEntry("word/document.xml")!.Open());
        Assert.Contains(page.Lines[0].Text, xml.Root!.Value);
        Assert.Single(xml.Descendants(), e => e.Name.LocalName == "pageBreakBefore");
    }

    [Fact]
    public async Task Text_is_exported_to_excel_with_one_sheet_per_page()
    {
        await using var doc = await Open("chu.pdf");
        var page = await doc.ReadTextAsync(0);
        Assert.Contains(ExcelExport.Table(page), r => r.Select(c => c.Column).Distinct().Count() > 1);
        using var file = new MemoryStream();
        ExcelExport.WriteXlsx(file, [page, page]);
        using var zip = new ZipArchive(file, ZipArchiveMode.Read);
        Assert.All(zip.Entries, e =>
        {
            using var stream = e.Open();
            System.Xml.Linq.XDocument.Load(stream);
        });
        Assert.NotNull(zip.GetEntry("xl/worksheets/sheet2.xml"));
        using var sheet = zip.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        Assert.Contains(page.Lines[0].Text, System.Xml.Linq.XDocument.Load(sheet).Root!.Value);
    }

    [Theory]
    [InlineData("bieu-mau.pdf")] // không hai dòng nào bắt đầu thẳng nhau
    [InlineData("hinh.pdf")]
    [InlineData("thuong.pdf")]
    public async Task Any_layout_can_be_read_for_word(string file)
    {
        await using var doc = await Open(file);
        var layouts = new List<PdfPageLayout>();
        for (var i = 0; i < doc.Pages.Count; i++)
        {
            layouts.Add(await doc.ReadLayoutAsync(i));
        }

        Assert.Equal(doc.Pages.Count, DocumentReader.Read(layouts, []).Pages.Count);
    }

    [Fact]
    public async Task Sheets_are_named_after_their_page_numbers()
    {
        await using var doc = await Open("chu.pdf");
        using var file = new MemoryStream();
        ExcelExport.WriteXlsx(file, [await doc.ReadTextAsync(4), await doc.ReadTextAsync(5)], firstPage: 5);
        using var zip = new ZipArchive(file, ZipArchiveMode.Read);
        using var workbook = zip.GetEntry("xl/workbook.xml")!.Open();
        Assert.Equal(["Trang 5", "Trang 6"], System.Xml.Linq.XDocument.Load(workbook).Descendants().Where(e => e.Name.LocalName == "sheet").Select(e => e.Attribute("name")!.Value));
    }

    [Theory]
    [InlineData("12", 12, "0")]
    [InlineData("-3,75", -3.75, "0.00")]
    [InlineData("0.125", 0.125, "0.000")]
    [InlineData("1.234.567", 1234567, "#,##0")]
    [InlineData("1.234,5", 1234.5, "#,##0.0")]
    [InlineData("1,234,567.80", 1234567.8, "#,##0.00")]
    public void Clear_numbers_become_numbers(string text, double value, string format) => Assert.Equal((value, format), ExcelExport.Number(text));

    [Theory]
    [InlineData("1.234")] // một nghìn hay một phẩy?
    [InlineData("007")]
    [InlineData("25/12/2026")]
    [InlineData("1234567890123456")]
    [InlineData("D10")]
    public void Unclear_numbers_stay_text(string text) => Assert.Null(ExcelExport.Number(text));

    [Fact]
    public async Task Info_can_be_read()
    {
        await using var doc = await Open();
        Assert.NotNull((await doc.ReadInfoAsync()).Title);
    }
}
