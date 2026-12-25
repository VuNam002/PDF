using PdfTricc.Application.Common.Models;

namespace PdfTricc.Infrastructure.Tests;

public class PageListTests
{
    [Theory]
    [InlineData("2-5, 8", new[] { 1, 2, 3, 4, 7 })]
    [InlineData("8;2 - 3,3", new[] { 1, 2, 7 })]
    [InlineData("10", new[] { 9 })]
    [InlineData("4–5,", new[] { 3, 4 })]
    public void Reads_pages(string text, int[] expected) => Assert.Equal(expected, PageList.Parse(text, 10));

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("0")]
    [InlineData("11")]
    [InlineData("5-2")]
    [InlineData("2-11")]
    [InlineData("1-2-3")]
    [InlineData("a")]
    [InlineData("-3")]
    [InlineData("99999999999")]
    public void Rejects_wrong_input(string? text) => Assert.Null(PageList.Parse(text, 10));
}
