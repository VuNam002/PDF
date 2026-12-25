using PdfTricc.Infrastructure.Pdf;

namespace PdfTricc.Infrastructure.Tests;

public class SystemFontTests
{
    [Fact]
    public void Lists_installed_fonts_with_vietnamese_ones_first()
    {
        var families = SystemFont.Families.ToList();
        Assert.Contains("Arial", families);
        Assert.Contains("Times New Roman", families);
        Assert.Equal(families.Count, families.Distinct().Count());
        Assert.All(families.Take(5), f => Assert.True("ăđệữ".All(SystemFont.Get(f, false, false).Has), f));
    }

    [Theory]
    [InlineData("ABCDEF+TimesNewRomanPS-BoldMT", "Times New Roman")]
    [InlineData("ArialMT", "Arial")]
    [InlineData("Helvetica-Oblique", "Arial")]
    [InlineData("Courier", "Courier New")]
    [InlineData("KhongCoFontNay", null)]
    public void Finds_the_windows_font_for_a_pdf_name(string name, string? family) =>
        Assert.Equal(family, SystemFont.FamilyFor(name[(name.IndexOf('+') + 1)..]));

    [Fact]
    public void Font_from_a_collection_becomes_a_single_font()
    {
        if (SystemFont.Families.Contains("Cambria")) // nằm trong cambria.ttc
        {
            var font = SystemFont.Get("Cambria", false, false);
            Assert.Equal([0, 1, 0, 0], font.Data.Take(4));
            Assert.True(font.Has('ệ'));
        }
    }
}
