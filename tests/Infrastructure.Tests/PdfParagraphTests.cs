using PdfTricc.Application.Common.Models;

namespace PdfTricc.Infrastructure.Tests;

public class PdfParagraphTests
{
    private static readonly PdfTextStyle Style = new("Times New Roman", 12, false, false, 0);

    private static PdfTextLine Line(int id, double y, double x = 60, double right = 530, string text = "Một dòng chữ đủ dài để làm thân của đoạn văn", PdfTextStyle? style = null) =>
        new(id, text, x, y, right - x, 14.4, style ?? Style);

    private static List<int> Group(PdfTextLine[] lines, int at) => [.. PdfParagraph.Of(lines, lines[at], 595).Select(l => l.Id)];

    [Fact]
    public void Full_lines_form_a_paragraph_and_a_short_line_ends_it()
    {
        PdfTextLine[] lines = [Line(0, 100, x: 80), Line(1, 115), Line(2, 130, right: 200, text: "hết đoạn."), Line(3, 145), Line(4, 160, right: 300)];
        Assert.All([0, 1, 2], i => Assert.Equal([0, 1, 2], Group(lines, i)));
        Assert.All([3, 4], i => Assert.Equal([3, 4], Group(lines, i)));
    }

    [Fact]
    public void Text_beside_a_line_means_table_or_columns()
    {
        PdfTextLine[] lines = [Line(0, 100, right: 280), Line(1, 115, right: 280), Line(2, 100, x: 310), Line(3, 115, x: 310)];
        Assert.All([0, 1, 2, 3], i => Assert.Equal([i], Group(lines, i)));
    }

    [Fact]
    public void List_items_and_other_looks_stay_apart()
    {
        PdfTextLine[] lines = [Line(0, 100, text: "1. Mục thứ nhất của danh sách này"), Line(1, 115, text: "2. Mục thứ hai của danh sách này"), Line(2, 130, style: Style with { Size = 16 })];
        Assert.All([0, 1, 2], i => Assert.Equal([i], Group(lines, i)));
    }
}
