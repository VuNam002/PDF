using System.Globalization;

namespace PdfTricc.Application.Common.Models;

/// <summary>Danh sách trang gõ tay, ví dụ "2-5, 8" (UC04).</summary>
public static class PageList
{
    /// <returns>Chỉ số trang từ 0, tăng dần, không trùng; null nếu gõ sai hoặc có trang không tồn tại.</returns>
    public static IReadOnlyList<int>? Parse(string? text, int pageCount)
    {
        var pages = new SortedSet<int>();
        foreach (var part in (text ?? string.Empty).Split([',', ';'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var ends = part.Split(['-', '–'], StringSplitOptions.TrimEntries);
            if (ends.Length > 2 || !Number(ends[0], out var first) || !Number(ends[^1], out var last) || first < 1 || last < first || last > pageCount)
            {
                return null;
            }

            pages.UnionWith(Enumerable.Range(first - 1, last - first + 1));
        }

        return pages.Count == 0 ? null : [.. pages];

        static bool Number(string text, out int value) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }
}
