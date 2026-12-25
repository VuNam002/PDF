using PdfTricc.Application.Common.Models;

namespace PdfTricc.Infrastructure.Tests;

public class PdfFormatTests
{
    [Theory]
    [InlineData("upper", "CÔNG TY đường ẤP", "CÔNG TY ĐƯỜNG ẤP")]
    [InlineData("lower", "CÔNG TY ĐƯỜNG ẤP", "công ty đường ấp")]
    [InlineData("title", "công ty đường ẤP", "Công Ty Đường Ấp")]
    [InlineData("sentence", "CÔNG TY ĐƯỜNG. ẤP mới", "Công ty đường. Ấp mới")]
    public void Changes_case_of_vietnamese(string mode, string text, string expected) => Assert.Equal(expected, PdfFormat.ChangeCase(text, mode));

    [Fact]
    public void Case_key_goes_round()
    {
        string[] seen = ["công ty", "", "", ""];
        for (var i = 1; i < seen.Length; i++)
        {
            seen[i] = PdfFormat.ChangeCase(seen[i - 1], PdfFormat.NextCase(seen[i - 1]));
        }

        Assert.Equal(["công ty", "Công Ty", "CÔNG TY", "công ty"], seen);
    }

    [Fact]
    public void Aligns_and_spreads_items()
    {
        var area = new PdfRect(0, 0, 100, 100);
        PdfPageItem[] items = [Item(0, 5, 10), Item(30, 20, 20), Item(90, 40, 10)];

        Assert.All(PdfFormat.Arrange(items, area, "left"), m => Assert.Equal(0, m.To.X, 3));
        Assert.All(PdfFormat.Arrange(items, area, "right"), m => Assert.Equal(100, m.To.X + m.To.Width, 3));
        Assert.All(PdfFormat.Arrange(items, area, "middle"), m => Assert.Equal(50, m.To.Y + m.To.Height / 2, 3));

        // 100 rộng, ba mục 10 + 20 + 10: hai khoảng hở bằng nhau là 30.
        var spread = PdfFormat.Arrange(items, area, "across").ToDictionary(m => m.Item, m => m.To.X);
        Assert.Equal(0, items.Select(i => spread.GetValueOrDefault(i, i.Bounds.X)).ElementAt(0), 3);
        Assert.Equal(40, items.Select(i => spread.GetValueOrDefault(i, i.Bounds.X)).ElementAt(1), 3);
        Assert.Equal(90, items.Select(i => spread.GetValueOrDefault(i, i.Bounds.X)).ElementAt(2), 3);
    }

    private static PdfPageItem Item(double x, double y, double width) => new(PdfItemKind.Text, new PdfRect(x, y, width, 10), [(int)x]);
}
