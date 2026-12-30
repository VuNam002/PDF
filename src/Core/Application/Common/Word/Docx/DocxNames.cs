using System.Globalization;
using System.Xml.Linq;

namespace PdfTricc.Application.Common.Word.Docx;

/// <summary>Tên trong file .docx, và cách đọc, ghi thuộc tính của nó.</summary>
internal static class DocxNames
{
    public static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    public static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    public static readonly XNamespace Wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
    public static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    public static readonly XNamespace Pic = "http://schemas.openxmlformats.org/drawingml/2006/picture";
    public static readonly XNamespace Mc = "http://schemas.openxmlformats.org/markup-compatibility/2006";
    public static readonly XNamespace Rels = "http://schemas.openxmlformats.org/package/2006/relationships";
    public static readonly XNamespace Types = "http://schemas.openxmlformats.org/package/2006/content-types";
    public static readonly XNamespace M = "http://schemas.openxmlformats.org/officeDocument/2006/math";
    public static readonly XNamespace W14 = "http://schemas.microsoft.com/office/word/2010/wordml";

    public const double Emu = 12700; // một điểm bằng 12700 đơn vị của hình vẽ

    // Word từ chối file nếu các phần tử con không đúng thứ tự này.
    private static readonly string[] RunOrder =
    [
        "rStyle", "rFonts", "b", "bCs", "i", "iCs", "caps", "smallCaps", "strike", "dstrike", "outline", "shadow", "emboss", "imprint", "noProof", "snapToGrid", "vanish", "webHidden",
        "color", "spacing", "w", "kern", "position", "sz", "szCs", "highlight", "u", "effect", "bdr", "shd", "fitText", "vertAlign", "rtl", "cs", "em", "lang", "eastAsianLayout", "specVanish", "oMath",
    ];

    private static readonly string[] ParagraphOrder =
    [
        "pStyle", "keepNext", "keepLines", "pageBreakBefore", "framePr", "widowControl", "numPr", "suppressLineNumbers", "pBdr", "shd", "tabs", "suppressAutoHyphens", "kinsoku", "wordWrap",
        "overflowPunct", "topLinePunct", "autoSpaceDE", "autoSpaceDN", "bidi", "adjustRightInd", "snapToGrid", "spacing", "ind", "contextualSpacing", "mirrorIndents", "suppressOverlap", "jc",
        "textDirection", "textAlignment", "textboxTightWrap", "outlineLvl", "divId", "cnfStyle", "rPr", "sectPr", "pPrChange",
    ];

    private static readonly string[] SectionOrder =
    [
        "headerReference", "footerReference", "footnotePr", "endnotePr", "type", "pgSz", "pgMar", "paperSrc", "pgBorders", "lnNumType", "pgNumType", "cols", "formProt", "vAlign", "noEndnote",
        "titlePg", "textDirection", "bidi", "rtlGutter", "docGrid", "printerSettings", "sectPrChange",
    ];

    private static readonly string[] CellOrder = ["cnfStyle", "tcW", "gridSpan", "hMerge", "vMerge", "tcBorders", "shd", "noWrap", "tcMar", "textDirection", "tcFitText", "vAlign", "hideMark"];

    public static string? Val(this XElement? element, string name = "val") => (string?)element?.Attribute(W + name);

    /// <summary>Thuộc tính bật tắt: có mặt mà không ghi giá trị là bật. null là không nói gì.</summary>
    public static bool? Flag(this XElement? parent, string name) =>
        parent?.Element(W + name) is { } e ? e.Val() is not ("0" or "false" or "off" or "none") : null;

    /// <summary>Đoạn chữ to đầu dòng cao mấy dòng; null là đoạn thường.</summary>
    public static string? DropLines(this XElement? frame) => frame.Val("dropCap") is "drop" or "margin" ? frame.Val("lines") ?? "3" : null;

    public static double? Number(string? value) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : null;

    /// <summary>Phần hai mươi của điểm thành điểm; bản mới còn cho ghi kèm đơn vị như "2.5cm".</summary>
    public static double? Twips(string? value)
    {
        if (Number(value) is { } twips)
        {
            return twips / 20;
        }

        if (value is not { Length: > 2 } || Number(value[..^2]) is not { } number)
        {
            return null;
        }

        return value[^2..] switch { "pt" => number, "cm" => number * 72 / 2.54, "mm" => number * 72 / 25.4, "in" => number * 72, _ => null };
    }

    public static string Text(double value) => Math.Round(value, 2).ToString(CultureInfo.InvariantCulture);

    public static string ToTwips(double points) => ((int)Math.Round(points * 20)).ToString(CultureInfo.InvariantCulture);

    public static void SetRun(this XElement properties, string name, params object[] content) => Set(properties, RunOrder, name, content);

    public static void SetParagraph(this XElement properties, string name, params object[] content) => Set(properties, ParagraphOrder, name, content);

    public static void SetCell(this XElement properties, string name, params object[] content) => Set(properties, CellOrder, name, content);

    public static void SetSection(this XElement properties, string name, params object[] content) => Set(properties, SectionOrder, name, content);

    /// <summary>Thay phần tử con, đặt đúng thứ tự.</summary>
    private static void Set(XElement parent, string[] order, string name, object[] content)
    {
        var fresh = new XElement(W + name, content);
        if (parent.Element(W + name) is { } old)
        {
            old.ReplaceWith(fresh);
            return;
        }

        var rank = Array.IndexOf(order, name);
        var next = parent.Elements().FirstOrDefault(e => e.Name.Namespace != W || Array.IndexOf(order, e.Name.LocalName) is var at && (at < 0 || at > rank));
        if (next is null)
        {
            parent.Add(fresh);
        }
        else
        {
            next.AddBeforeSelf(fresh);
        }
    }

    public static void Drop(this XElement? parent, params string[] names)
    {
        foreach (var name in names)
        {
            parent?.Element(W + name)?.Remove();
        }
    }
}
