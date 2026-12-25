using System.Globalization;

namespace PdfTricc.Utils;

public static class DateOnlyExtensions
{
    public static string ToPeriodText(this DateOnly value) =>
        value.ToString("MM/yyyy", CultureInfo.InvariantCulture);
}
