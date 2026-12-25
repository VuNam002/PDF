using PdfTricc.Application.Common.Interfaces;
using PdfTricc.Application.Common.Models;
using PdfTricc.Infrastructure.Pdf;

namespace PdfTricc.Infrastructure.Tests;

/// <summary>UC02: sửa chữ, đổi kiểu, thêm chữ. Các trang của chu.pdf được mô tả trong tools/make_test_pdfs.py.</summary>
public sealed class PdfiumTextTests : IDisposable
{
    private readonly PdfiumEngine _engine = new();
    private readonly string _dir = Directory.CreateTempSubdirectory("pdftricc").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private async Task<IPdfDocument> Open(string? path = null)
    {
        var result = await _engine.OpenAsync(path ?? Path.Combine(AppContext.BaseDirectory, "TestData", "chu.pdf"));
        Assert.Equal(PdfOpenStatus.Success, result.Status);
        return result.Document!;
    }

    private static async Task<PdfTextLine> Line(IPdfDocument doc, int page, string containing)
    {
        var lines = (await doc.ReadTextAsync(page)).Lines;
        return lines.Single(l => l.Text.Contains(containing));
    }

    private static async Task<PdfTextResult> Replace(IPdfDocument doc, int page, string old, string now, PdfTextChange? change = null, PdfTextFit fit = PdfTextFit.Ask)
    {
        var line = await Line(doc, page, old);
        return await doc.EditTextAsync(page, line, line.Text.Replace(old, now), change ?? PdfTextChange.None, fit);
    }

    /// <summary>Lưu, mở lại, và chắc chắn trang trong file giống trên màn hình.</summary>
    private async Task<IPdfDocument> Reopen(IPdfDocument doc)
    {
        var path = Path.Combine(_dir, $"{Guid.NewGuid():N}.pdf");
        Assert.Equal(PdfSaveStatus.Success, await doc.SaveAsync(path));
        var saved = await Open(path);
        for (var i = 0; i < doc.Pages.Count; i++)
        {
            AssertSameLook((await doc.RenderAsync(i, 800))!, (await saved.RenderAsync(i, 800))!);
            Assert.Equal(Order(await doc.ReadTextAsync(i)), Order(await saved.ReadTextAsync(i)));
        }

        return saved;

        static IEnumerable<string> Order(PdfPageText text) => text.Lines.Select(l => l.Text).Order(StringComparer.Ordinal);
    }

    private static void AssertSameLook(byte[] a, byte[] b)
    {
        Assert.Equal(a.Length, b.Length);
        var different = 0;
        for (var i = 56; i < a.Length; i++)
        {
            different += Math.Abs(a[i] - b[i]) > 48 ? 1 : 0;
        }

        Assert.InRange(different, 0, 15);
    }

    [Fact]
    public async Task Lines_are_grouped_as_people_see_them()
    {
        await using var doc = await Open();
        var text = await doc.ReadTextAsync(0);

        Assert.Equal(PdfPageTextKind.Editable, text.Kind);
        Assert.Equal(
        [
            "CÔNG TY CỔ PHẦN TƯ VẤN", "Kính gửi: Ông Nguyễn Văn An và các phòng ban",
            "Căn cứ hợp đồng số 15 ngày 20 tháng 3 năm 2026 giữa hai bên.", "Dòng kế ngay bên dưới phải đứng yên khi sửa dòng trên.",
            "Đơn giá", "Số lượng", "Thành tiền", "Chữ xoay dọc",
        ], text.Lines.Select(l => l.Text));
        Assert.Equal(new PdfTextStyle("Times New Roman", 13, true, false, 0), text.Lines[0].Style);
        Assert.Equal(0xFF0000, text.Lines[5].Style.Color);
        Assert.InRange(text.Lines[0].X, 71, 73);
        Assert.True(text.Lines[0].Contains(80, 76));
        Assert.True(text.Lines[7].Height > text.Lines[7].Width);
    }

    [Theory]
    [InlineData("hai bên", "hai bên và chủ đầu tư")]
    [InlineData("hợp đồng", "phụ lục")]
    [InlineData("số 15", "")]
    public async Task Preview_looks_like_the_result_and_leaves_the_file_alone(string old, string now)
    {
        const int width = 900;
        await using var doc = await Open();
        var line = await Line(doc, 0, old);
        var text = line.Text.Replace(old, now);
        var before = (await doc.RenderAsync(0, width))!;

        var preview = await doc.PreviewTextAsync(0, At(line), text, [], width);

        Assert.NotNull(preview);
        Assert.False(doc.HasUnsavedChanges);
        Assert.False(doc.CanUndo);
        AssertSameLook(before, (await doc.RenderAsync(0, width))!);
        Assert.Equal(text.Length + 1, preview.Carets.Count);
        Assert.Equal(preview.Carets.Select(c => c.X).Order(), preview.Carets.Select(c => c.X));

        Assert.Equal(PdfTextStatus.Success, (await doc.EditTextAsync(0, line, text, PdfTextChange.None)).Status);
        AssertSameLook((await doc.RenderAsync(0, width))!, Lay(preview, before));
    }

    private static PdfTextPlace At(params PdfTextLine[] lines) => new(lines, lines[0].X, lines[0].Y + lines[0].Height * 0.95 / 1.2, lines[0].Style);

    /// <summary>Đặt hình xem trước lên hình của trang, như trên màn hình.</summary>
    private static byte[] Lay(PdfTextPreview preview, byte[] page)
    {
        var width = preview.PixelWidth;
        var top = (int)Math.Round(preview.Top * ((page.Length - 56) / 4 / width));
        for (var i = 0; i < preview.Pixels.Length; i += 4)
        {
            if (preview.Pixels[i + 3] != 0)
            {
                preview.Pixels.AsSpan(i, 4).CopyTo(page.AsSpan(56 + top * width * 4 + i));
            }
        }

        return page;
    }

    // ---- Dồn chữ trong đoạn, kiểu riêng từng phần chữ ----

    private const int Blank = 4;
    private const string Long = "Hai bên thống nhất ký kết hợp đồng này với các điều khoản sau đây, mỗi bên có trách nhiệm thực hiện đầy đủ và đúng thời hạn những gì đã cam kết, nếu có vướng mắc thì cùng nhau bàn bạc để giải quyết trên tinh thần hợp tác, tôn trọng lẫn nhau và tuân theo pháp luật hiện hành của nước Việt Nam.";

    private static readonly PdfTextStyle Plain = new("Times New Roman", 12, false, false, 0);

    private static async Task<PdfTextLine[]> Paragraph(IPdfDocument doc)
    {
        var lines = (await doc.ReadTextAsync(Blank)).Lines;
        return [.. PdfParagraph.Of(lines, lines.Single(l => l.Text.StartsWith("Hai bên", StringComparison.Ordinal)), doc.Pages[Blank].Width)];
    }

    private async Task<IPdfDocument> OpenWithParagraph()
    {
        var doc = await Open();
        Assert.Equal(PdfTextStatus.Success, (await doc.AddTextAsync(Blank, 60, 100, Long, Plain, PdfTextFit.Wrap)).Status);
        return doc;
    }

    [Theory]
    [InlineData("thống nhất", "đã cùng nhau trao đổi kỹ lưỡng và đi tới thống nhất hoàn toàn về việc", true)]
    [InlineData("với các điều khoản sau đây, mỗi bên có trách nhiệm thực hiện đầy đủ và đúng thời hạn", "và", false)]
    public async Task Words_flow_between_the_lines_of_a_paragraph(string old, string now, bool longer)
    {
        await using var doc = await OpenWithParagraph();
        var before = await Paragraph(doc);
        Assert.True(before.Length > 2);
        Assert.Equal(Long, PdfParagraph.Join(before));
        var text = Long.Replace(old, now);

        Assert.Equal(PdfTextStatus.Success, (await doc.WriteTextAsync(Blank, At(before), text, [])).Status);

        var after = await Paragraph(doc);
        Assert.Equal(text, PdfParagraph.Join(after));
        Assert.Equal(longer, after.Sum(l => l.Width) > before.Sum(l => l.Width));
        Assert.All(after, l => Assert.InRange(l.X, 59.5, 60.5));
        Assert.All(after, l => Assert.True(l.X + l.Width < doc.Pages[Blank].Width - 30));
        await using (await Reopen(doc))
        {
        }

        await doc.UndoAsync();
        Assert.Equal(before.Select(l => l.Text), (await Paragraph(doc)).Select(l => l.Text));
    }

    [Fact]
    public async Task Changing_the_last_line_leaves_the_lines_above_alone()
    {
        await using var doc = await OpenWithParagraph();
        var before = await Paragraph(doc);
        await doc.WriteTextAsync(Blank, At(before), Long.Replace("Việt Nam.", "ta."), []);
        Assert.Equal(before.SkipLast(1).Select(l => (l.Text, l.X, l.Y, l.Width)), (await Paragraph(doc)).SkipLast(1).Select(l => (l.Text, l.X, l.Y, l.Width)));
    }

    [Fact]
    public async Task Paragraph_without_room_below_asks_first()
    {
        await using var doc = await OpenWithParagraph();
        var last = (await Paragraph(doc))[^1];
        await doc.AddTextAsync(Blank, 60, last.Y + last.Height * 0.95 / 1.2 + 22, "Nội dung bên dưới của trang này không được đè lên", Plain with { Size = 20 });
        var lines = await Paragraph(doc);
        var text = Long.Replace("thống nhất", string.Join(' ', Enumerable.Repeat("thống nhất với nhau", 12)));

        Assert.Equal(PdfTextStatus.Overflow, (await doc.WriteTextAsync(Blank, At(lines), text, [])).Status);
        Assert.Equal(PdfTextStatus.Success, (await doc.WriteTextAsync(Blank, At(lines), text, [], PdfTextFit.Shrink)).Status);

        var after = await Paragraph(doc);
        Assert.Equal(text, PdfParagraph.Join(after));
        Assert.True(after[0].Style.Size < 12);
    }

    [Fact]
    public async Task Only_the_selected_part_changes_look()
    {
        await using var doc = await OpenWithParagraph();
        var lines = await Paragraph(doc);
        var change = new PdfTextChange(Family: "Arial", Size: 14, Bold: true, Color: 0xC00000);

        Assert.Equal(PdfTextStatus.Success, (await doc.WriteTextAsync(Blank, At(lines), Long, [new PdfTextSpan(0, 7, change)])).Status);

        var after = (await doc.ReadTextAsync(Blank)).Lines;
        Assert.Equal(new PdfTextStyle("Arial", 14, true, false, 0xC00000), after.Single(l => l.Text.StartsWith("Hai bên", StringComparison.Ordinal)).Style);
        Assert.All(after.Where(l => !l.Text.StartsWith("Hai bên", StringComparison.Ordinal)), l => Assert.Equal(Plain, l.Style));
        await using (await Reopen(doc))
        {
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Preview_of_a_paragraph_looks_like_the_result(bool restyle)
    {
        const int width = 900;
        await using var doc = await OpenWithParagraph();
        var place = At(await Paragraph(doc));
        var text = Long.Replace("ký kết", "cùng ký và đóng dấu vào");
        PdfTextSpan[] spans = restyle ? [new PdfTextSpan(8, 10, new PdfTextChange(Bold: true, Color: 0x0070C0))] : [];
        var page = (await doc.RenderAsync(Blank, width))!;

        var preview = await doc.PreviewTextAsync(Blank, place, text, spans, width);

        Assert.NotNull(preview);
        Assert.Equal(text.Length + 1, preview.Carets.Count);
        Assert.Equal(text.Length, preview.Styles.Count);
        Assert.Equal(restyle, preview.Styles[10].Bold);
        Assert.False(preview.Styles[30].Bold);
        Assert.Equal(preview.Carets.Select(c => c.Line).Order(), preview.Carets.Select(c => c.Line));
        Assert.True(preview.Carets[^1].Line > 1);
        Assert.Equal(PdfTextStatus.Success, (await doc.WriteTextAsync(Blank, place, text, spans)).Status);
        AssertSameLook((await doc.RenderAsync(Blank, width))!, Lay(preview, page));
    }

    [Fact]
    public async Task New_text_can_mix_looks()
    {
        await using var doc = await Open();
        var place = new PdfTextPlace([], 60, 100, Plain);
        PdfTextSpan[] spans = [new PdfTextSpan(4, 3, new PdfTextChange(Bold: true, Color: 0xFF0000))];
        var page = (await doc.RenderAsync(Blank, 900))!;

        Assert.NotNull(await doc.PreviewTextAsync(Blank, place, string.Empty, [], 900));
        var preview = await doc.PreviewTextAsync(Blank, place, "Chữ đậm thường", spans, 900);

        Assert.NotNull(preview);
        Assert.Equal(PdfTextStatus.Success, (await doc.WriteTextAsync(Blank, place, "Chữ đậm thường", spans)).Status);
        Assert.Equal("Chữ đậm thường", (await doc.ReadTextAsync(Blank)).Lines.Single().Text);
        AssertSameLook((await doc.RenderAsync(Blank, 900))!, Lay(preview, page));
    }

    [Fact]
    public async Task Preview_of_unchanged_text_draws_nothing()
    {
        await using var doc = await Open();
        var line = await Line(doc, 0, "hợp đồng");
        var preview = await doc.PreviewTextAsync(0, At(line), line.Text, [], 900);

        Assert.NotNull(preview);
        Assert.All(preview.Pixels, p => Assert.Equal(0, p));
        Assert.InRange(preview.Carets[0].X, line.X - 1, line.X + 1);
        Assert.InRange(preview.Carets[^1].X, line.X + line.Width - 2, line.X + line.Width + 2);
        Assert.InRange(preview.Carets[0].Top, line.Y - 2, line.Y + 2);
    }

    [Fact]
    public async Task Rotated_text_has_no_preview()
    {
        await using var doc = await Open();
        var line = await Line(doc, 0, "xoay dọc");
        Assert.Null(await doc.PreviewTextAsync(0, At(line), line.Text + "!", [], 900));
    }

    [Theory]
    [InlineData(3, PdfPageTextKind.Scan)]
    [InlineData(4, PdfPageTextKind.Empty)]
    [InlineData(5, PdfPageTextKind.Locked)]
    public async Task Pages_without_editable_text_say_why(int page, PdfPageTextKind kind)
    {
        await using var doc = await Open();
        var text = await doc.ReadTextAsync(page);
        Assert.Equal(kind, text.Kind);
        Assert.Empty(text.Lines);
    }

    [Fact]
    public async Task Edit_changes_only_that_line_and_undoes()
    {
        await using var doc = await Open();
        var before = await doc.ReadTextAsync(0);
        var picture = (await doc.RenderAsync(0, 800))!;

        var result = await Replace(doc, 0, "15 ngày 20", "16 ngày 23");

        Assert.Equal(new PdfTextResult(PdfTextStatus.Success), result); // 1, 2, 3, 6 có sẵn trong font gốc
        var after = await doc.ReadTextAsync(0);
        Assert.Equal("Căn cứ hợp đồng số 16 ngày 23 tháng 3 năm 2026 giữa hai bên.", after.Lines[2].Text);
        Assert.Equal(before.Lines.Where((_, i) => i != 2), after.Lines.Where((_, i) => i != 2));
        await using (await Reopen(doc))
        {
        }

        await doc.UndoAsync();
        Assert.Equal(before.Lines, (await doc.ReadTextAsync(0)).Lines);
        AssertSameLook(picture, (await doc.RenderAsync(0, 800))!);
        await doc.RedoAsync();
        Assert.Equal(after.Lines, (await doc.ReadTextAsync(0)).Lines);
    }

    [Fact]
    public async Task Missing_characters_use_a_similar_font_and_report_it()
    {
        await using var doc = await Open();
        var result = await Replace(doc, 0, "15 ngày", "98 QUẬT ngày");

        Assert.Equal(new PdfTextResult(PdfTextStatus.Success, "Times New Roman"), result);
        await using var saved = await Reopen(doc);
        Assert.Contains("số 98 QUẬT ngày 20", (await Line(saved, 0, "Căn cứ")).Text);
        Assert.DoesNotContain((await saved.ReadTextAsync(0)).Lines, l => l.Text.Contains("15"));
    }

    [Fact]
    public async Task Bold_part_of_a_mixed_line_stays_bold()
    {
        await using var doc = await Open();
        await Replace(doc, 0, "Nguyễn Văn An", "Trần Thị Bích Hằng");
        var line = await Line(doc, 0, "Kính gửi");
        Assert.Equal("Kính gửi: Ông Trần Thị Bích Hằng và các phòng ban", line.Text);
        Assert.False(line.Style.Bold);

        // Xoá đầu và cuối, còn lại đúng phần đậm.
        await doc.EditTextAsync(0, line, "Ông Trần Thị Bích Hằng", PdfTextChange.None);
        Assert.True((await Line(doc, 0, "Bích Hằng")).Style.Bold);
        await using var saved = await Reopen(doc);
    }

    [Theory]
    [InlineData("Kính gửi: Ông Nguyễn Văn An và các phòng ban", "Kính gửi: Ông Nguyễn Văn An")]
    [InlineData("Kính gửi: Ông Nguyễn Văn An và các phòng ban", "Kính gửi: các phòng ban")]
    [InlineData("Kính gửi: Ông Nguyễn Văn An và các phòng ban", "Kính gửi:Ông Nguyễn Văn An và các phòng ban")]
    [InlineData("Kính gửi: Ông Nguyễn Văn An và các phòng ban", "Kính gửi: Ông  Nguyễn Văn An, và các phòng ban")]
    [InlineData("Kính gửi: Ông Nguyễn Văn An và các phòng ban", "A")]
    public async Task Any_kind_of_change_gives_the_typed_text(string old, string now)
    {
        await using var doc = await Open();
        Assert.Equal(PdfTextStatus.Success, (await Replace(doc, 0, old, now)).Status);
        await using var saved = await Reopen(doc);
        Assert.Contains((await saved.ReadTextAsync(0)).Lines, l => l.Text.Replace("  ", " ") == now.Replace("  ", " "));
    }

    [Fact]
    public async Task Two_changes_in_one_line_keep_the_bold_part_between_them()
    {
        await using var doc = await Open();
        await Replace(doc, 0, "Kính gửi: Ông Nguyễn Văn An và các phòng ban", "Gửi: Ông Nguyễn Văn An và ban");
        await Replace(doc, 0, "Gửi: Ông Nguyễn Văn An và ban", "Nguyễn Văn An");
        Assert.True((await Line(doc, 0, "Nguyễn Văn An")).Style.Bold);
    }

    [Theory]
    [InlineData("Trần Thị Bích Hằng", "Trần")]
    [InlineData("Trần Thị Bích Hằng", "Hằng")]
    [InlineData("Lê An", "An")]
    public async Task Whole_replacement_takes_the_style_it_replaced(string name, string check)
    {
        await using var doc = await Open();
        await Replace(doc, 0, "Nguyễn Văn An", name);
        Assert.Equal($"Kính gửi: Ông {name} và các phòng ban", (await Line(doc, 0, "Kính gửi")).Text);
        await Replace(doc, 0, $"Kính gửi: Ông {name} và các phòng ban", check);
        Assert.True((await Line(doc, 0, check)).Style.Bold);
    }

    [Fact]
    public async Task Raised_text_belongs_to_its_line()
    {
        await using var doc = await Open();
        Assert.Equal("Third lineup", (await Line(doc, 2, "Third")).Text);
    }

    [Fact]
    public async Task Empty_text_deletes_the_line()
    {
        await using var doc = await Open();
        var line = await Line(doc, 0, "Đơn giá");
        Assert.Equal(PdfTextStatus.Success, (await doc.EditTextAsync(0, line, "  ", PdfTextChange.None)).Status);
        await using var saved = await Reopen(doc);
        Assert.Equal(7, (await saved.ReadTextAsync(0)).Lines.Count);
    }

    [Fact]
    public async Task Style_changes_apply_to_the_whole_line()
    {
        await using var doc = await Open();
        var line = await Line(doc, 0, "Kính gửi");
        var result = await doc.EditTextAsync(0, line, line.Text, new PdfTextChange("Arial", 11, false, true, 0x0000FF));

        Assert.Equal(new PdfTextResult(PdfTextStatus.Success), result);
        await using var saved = await Reopen(doc);
        var now = await Line(saved, 0, "Kính gửi");
        Assert.Equal(line.Text, now.Text);
        Assert.Equal(new PdfTextStyle("Arial", 11, false, true, 0x0000FF), now.Style);
    }

    [Fact]
    public async Task Changing_colour_keeps_bold_parts_and_original_font()
    {
        await using var doc = await Open();
        var size = new FileInfo(Path.Combine(AppContext.BaseDirectory, "TestData", "chu.pdf")).Length;
        var line = await Line(doc, 0, "Kính gửi");
        Assert.Null((await doc.EditTextAsync(0, line, line.Text, new PdfTextChange(Color: 0x008000))).Detail);
        await doc.EditTextAsync(0, await Line(doc, 0, "Kính gửi"), "Ông Nguyễn Văn An", PdfTextChange.None);
        Assert.Equal(new PdfTextStyle("Times New Roman", 13, true, false, 0x008000), (await Line(doc, 0, "Ông Nguyễn")).Style);

        var path = Path.Combine(_dir, "mau.pdf");
        await doc.SaveAsync(path);
        Assert.InRange(new FileInfo(path).Length, 1, size * 2); // không nhúng thêm font
    }

    [Theory]
    [InlineData("Tahoma")] // Windows không có Tahoma nghiêng
    [InlineData("Calibri")]
    [InlineData("Courier New")]
    public async Task Every_listed_font_can_be_used(string family)
    {
        await using var doc = await Open();
        Assert.Contains(family, _engine.FontFamilies);
        var line = await Line(doc, 0, "CÔNG TY");
        Assert.Equal(new PdfTextResult(PdfTextStatus.Success), await doc.EditTextAsync(0, line, line.Text, new PdfTextChange(family, Italic: true)));
        await using var saved = await Reopen(doc);
        Assert.Equal(family, (await Line(saved, 0, "CÔNG TY")).Style.Family);
    }

    [Fact]
    public async Task Too_long_line_asks_then_shrinks_or_wraps()
    {
        const string longer = "giữa hai bên, cùng các phụ lục kèm theo và biên bản thương thảo đã ký";
        await using var doc = await Open();
        Assert.Equal(PdfTextStatus.Overflow, (await Replace(doc, 0, "giữa hai bên.", longer)).Status);
        Assert.False(doc.CanUndo);

        Assert.Equal(PdfTextStatus.Success, (await Replace(doc, 0, "giữa hai bên.", longer, fit: PdfTextFit.Shrink)).Status);
        var shrunk = await Line(doc, 0, "Căn cứ");
        Assert.EndsWith(longer, shrunk.Text);
        Assert.InRange(shrunk.X + shrunk.Width, 480, 524);
        Assert.InRange(shrunk.Style.Size, 6, 12.9);
        await doc.UndoAsync();

        Assert.Equal(PdfTextStatus.Success, (await Replace(doc, 0, "giữa hai bên.", longer, fit: PdfTextFit.Wrap)).Status);
        var lines = (await doc.ReadTextAsync(0)).Lines;
        Assert.All(lines, l => Assert.InRange(l.X + l.Width, 0, 524));
        var top = lines.Single(l => l.Text.StartsWith("Căn cứ"));
        Assert.Equal(13, top.Style.Size);
        await using var saved = await Reopen(doc);
    }

    [Fact]
    public async Task Table_cell_does_not_run_into_the_next_cell()
    {
        await using var doc = await Open();
        Assert.Equal(PdfTextStatus.Success, (await Replace(doc, 0, "Đơn giá", "Đơn giá mới")).Status);
        Assert.Equal(PdfTextStatus.Overflow, (await Replace(doc, 0, "Đơn giá mới", "Đơn giá đã gồm thuế giá trị")).Status);
    }

    [Fact]
    public async Task Rotated_page_and_rotated_text_can_be_edited()
    {
        await using var doc = await Open();
        var before = await Line(doc, 1, "xoay ngang");
        Assert.True(before.Height > before.Width); // chữ nằm dọc trên trang đã xoay
        Assert.Equal(PdfTextStatus.Success, (await Replace(doc, 1, "ngang", "ngang rồi")).Status);
        Assert.Equal(PdfTextStatus.Success, (await Replace(doc, 0, "xoay dọc", "xoay")).Status);
        await using var saved = await Reopen(doc);
        Assert.Equal(before.X, (await Line(saved, 1, "xoay ngang rồi")).X, 1);
    }

    [Fact]
    public async Task Justified_lines_keep_their_spacing_when_another_line_changes()
    {
        await using var doc = await Open();
        var before = (await doc.ReadTextAsync(2)).Lines;
        Assert.Equal(new PdfTextResult(PdfTextStatus.Success), await Replace(doc, 2, "Third", "Fine"));
        await using (var saved = await Reopen(doc))
        {
            var after = (await saved.ReadTextAsync(2)).Lines;
            foreach (var text in new[] { "The first justified line", "Second narrow line", "CLIPPED", "Fake bold" })
            {
                var (old, now) = (before.Single(l => l.Text == text), after.Single(l => l.Text == text));
                Assert.Equal(old.X, now.X, 1);
                Assert.Equal(old.Width, now.Width, 0);
            }
        }

        // Hoàn tác rồi sửa chỗ khác: phần căn đều vẫn phải còn khi lưu.
        await doc.UndoAsync();
        Assert.Equal(PdfTextStatus.Success, (await Replace(doc, 2, "first justified", "first")).Status);
        await using var again = await Reopen(doc);
    }

    [Fact]
    public async Task Page_with_graphics_pdfium_would_lose_is_left_alone()
    {
        await using var doc = await Open();
        var before = (await doc.RenderAsync(6, 800))!;
        Assert.Equal(PdfTextStatus.Unsafe, (await Replace(doc, 6, "Third", "Fine")).Status);
        Assert.False(doc.CanUndo);
        AssertSameLook(before, (await doc.RenderAsync(6, 800))!);
        await doc.RotatePagesAsync([0], 1);
        await using var saved = await Reopen(doc);
        AssertSameLook(before, (await saved.RenderAsync(6, 800))!);
    }

    [Theory]
    [InlineData(0, 100, 400)]
    [InlineData(1, 300, 200)]
    [InlineData(4, 72, 72)]
    public async Task Added_text_is_upright_where_clicked(int page, double x, double y)
    {
        await using var doc = await Open();
        var style = new PdfTextStyle("Arial", 14, true, false, 0x0000FF);
        Assert.Equal(new PdfTextResult(PdfTextStatus.Success), await doc.AddTextAsync(page, x, y, "Đã duyệt, ngày 25/12", style));

        await using var saved = await Reopen(doc);
        var line = await Line(saved, page, "Đã duyệt");
        Assert.Equal(style, line.Style);
        Assert.Equal(x, line.X, 0);
        Assert.InRange(y - line.Y, 11, 15);
        Assert.True(line.Width > line.Height * 4);
        await doc.UndoAsync();
        Assert.DoesNotContain((await doc.ReadTextAsync(page)).Lines, l => l.Text.Contains("duyệt"));
    }

    [Fact]
    public async Task Added_text_can_be_edited_wrapped_and_blank_is_ignored()
    {
        await using var doc = await Open();
        var style = new PdfTextStyle("Times New Roman", 13, false, false, 0);
        Assert.Equal(PdfTextStatus.Unchanged, (await doc.AddTextAsync(4, 100, 100, "  ", style)).Status);
        var text = string.Join(' ', Enumerable.Repeat("một hai ba", 12));
        Assert.Equal(PdfTextStatus.Overflow, (await doc.AddTextAsync(4, 100, 100, text, style)).Status);
        Assert.False(doc.CanUndo);
        await doc.AddTextAsync(4, 100, 100, text, style, PdfTextFit.Wrap);
        var lines = (await doc.ReadTextAsync(4)).Lines;
        Assert.Equal(2, lines.Count);
        Assert.Equal(text, string.Join(' ', lines.Select(l => l.Text)));
        Assert.Equal(new PdfTextResult(PdfTextStatus.Success), await doc.EditTextAsync(4, lines[1], "bốn Ợ", PdfTextChange.None) with { Detail = null });
    }

    [Fact]
    public async Task Character_no_font_has_is_reported()
    {
        await using var doc = await Open();
        Assert.Equal(new PdfTextResult(PdfTextStatus.MissingGlyph, "漢"), await Replace(doc, 0, "Đơn giá", "Đơn 漢"));
        Assert.False(doc.CanUndo);
    }

    [Fact]
    public async Task Text_page_and_rotation_edits_mix_in_history()
    {
        await using var doc = await Open();
        var random = new Random(3);
        var states = new List<string[]> { await State() };
        for (var step = 0; step < 30; step++)
        {
            var page = random.Next(doc.Pages.Count);
            var lines = (await doc.ReadTextAsync(page)).Lines;
            switch (random.Next(5))
            {
                case 0:
                    await doc.RotatePagesAsync([page], 1);
                    break;
                case 1:
                    await doc.MovePagesAsync([page], random.Next(doc.Pages.Count + 1));
                    break;
                case 2:
                    await doc.AddTextAsync(page, 100, 100 + step * 15, $"Thêm {step}", new PdfTextStyle("Arial", 10, false, false, 0));
                    break;
                default:
                    if (lines.Count > 0)
                    {
                        var line = lines[random.Next(lines.Count)];
                        await doc.EditTextAsync(page, line, line.Text[..(line.Text.Length / 2)] + step, random.Next(2) == 0 ? PdfTextChange.None : new PdfTextChange(Size: 9), PdfTextFit.Shrink);
                    }

                    break;
            }

            var now = await State();
            if (!now.SequenceEqual(states[^1]))
            {
                states.Add(now);
            }
        }

        Assert.True(states.Count > 15);
        await using (await Reopen(doc))
        {
        }

        var steps = 0;
        for (; doc.CanUndo; steps++)
        {
            await doc.UndoAsync();
        }

        Assert.Equal(states[0], await State());
        for (; steps > 0; steps--)
        {
            await doc.RedoAsync();
        }

        Assert.Equal(states[^1], await State());

        async Task<string[]> State()
        {
            var state = new List<string>();
            for (var i = 0; i < doc.Pages.Count; i++)
            {
                state.Add($"{doc.Pages[i]} " + string.Join('|', (await doc.ReadTextAsync(i)).Lines.Select(l => $"{l.Text}@{l.X:0},{l.Y:0}").Order(StringComparer.Ordinal)));
            }

            return [.. state];
        }
    }
}
