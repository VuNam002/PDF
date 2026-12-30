using System.Text;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using static PdfTricc.Application.Common.Word.Docx.DocxNames;

namespace PdfTricc.Application.Common.Word.Docx;

/// <summary>Các kiểu của tài liệu (Normal, Heading 1…), đổi ra CSS để trang soạn thảo hiện đúng.</summary>
internal sealed class DocxStyles
{
    private readonly Dictionary<string, XElement> _styles = [];
    private readonly Dictionary<string, XElement> _spare = []; // kiểu có sẵn của Word mà file này chưa có
    private readonly XDocument? _theme;
    private readonly DocxRunFormat _baseRun;
    private readonly DocxParagraphFormat _baseParagraph;

    public DocxStyles(XDocument? styles, XDocument? theme)
    {
        _theme = theme;
        foreach (var style in styles?.Root!.Elements(W + "style") ?? [])
        {
            if (style.Val("styleId") is { } id)
            {
                _styles.TryAdd(id, style);
            }
        }

        var defaults = styles?.Root!.Element(W + "docDefaults");
        _baseRun = Run(defaults?.Element(W + "rPrDefault")?.Element(W + "rPr")).Over(new DocxRunFormat { Font = "Times New Roman", Size = 10 }); // như Word khi file không nói gì
        _baseParagraph = DocxParagraphFormat.Read(defaults?.Element(W + "pPrDefault")?.Element(W + "pPr"));
        Default = Find("paragraph", s => s.Val("default") is "1" or "true") ?? "Normal";
        AddSpares();
        TableGrid = Find("table", s => NameOf(s) == "table grid") ?? "TableGrid";
    }

    /// <summary>Kiểu của đoạn không ghi kiểu.</summary>
    public string Default { get; }

    public string TableGrid { get; }

    /// <summary>Tên hiện trong danh sách kiểu, theo mã.</summary>
    public List<(string Id, string Label)> Gallery { get; } = [];

    public DocxRunFormat Run(XElement? rPr) => DocxRunFormat.Read(rPr, ThemeFont);

    public XElement? Get(string? id) => id is null ? null : _styles.GetValueOrDefault(id) ?? _spare.GetValueOrDefault(id);

    /// <summary>Kiểu phải chép thêm vào file; null là file đã có.</summary>
    public XElement? Missing(string id) => _styles.ContainsKey(id) ? null : _spare.GetValueOrDefault(id);

    private static string NameOf(XElement style) => (style.Element(W + "name").Val() ?? string.Empty).ToLowerInvariant();

    private string? Find(string type, Func<XElement, bool> test) =>
        _styles.FirstOrDefault(s => s.Value.Val("type") == type && test(s.Value)).Key;

    // Word tiếng Việt đặt mã kiểu khác ("u1" thay cho "Heading1") nên phải tìm theo tên.
    private void AddSpares()
    {
        var known = _styles.Values.Select(NameOf).ToHashSet();
        foreach (var style in DocxBlank.Styles.Where(s => s.Val("type") is "paragraph" or "table" && !known.Contains(NameOf(s))))
        {
            var id = style.Val("styleId")!;
            while (_styles.ContainsKey(id))
            {
                id += "_";
            }

            style.SetAttributeValue(W + "styleId", id);
            style.SetAttributeValue(W + "default", null);
            if (style.Val("type") == "paragraph")
            {
                foreach (var name in new[] { "basedOn", "next" })
                {
                    style.Element(W + name)?.SetAttributeValue(W + "val", Default);
                }
            }
            else if (_styles.Count > 0)
            {
                style.Drop("basedOn"); // chỉ để tựa vào "Normal Table", là kiểu mặc định sẵn rồi
            }

            _spare[id] = style;
        }

        var all = _styles.Concat(_spare).Where(s => s.Value.Val("type") == "paragraph").ToList();
        foreach (var (name, label) in DocxBlank.Gallery)
        {
            if (all.FirstOrDefault(s => NameOf(s.Value) == name).Key is { } id)
            {
                Gallery.Add((id, label));
            }
        }

        // Thêm các kiểu riêng mà người viết tài liệu đã đặt.
        foreach (var (id, style) in _styles)
        {
            if (style.Val("type") == "paragraph" && style.Element(W + "qFormat") is not null && Gallery.All(g => g.Id != id) && style.Flag("semiHidden") != true && style.Element(W + "name").Val() is { } name)
            {
                Gallery.Add((id, name));
            }
        }
    }

    private string? ThemeFont(string name)
    {
        var fonts = _theme?.Root?.Element(A + "themeElements")?.Element(A + "fontScheme");
        var group = fonts?.Element(A + (name.StartsWith("major", StringComparison.Ordinal) ? "majorFont" : "minorFont"));
        return (string?)group?.Element(A + "latin")?.Attribute("typeface") is { Length: > 0 } font ? font : null;
    }

    /// <summary>Kiểu này và các kiểu nó dựa vào, gần nhất đứng trước.</summary>
    private IEnumerable<XElement> Chain(string? id)
    {
        var passed = new HashSet<string>();
        while (id is not null && passed.Add(id) && Get(id) is { } style)
        {
            yield return style;
            id = style.Element(W + "basedOn").Val();
        }
    }

    private DocxRunFormat RunOf(string id) => Chain(id).Aggregate(new DocxRunFormat(), (sum, s) => sum.Over(Run(s.Element(W + "rPr"))));

    private DocxParagraphFormat ParagraphOf(string id) => Chain(id).Aggregate(new DocxParagraphFormat(), (sum, s) => sum.Over(DocxParagraphFormat.Read(s.Element(W + "pPr"))));

    /// <summary>Danh sách gắn sẵn trong kiểu, ví dụ tiêu đề có đánh số.</summary>
    public (string? Num, int? Level) ListOf(string? id)
    {
        foreach (var numbering in Chain(id).Select(s => s.Element(W + "pPr")?.Element(W + "numPr")).OfType<XElement>())
        {
            if (numbering.Element(W + "numId").Val() is { } num)
            {
                return (num, (int?)Number(numbering.Element(W + "ilvl").Val()));
            }
        }

        return (null, null);
    }

    /// <summary>Viền và lề ô mà kiểu bảng quy định.</summary>
    public XElement? TableProperty(string? id, string name) =>
        Chain(id).Select(s => s.Element(W + "tblPr")?.Element(W + name)).FirstOrDefault(e => e is not null);

    /// <summary>Dòng đơn cao gấp mấy lần cỡ chữ; mỗi phông một khác.</summary>
    private static double LineOf(string? font) => font switch
    {
        "Calibri" or "Calibri Light" or "Aptos" => 1.22,
        "Times New Roman" or "Arial" => 1.15,
        "Segoe UI" => 1.33,
        "Tahoma" or "Verdana" => 1.21,
        _ => 1.17,
    };

    public string ToCss()
    {
        var css = new StringBuilder();
        var first = _baseParagraph.Line is null ? _baseParagraph with { Line = "a240" } : _baseParagraph;
        css.Append($"#doc p{{--f:{DocxNames.Text(LineOf(_baseRun.Font))};{first.ToCss()}{_baseRun.ToCss(line: false)}}}\n");
        foreach (var (id, style) in _styles.Concat(_spare))
        {
            var name = Quote(id);
            switch (style.Val("type"))
            {
                case "paragraph":
                    var run = RunOf(id);
                    css.Append($"#doc p[data-style={name}][data-style]{{{ParagraphOf(id).ToCss()}{run.ToCss(line: false)}{(run.Font is { } font ? $"--f:{DocxNames.Text(LineOf(font))};" : string.Empty)}}}\n");
                    if (run.LineCss is { } line)
                    {
                        css.Append($"#doc p[data-style={name}]>span{{text-decoration-line:{line}}}\n");
                    }

                    if (Chain(id).Select(s => s.Element(W + "pPr").Flag("contextualSpacing")).FirstOrDefault(f => f is not null) == true)
                    {
                        css.Append($"#doc p[data-style={name}][data-style]:has(+p[data-style={name}]){{margin-bottom:0}}#doc p[data-style={name}]+p[data-style={name}][data-style]{{margin-top:0}}\n");
                    }

                    break;

                case "character":
                    css.Append($"#doc span[data-c={name}]{{{RunOf(id).ToCss()}}}\n");
                    break;

                case "table":
                    css.Append($"#doc table[data-ts={(id == TableGrid ? "grid" : name)}] p{{{ParagraphOf(id).ToCss()}{RunOf(id).ToCss(line: false)}}}\n");
                    break;
            }
        }

        return css.ToString();
    }

    private static string Quote(string id) => "\"" + new string(id.Where(c => c is not ('"' or '\\' or '<' or '\n' or '\r')).ToArray()) + "\"";

    public JsonObject ToJson()
    {
        var all = new JsonObject();
        foreach (var (id, style) in _styles.Concat(_spare).Where(s => s.Value.Val("type") == "paragraph"))
        {
            var item = new JsonObject();
            if (style.Element(W + "next").Val() is { } next && next != id)
            {
                item["next"] = next;
            }

            if (NameOf(style) is ['h', 'e', 'a', 'd', 'i', 'n', 'g', ' ', >= '1' and <= '9' and var level])
            {
                item["heading"] = level - '0';
            }

            var list = ListOf(id);
            if (list.Num is { } num and not "0")
            {
                item["num"] = num;
                item["lvl"] = list.Level ?? 0;
            }

            all[id] = item;
        }

        return all;
    }
}
