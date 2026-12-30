using System.Xml.Linq;
using static PdfTricc.Application.Common.Word.Docx.DocxNames;

namespace PdfTricc.Application.Common.Word.Docx;

/// <summary>Phương trình của Word đổi về cách gõ một dòng của trang soạn thảo (parseMath trong editor.js), để bấm đúp là sửa được.</summary>
internal static class MathText
{
    /// <summary>null là phương trình có dạng mà cách gõ một dòng không ghi được; khi đó chỉ xem.</summary>
    public static string? Read(XElement math)
    {
        try
        {
            return math.Name == M + "oMath" ? Line(math) : null;
        }
        catch (NotSupportedException)
        {
            return null;
        }
    }

    private static string Line(XElement parent) => string.Join(' ', parent.Elements().Where(e => !IsSetting(e)).Select(Piece));

    private static bool IsSetting(XElement e) => e.Name.LocalName.EndsWith("Pr", StringComparison.Ordinal);

    private static string Part(XElement e, string name) => e.Element(M + name) is { } part ? Line(part) : string.Empty;

    private static string? Setting(XElement e, string name) => (string?)e.Element(M + (e.Name.LocalName + "Pr"))?.Element(M + name)?.Attribute(M + "val");

    // Phần gốc của mũ, chỉ số phải là một mảnh, nếu không khi đọc lại sẽ thừa cặp ngoặc.
    private static string Base(XElement e) =>
        e.Element(M + "e") is { } part && part.Elements().Where(x => !IsSetting(x)).ToList() is [var only] && (only.Name == M + "d" || (only.Name == M + "r" && (Text(only).Length == 1 || Text(only).All(char.IsDigit) || IsName(Text(only)))))
            ? Piece(only) : throw new NotSupportedException();

    private static string Text(XElement run) => string.Concat(run.Elements(M + "t").Select(t => t.Value));

    private static bool IsName(string text) => text is "sin" or "cos" or "tan" or "cot" or "log" or "ln" or "lim" or "max" or "min";

    private static string Piece(XElement e)
    {
        if (e.Name.Namespace != M)
        {
            throw new NotSupportedException();
        }

        switch (e.Name.LocalName)
        {
            case "r":
                var text = Text(e);
                return text.Any(c => "(){};_^/".Contains(c)) || (!IsName(text) && text.Count(char.IsAsciiLetter) > 1) ? throw new NotSupportedException() : text;
            case "f" when Setting(e, "type") is null or "bar":
                return $"({Part(e, "num")})/({Part(e, "den")})";
            case "sSup":
                return $"{Base(e)}^({Part(e, "sup")})";
            case "sSub":
                return $"{Base(e)}_({Part(e, "sub")})";
            case "sSubSup":
                return $"{Base(e)}_({Part(e, "sub")})^({Part(e, "sup")})";
            case "rad":
                return Part(e, "deg") is { Length: > 0 } degree ? $"root({degree}; {Part(e, "e")})" : $"sqrt({Part(e, "e")})";
            case "d" when Setting(e, "begChr") is null or "(" && Setting(e, "endChr") is null or ")" && e.Elements(M + "e").Count() == 1:
                return $"({Part(e, "e")})";
            case "nary":
                var name = Setting(e, "chr") switch { "∑" => "sum", "∏" => "prod", null or "∫" => "int", _ => throw new NotSupportedException() };
                var (sub, sup) = (Part(e, "sub"), Part(e, "sup"));
                return name + (sub.Length > 0 ? $"_({sub})" : string.Empty) + (sup.Length > 0 ? $"^({sup})" : string.Empty) + " " + Part(e, "e");
            default:
                throw new NotSupportedException();
        }
    }
}
