using System.Globalization;

namespace PdfTricc.Application.Common.Models;

/// <summary>Đổi chữ hoa/thường và căn chỉnh các mục.</summary>
public static class PdfFormat
{
    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");

    /// <summary>"upper", "lower", "title" hoặc "sentence".</summary>
    public static string ChangeCase(string text, string mode)
    {
        switch (mode)
        {
            case "upper":
                return text.ToUpper(Vietnamese);
            case "lower":
                return text.ToLower(Vietnamese);
        }

        var result = text.ToLower(Vietnamese).ToCharArray();
        var start = true;
        for (var i = 0; i < result.Length; i++)
        {
            if (char.IsLetterOrDigit(result[i]))
            {
                result[i] = start ? char.ToUpper(result[i], Vietnamese) : result[i];
                start = false;
            }
            else
            {
                start |= mode == "title" ? char.IsWhiteSpace(result[i]) || result[i] is '(' or '“' or '-' or '/' : result[i] is '.' or '!' or '?';
            }
        }

        return new string(result);
    }

    /// <summary>Kiểu kế tiếp khi bấm phím đổi hoa/thường nhiều lần.</summary>
    public static string NextCase(string text) =>
        text == ChangeCase(text, "upper") ? "lower" : text == ChangeCase(text, "lower") ? "title" : "upper";

    /// <summary>Chỗ mới của từng mục khi căn theo <paramref name="area"/>; "across", "down" là dàn đều khoảng cách.</summary>
    public static IReadOnlyList<(PdfPageItem Item, PdfRect To)> Arrange(IReadOnlyList<PdfPageItem> items, PdfRect area, string mode)
    {
        if (mode is "across" or "down")
        {
            var across = mode == "across";
            var sorted = items.OrderBy(i => across ? i.Bounds.X : i.Bounds.Y).ToList();
            var gap = ((across ? area.Width : area.Height) - sorted.Sum(i => across ? i.Bounds.Width : i.Bounds.Height)) / (sorted.Count - 1);
            var at = across ? area.X : area.Y;
            var result = new List<(PdfPageItem, PdfRect)>();
            foreach (var item in sorted)
            {
                result.Add((item, across ? item.Bounds with { X = at } : item.Bounds with { Y = at }));
                at += gap + (across ? item.Bounds.Width : item.Bounds.Height);
            }

            return result;
        }

        return [.. items.Select(i => (i, mode switch
        {
            "left" => i.Bounds with { X = area.X },
            "center" => i.Bounds with { X = area.X + (area.Width - i.Bounds.Width) / 2 },
            "right" => i.Bounds with { X = area.Right - i.Bounds.Width },
            "top" => i.Bounds with { Y = area.Y },
            "middle" => i.Bounds with { Y = area.Y + (area.Height - i.Bounds.Height) / 2 },
            _ => i.Bounds with { Y = area.Bottom - i.Bounds.Height },
        }))];
    }
}
