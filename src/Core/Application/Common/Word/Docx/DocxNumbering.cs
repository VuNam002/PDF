using System.Text.Json.Nodes;
using System.Xml.Linq;
using static PdfTricc.Application.Common.Word.Docx.DocxNames;

namespace PdfTricc.Application.Common.Word.Docx;

/// <summary>Các danh sách gạch đầu dòng, đánh số của tài liệu.</summary>
internal sealed class DocxNumbering(XDocument? xml)
{
    // Phông Symbol, Wingdings dùng mã riêng, trình duyệt không hiện được: đổi ra dấu Unicode gần nhất.
    private static readonly Dictionary<char, char> Symbols = new()
    {
        ['\uF0B7'] = '•', ['\uF0A7'] = '▪', ['\uF0D8'] = '➢', ['\uF0FC'] = '✓', ['\uF076'] = '❖', ['\uF0A8'] = '◻', ['\uF06F'] = '□', ['\uF0E0'] = '→', ['\uF0E8'] = '➔', ['\uF02D'] = '-', ['\uF0FE'] = '☑', ['\uF0FB'] = '✗',
    };

    /// <summary>Danh sách gộp cả mọi cấp; bỏ qua danh sách hỏng.</summary>
    public JsonObject ToJson()
    {
        var all = new JsonObject();
        foreach (var num in xml?.Root!.Elements(W + "num") ?? [])
        {
            if (num.Val("numId") is not { } id || Abstract(num.Element(W + "abstractNumId").Val()) is not { } source)
            {
                continue;
            }

            var levels = new JsonArray();
            for (var i = 0; i < 9; i++)
            {
                var change = num.Elements(W + "lvlOverride").FirstOrDefault(o => o.Val("ilvl") == $"{i}");
                var level = change?.Element(W + "lvl") ?? source.Elements(W + "lvl").FirstOrDefault(l => l.Val("ilvl") == $"{i}");
                var restart = Number(change?.Element(W + "startOverride").Val());
                var format = DocxParagraphFormat.Read(level?.Element(W + "pPr"));
                var kind = level?.Element(W + "numFmt").Val() ?? "none";
                var item = new JsonObject
                {
                    ["fmt"] = kind,
                    ["text"] = Readable(level?.Element(W + "lvlText").Val() ?? string.Empty, kind == "bullet"),
                    ["start"] = (int)(restart ?? Number(level?.Element(W + "start").Val()) ?? 1),
                    ["left"] = format.Left ?? 0,
                    ["hang"] = Math.Max(0, -(format.First ?? 0)),
                };
                if (restart is not null)
                {
                    item["over"] = true;
                }

                levels.Add((JsonNode)item);
            }

            all[id] = new JsonObject { ["abs"] = source.Val("abstractNumId"), ["lv"] = levels };
        }

        return all;
    }

    private XElement? Abstract(string? id)
    {
        var found = xml!.Root!.Elements(W + "abstractNum").FirstOrDefault(a => a.Val("abstractNumId") == id);
        return found?.Element(W + "numStyleLink").Val() is { } link
            ? xml.Root.Elements(W + "abstractNum").FirstOrDefault(a => a.Element(W + "styleLink").Val() == link) ?? found
            : found;
    }

    private static string Readable(string text, bool bullet) =>
        !bullet ? text : new string(text.Select(c => Symbols.TryGetValue(c, out var known) ? known : c is >= '\uF000' and <= '\uF0FF' ? '•' : c).ToArray());

    /// <summary>Cấp của danh sách gắn với một kiểu, ví dụ cấp 2 cho Tiêu đề 2.</summary>
    public int LevelFor(string? num, string style)
    {
        var source = xml is null ? null : Abstract(xml.Root!.Elements(W + "num").FirstOrDefault(n => n.Val("numId") == num)?.Element(W + "abstractNumId").Val());
        return (int)(Number(source?.Elements(W + "lvl").FirstOrDefault(l => l.Element(W + "pStyle").Val() == style).Val("ilvl")) ?? 0);
    }

    /// <summary>Thêm một danh sách mới vào <paramref name="target"/>.</summary>
    /// <param name="levels">Các cấp đúng như editor.js đang hiện: { fmt, text, start, left, hang }.</param>
    /// <returns>Mã danh sách để ghi vào đoạn văn.</returns>
    public static string Add(XDocument target, JsonArray levels)
    {
        var root = target.Root!;
        var list = root.Elements(W + "abstractNum").Select(a => Number(a.Val("abstractNumId")) ?? 0).DefaultIfEmpty(-1).Max() + 1;
        var id = root.Elements(W + "num").Select(n => Number(n.Val("numId")) ?? 0).DefaultIfEmpty(0).Max() + 1;
        var source = new XElement(W + "abstractNum", new XAttribute(W + "abstractNumId", list), new XElement(W + "multiLevelType", new XAttribute(W + "val", "multilevel")));
        for (var i = 0; i < Math.Min(9, levels.Count); i++)
        {
            var level = levels[i]!;
            source.Add(new XElement(W + "lvl", new XAttribute(W + "ilvl", i),
                new XElement(W + "start", new XAttribute(W + "val", (int?)level["start"] ?? 1)),
                new XElement(W + "numFmt", new XAttribute(W + "val", (string?)level["fmt"] ?? "decimal")),
                new XElement(W + "lvlText", new XAttribute(W + "val", (string?)level["text"] ?? string.Empty)),
                new XElement(W + "lvlJc", new XAttribute(W + "val", "left")),
                new XElement(W + "pPr", new XElement(W + "ind", new XAttribute(W + "left", ToTwips((double?)level["left"] ?? 36)), new XAttribute(W + "hanging", ToTwips((double?)level["hang"] ?? 18))))));
        }

        // Mọi abstractNum phải đứng trước mọi num.
        if (root.Elements(W + "abstractNum").LastOrDefault() is { } last)
        {
            last.AddAfterSelf(source);
        }
        else
        {
            root.AddFirst(source);
        }

        var number = new XElement(W + "num", new XAttribute(W + "numId", id), new XElement(W + "abstractNumId", new XAttribute(W + "val", list)));
        if (root.Elements(W + "num").LastOrDefault() is { } end)
        {
            end.AddAfterSelf(number);
        }
        else
        {
            source.Parent!.Elements(W + "abstractNum").Last().AddAfterSelf(number);
        }

        return $"{id}";
    }
}
