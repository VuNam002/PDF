using PdfTricc.Infrastructure.Services;

namespace PdfTricc.Infrastructure.Tests;

public class DateTimeServiceTests
{
    [Fact]
    public void Now_returns_current_time()
    {
        var before = DateTime.Now;
        var now = new DateTimeService().Now;

        Assert.InRange(now, before, DateTime.Now);
    }
}
