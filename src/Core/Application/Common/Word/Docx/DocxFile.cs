using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using System.Xml;
using System.Xml.Linq;
using static PdfTricc.Application.Common.Word.Docx.DocxNames;

namespace PdfTricc.Application.Common.Word.Docx;

/// <summary>File .docx không mở được, kèm câu giải thích cho người dùng.</summary>
public sealed class DocxException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Một file .docx đang soạn. Đọc thành HTML cho trang soạn thảo (editor.js), rồi ghép phần đã sửa vào lại đúng file gốc.
/// Mỗi khối, mỗi mảnh chữ, mỗi thứ chưa sửa được đều có mã; khi lưu, thứ gì không đổi thì chép nguyên XML gốc theo mã đó.
/// </summary>
public sealed partial class DocxFile
{
    private readonly byte[] _source;
    private readonly DocxPackage _package;
    private readonly string _main; // thường là word/document.xml
    private readonly XDocument _document;
    private readonly XDocument? _numberingXml;
    private readonly DocxStyles _styles;
    private readonly DocxNumbering _numbering;
    private readonly Dictionary<string, string> _links;
    private readonly Dictionary<string, string> _addresses; // liên kết ra trang web
    private readonly Dictionary<string, string> _footnoteTexts;
    private readonly Dictionary<string, XElement> _comments;

    private readonly Dictionary<string, List<XElement>> _blocks = []; // khối → phần tử gốc
    private readonly Dictionary<string, XElement?> _runs = []; // mảnh chữ → rPr gốc
    private readonly Dictionary<string, XElement> _hyperlinks = [];
    private readonly Dictionary<string, Kept> _kept = [];
    private readonly Dictionary<string, XElement> _keptOwners = []; // mã của thứ được giữ → đoạn gốc chứa nó
    private readonly Dictionary<string, List<string>> _marks = []; // đoạn → các dấu ẩn (dấu trang, chú thích) nằm trong nó
    private readonly Dictionary<string, List<XElement>> _before = []; // phần tử ẩn giữa các khối, đi kèm khối đứng sau
    private readonly Dictionary<string, List<XElement>> _after = [];
    private readonly List<string> _topLevel = [];
    private readonly JsonObject _images = new();
    private readonly Dictionary<string, string> _lockedBlocks = []; // khối chỉ xem → tên loại
    private readonly HashSet<string> _locked = []; // tên các loại nội dung chỉ xem được
    private int _next;
    private int _footnotes;
    private bool _isInsideLocked;

    /// <param name="Element">Phần tử gốc để chép lại.</param>
    /// <param name="Label">Tên cho người dùng hiểu khi nó bị xoá; null là không cần báo.</param>
    private sealed record Kept(XElement Element, string? Label, double Width = 0, double Height = 0);

    private DocxFile(byte[] source)
    {
        _source = source;
        _package = DocxPackage.Read(source);
        _main = _package.Linked(string.Empty, "officeDocument") ?? throw new InvalidDataException("Không có phần nội dung chính.");
        _document = _package.Xml(_main) ?? throw new InvalidDataException("Không có phần nội dung chính.");
        if (_document.Root!.Name != W + "document" || Body is null)
        {
            throw new DocxException("File lưu theo kiểu Word chưa mở được ở đây. Hãy mở bằng Microsoft Word, lưu thành “Word Document (*.docx)” rồi thử lại.");
        }

        _links = _package.Links(_main);
        _addresses = _package.ExternalLinks(_main);
        _footnoteTexts = NotesOf("footnotes", "footnote");
        _comments = _package.Xml(_package.Linked(_main, "comments"))?.Root!.Elements(W + "comment").Where(c => c.Val("id") is not null).GroupBy(c => c.Val("id")!).ToDictionary(g => g.Key, g => g.First()) ?? [];
        _numberingXml = _package.Xml(_package.Linked(_main, "numbering"));
        _numbering = new DocxNumbering(_numberingXml);
        _styles = new DocxStyles(_package.Xml(_package.Linked(_main, "styles")), _package.Xml(_package.Linked(_main, "theme")));
        Html = Build();
        Setup = ReadSetup();
    }

    public static DocxFile Create() => new(DocxBlank.Create());

    /// <exception cref="DocxException">File hỏng, có mật khẩu hoặc không phải .docx.</exception>
    public static DocxFile Open(byte[] file)
    {
        if (file is not [(byte)'P', (byte)'K', ..])
        {
            throw new DocxException("File có mật khẩu, bị hỏng hoặc là file Word đời cũ (.doc). Hãy mở bằng Microsoft Word rồi lưu lại thành .docx không mật khẩu.");
        }

        try
        {
            return new DocxFile(file);
        }
        catch (Exception ex) when (ex is InvalidDataException or XmlException or ArgumentException or FormatException or OverflowException or InvalidOperationException or KeyNotFoundException or NotSupportedException or EndOfStreamException)
        {
            throw new DocxException("File bị hỏng nên không đọc được.", ex);
        }
    }

    private XElement? Body => _document.Root!.Element(W + "body");

    private string Html { get; }

    /// <summary>Có chữ ký điện tử: sửa rồi lưu thì chữ ký không còn giá trị.</summary>
    public bool IsSigned => _package.Names.Any(n => n.StartsWith("_xmlsignatures/", StringComparison.OrdinalIgnoreCase));

    /// <summary>Các kiểu đoạn văn để chọn trên dải công cụ.</summary>
    public IReadOnlyList<(string Id, string Label)> Styles => _styles.Gallery;

    /// <summary>Tên các loại nội dung chỉ xem được, lưu lại vẫn giữ nguyên.</summary>
    public IReadOnlyCollection<string> Locked => _locked;

    /// <summary>Gói dữ liệu gửi cho hàm open() của editor.js.</summary>
    /// <param name="author">Tên ghi vào các chú thích viết thêm.</param>
    /// <param name="isDirty">Nội dung lấy từ bản sao lưu, chưa có trong file nào của người dùng.</param>
    public string ToEditor(string author = "", bool isDirty = false, IEnumerable<string>? fonts = null)
    {
        return new JsonObject
        {
            ["type"] = "open",
            ["session"] = Guid.NewGuid().ToString("N")[..8],
            ["page"] = PageToJson(),
            ["setup"] = Setup.DeepClone(),
            ["comments"] = CommentsToJson(),
            ["author"] = author,
            ["dirty"] = isDirty,
            ["plain"] = _styles.Default,
            ["gallery"] = new JsonArray([.. Styles.Select(s => (JsonNode?)new JsonArray(s.Id, s.Label))]),
            ["fonts"] = new JsonArray([.. (fonts ?? []).Select(f => (JsonNode?)f)]),
            ["styles"] = _styles.ToJson(),
            ["nums"] = _numbering.ToJson(),
            ["css"] = _styles.ToCss(),
            ["html"] = Html,
            ["images"] = _images.DeepClone(),
            ["note"] = _locked.Count == 0 ? null : $"Phần chưa sửa được ở đây: {string.Join(", ", _locked)}. Các phần này chỉ để xem, khi lưu vẫn giữ nguyên trong file.",
        }.ToJsonString();
    }

    /// <summary>Khổ giấy và lề của phần đầu tiên, tính bằng điểm.</summary>
    private JsonObject PageToJson()
    {
        var section = Body!.Descendants(W + "sectPr").FirstOrDefault();
        var (size, margin) = (section?.Element(W + "pgSz"), section?.Element(W + "pgMar"));
        return new JsonObject
        {
            ["w"] = Side(size.Val("w"), 595.3), ["h"] = Side(size.Val("h"), 841.9),
            ["top"] = Margin("top"), ["right"] = Margin("right"), ["bottom"] = Margin("bottom"), ["left"] = Margin("left"),
        };

        double Side(string? value, double usual) => Twips(value) is { } points and > 72 and < 4000 ? points : usual;
        double Margin(string name) => Math.Clamp(Math.Abs(Twips(margin.Val(name)) ?? 72), 0, 288);
    }

    private const string TocLabel = "mục lục";

    private string NewId(string kind) => $"{kind}{++_next}";

    // ---- Khối ----

    private string Build()
    {
        var html = new StringBuilder();
        Blocks(html, Body!, _topLevel);
        return html.ToString();
    }

    /// <param name="ids">Nhận mã các khối theo thứ tự, để biết sau này có gì bị đổi chỗ không.</param>
    private void Blocks(StringBuilder html, XElement parent, List<string>? ids = null)
    {
        var pending = new List<XElement>();
        string? last = null;
        var children = parent.Elements().ToList();
        for (var i = 0; i < children.Count; i++)
        {
            var child = children[i];
            var id = NewId("b");
            if (child.Name == W + "p")
            {
                // Trường (mục lục, chỉ mục…) trải qua nhiều đoạn: tách ra là hỏng, nên khoá cả cụm.
                var depth = Depth(child);
                if (depth > 0)
                {
                    var group = new List<XElement> { child };
                    while (depth > 0 && i + 1 < children.Count && children[i + 1].Name != W + "sectPr")
                    {
                        group.Add(children[++i]);
                        depth += Depth(children[i]);
                    }

                    LockedBlock(html, id, group, group.Descendants(W + "instrText").Any(c => c.Value.TrimStart().StartsWith("TOC", StringComparison.OrdinalIgnoreCase)) ? TocLabel : "trường tự động");
                }
                else
                {
                    _blocks[id] = [child];
                    Paragraph(html, id, child);
                }
            }
            else if (child.Name == W + "tbl")
            {
                _blocks[id] = [child];
                if (IsPlain(child))
                {
                    Table(html, id, child);
                }
                else
                {
                    LockedBlock(html, id, [child], "bảng có cấu trúc đặc biệt");
                }
            }
            else if (child.Name == W + "sdt")
            {
                LockedBlock(html, id, [child], child.Descendants(W + "docPartGallery").Any(g => g.Val() == "Table of Contents") ? TocLabel : "ô điền nội dung");
            }
            else if (child.Name == W + "altChunk" || child.Name == W + "customXml" || child.Name == W + "ins" || child.Name == W + "del")
            {
                LockedBlock(html, id, [child], "nội dung nhúng");
            }
            else
            {
                if (child.Name != W + "sectPr" && child.Name != W + "tcPr" && child.Name != W + "sdtPr")
                {
                    pending.Add(child); // dấu trang, chú thích… nằm giữa hai đoạn
                }

                continue;
            }

            if (pending.Count > 0)
            {
                _before[id] = pending;
                pending = [];
            }

            ids?.Add(id);
            last = id;
        }

        if (pending.Count > 0 && last is not null)
        {
            _after[last] = pending;
        }
    }

    private static int Depth(XElement element) => element.Descendants(W + "fldChar").Sum(f => f.Val("fldCharType") switch { "begin" => 1, "end" => -1, _ => 0 });

    /// <summary>Khối chỉ xem: vẫn hiện nội dung bên trong, nhưng trang soạn thảo không cho sửa.</summary>
    private void LockedBlock(StringBuilder html, string id, List<XElement> elements, string label)
    {
        _blocks[id] = elements;
        if (!_isInsideLocked)
        {
            _lockedBlocks[id] = label;
        }

        Lock(label);
        html.Append($"<div class=\"kb\" data-id=\"{id}\"{(label == TocLabel ? " data-old=\"toc\"" : string.Empty)} contenteditable=\"false\" title=\"Phần này chỉ xem, chưa sửa được ở đây\">");
        var outer = _isInsideLocked;
        _isInsideLocked = true;
        foreach (var element in elements)
        {
            if (element.Name == W + "p")
            {
                Paragraph(html, NewId("b"), element);
            }
            else
            {
                Blocks(html, element.Name == W + "tbl" ? new XElement(W + "body", new XElement(W + "p", new XElement(W + "r", new XElement(W + "t", TextOf(element))))) : element.Element(W + "sdtContent") ?? element);
            }
        }

        _isInsideLocked = outer;
        html.Append("</div>");
    }

    private void Lock(string label)
    {
        if (!_isInsideLocked)
        {
            _locked.Add(label);
        }
    }

    private void Paragraph(StringBuilder html, string id, XElement p)
    {
        var pPr = p.Element(W + "pPr");
        var style = pPr?.Element(W + "pStyle").Val() is { } named && _styles.Get(named) is not null ? named : _styles.Default;
        html.Append("<p data-id=\"").Append(id).Append("\" data-style=\"").Append(Encode(style)).Append('"');
        if (ListOf(pPr, style) is { } list)
        {
            html.Append($" data-num=\"{Encode(list.Num)}\" data-lvl=\"{list.Level}\"");
        }

        var format = DocxParagraphFormat.Read(pPr);
        if (format.Line is { } spacing)
        {
            html.Append($" data-line=\"{spacing}\"");
        }

        if (pPr?.Element(W + "sectPr") is not null)
        {
            html.Append(" data-sect=\"\"");
        }

        if (pPr?.Element(W + "framePr").DropLines() is { } drop)
        {
            html.Append($" data-drop=\"{Encode(drop)}\"");
        }

        var css = new StringBuilder(format.ToCss());
        var flags = string.Concat(ParagraphFlags.Where(f => pPr.Flag(f.Name) == true).Select(f => f.Code));
        if (flags.Length > 0)
        {
            html.Append($" data-fl=\"{flags}\"");
            css.Append(flags.Contains('p') ? "break-before:column;" : string.Empty).Append(flags.Contains('k') ? "break-after:avoid;" : string.Empty).Append(flags.Contains('l') ? "break-inside:avoid;" : string.Empty);
        }

        if (pPr?.Element(W + "pBdr") is { } lines)
        {
            foreach (var line in lines.Elements().Where(l => l.Name.LocalName is "top" or "left" or "bottom" or "right" && l.Val() is not (null or "nil" or "none")))
            {
                css.Append($"border-{line.Name.LocalName}:{BorderCss(line)};");
            }

            if (lines.Element(W + "between") is { } between && between.Val() is not (null or "nil" or "none"))
            {
                css.Append($"--mid:{BorderCss(between)};"); // kẻ giữa các đoạn liền nhau, xem joinBorders của editor.js
            }

            css.Append("padding:1pt 4pt;");
        }

        if (DocxRunFormat.Hex(pPr?.Element(W + "shd").Val("fill")) is { } shade)
        {
            css.Append($"background-color:#{shade};");
        }

        if (css.Length > 0)
        {
            html.Append(" style=\"").Append(css).Append('"');
        }

        html.Append('>');
        var content = new Inline(this, id, p);
        content.Add(p);
        if (!content.HasText)
        {
            // Đoạn trống: chữ sắp gõ lấy định dạng của dấu hết đoạn.
            var mark = pPr?.Element(W + "rPr");
            var own = mark is null ? null : new XElement(W + "rPr", mark.Elements().Where(e => e.Name != W + "ins" && e.Name != W + "del" && e.Name != W + "rPrChange"));
            content.Text("<br>", own);
        }
        else if (content.EndsWithBreak)
        {
            content.Html.Append("<br>");
        }

        html.Append(content.Html).Append("</p>");
    }

    /// <summary>Cách ngắt trang của đoạn, mỗi cái một chữ trong editor.js.</summary>
    private static readonly (char Code, string Name)[] ParagraphFlags = [('p', "pageBreakBefore"), ('k', "keepNext"), ('l', "keepLines")];

    private (string Num, int Level)? ListOf(XElement? pPr, string style)
    {
        var own = pPr?.Element(W + "numPr");
        var (num, level) = _styles.ListOf(style);
        var id = own?.Element(W + "numId").Val() ?? num;
        if (id is null or "0")
        {
            return null;
        }

        return (id, (int)Math.Clamp(Number(own?.Element(W + "ilvl").Val()) ?? level ?? _numbering.LevelFor(id, style), 0, 8));
    }

    private static string Encode(string text) => WebUtility.HtmlEncode(text);

    private static string TextOf(XElement element) => string.Join(' ', element.Descendants(W + "p").Select(p => string.Concat(p.Descendants(W + "t").Select(t => t.Value))).Where(t => t.Length > 0));

    // ---- Bảng ----

    /// <summary>false khi hàng, ô nằm trong thẻ bọc lạ (theo dõi thay đổi, ô điền): sửa cấu trúc bảng sẽ làm mất chúng.</summary>
    private static bool IsPlain(XElement table) =>
        table.Element(W + "tr") is not null
        && table.Elements().All(e => e.Name == W + "tblPr" || e.Name == W + "tblGrid" || e.Name == W + "tr" || IsLooseMark(e))
        && table.Elements(W + "tr").All(r => r.Elements().All(e => e.Name == W + "trPr" || e.Name == W + "tblPrEx" || e.Name == W + "tc" || IsLooseMark(e))
            && r.Elements(W + "tc").Any()
            && r.Element(W + "trPr") is var row && row?.Element(W + "ins") is null && row?.Element(W + "del") is null);

    private static bool IsLooseMark(XElement element) =>
        element.Name.Namespace == W && element.Name.LocalName is "bookmarkStart" or "bookmarkEnd" or "commentRangeStart" or "commentRangeEnd" or "permStart" or "permEnd" or "proofErr";

    private void Table(StringBuilder html, string id, XElement table)
    {
        var properties = table.Element(W + "tblPr");
        var style = properties?.Element(W + "tblStyle").Val();
        var grid = table.Element(W + "tblGrid")?.Elements(W + "gridCol").Select(c => Twips(c.Val("w")) ?? 0).ToList() ?? [];
        var rows = table.Elements(W + "tr").ToList();
        var cells = rows.Select(Cells).ToList();
        var columns = cells.Max(r => r.Count == 0 ? 0 : r[^1].Column + r[^1].Span);
        while (grid.Count < columns)
        {
            grid.Add(0);
        }

        if (grid.Any(w => w < 1)) // file do phần mềm khác tạo hay bỏ trống bề rộng cột
        {
            FillWidths(grid, cells);
        }

        XElement? Border(string side) => properties?.Element(W + "tblBorders")?.Element(W + side) ?? _styles.TableProperty(style, "tblBorders")?.Element(W + side);
        var margin = properties?.Element(W + "tblCellMar") ?? _styles.TableProperty(style, "tblCellMar");
        var padding = $"padding:{Pad("top", 0)} {Pad("right", 5.4)} {Pad("bottom", 0)} {Pad("left", 5.4)};";
        var align = properties?.Element(W + "jc").Val() switch { "center" => "margin:0 auto;", "right" or "end" => "margin-left:auto;", _ => null };
        align ??= $"margin-left:{DocxNames.Text((properties?.Element(W + "tblInd") is { } indent && indent.Val("type") is not "pct" ? Twips(indent.Val("w")) ?? 0 : 0) - 5.4)}pt;";
        html.Append($"<table data-id=\"{id}\" data-ts=\"{(style == _styles.TableGrid ? "grid" : Encode(style ?? string.Empty))}\" style=\"width:{DocxNames.Text(grid.Sum())}pt;{align}\"><colgroup>");
        foreach (var width in grid)
        {
            html.Append($"<col style=\"width:{DocxNames.Text(width)}pt\">");
        }

        html.Append("</colgroup><tbody>");
        for (var r = 0; r < rows.Count; r++)
        {
            var rowId = NewId("w");
            _blocks[rowId] = [rows[r]];
            var height = Twips(rows[r].Element(W + "trPr")?.Element(W + "trHeight").Val());
            html.Append($"<tr data-id=\"{rowId}\"{(rows[r].Element(W + "trPr").Flag("tblHeader") == true ? " data-head=\"1\"" : string.Empty)}{(height is { } h ? $" style=\"height:{DocxNames.Text(h)}pt\"" : string.Empty)}>");
            if (cells[r].Count > 0 && cells[r][0].Column > 0)
            {
                html.Append($"<td class=\"g\" contenteditable=\"false\" colspan=\"{cells[r][0].Column}\"></td>");
            }

            foreach (var cell in cells[r])
            {
                var cellId = NewId("c");
                _blocks[cellId] = [cell.Element];
                var tcPr = cell.Element.Element(W + "tcPr");
                var down = 1;
                if (cell.Merge == "restart")
                {
                    while (r + down < rows.Count && cells[r + down].Any(c => c.Column == cell.Column && c.Merge == "cont"))
                    {
                        down++;
                    }
                }

                var css = new StringBuilder(padding);
                var (top, bottom) = (r == 0 ? "top" : "insideH", r + down == rows.Count ? "bottom" : "insideH");
                var (left, right) = (cell.Column == 0 ? "left" : "insideV", cell.Column + cell.Span >= columns ? "right" : "insideV");
                foreach (var (side, line) in new[] { ("top", top), ("right", right), ("bottom", bottom), ("left", left) })
                {
                    var own = tcPr?.Element(W + "tcBorders")?.Element(W + side);
                    css.Append($"border-{side}:{BorderCss(own ?? Border(line))};");
                }

                if (DocxRunFormat.Hex(tcPr?.Element(W + "shd").Val("fill")) is { } fill)
                {
                    css.Append($"background:#{fill};");
                }

                css.Append(tcPr?.Element(W + "vAlign").Val() switch { "center" => "vertical-align:middle;", "bottom" => "vertical-align:bottom;", _ => string.Empty });

                html.Append($"<td data-id=\"{cellId}\"");
                var slants = SlantSides.Select(side => tcPr?.Element(W + "tcBorders")?.Element(W + side)).OfType<XElement>().Where(l => l.Val() is not (null or "nil" or "none"))
                    .Select(l => $"{l.Name.LocalName}:{l.Val()}:{Number(l.Val("sz")) ?? 4:0}:{DocxRunFormat.Hex(l.Val("color")) ?? "000000"}").ToList();
                if (slants.Count > 0)
                {
                    html.Append($" data-dg=\"{Encode(string.Join(';', slants))}\"");
                }

                if (cell.Span > 1)
                {
                    html.Append($" data-span=\"{cell.Span}\" colspan=\"{cell.Span}\"");
                }

                if (cell.Merge.Length > 0)
                {
                    html.Append($" data-vm=\"{cell.Merge}\"{(cell.Merge == "cont" ? " class=\"vm\"" : down > 1 ? $" rowspan=\"{down}\"" : string.Empty)}");
                }

                html.Append($" style=\"{css}\">");
                Blocks(html, cell.Element);
                html.Append("</td>");
            }

            html.Append("</tr>");
        }

        html.Append("</tbody></table>");

        string Pad(string side, double usual) => DocxNames.Text(Twips(margin?.Element(W + side).Val("w")) ?? usual) + "pt";
    }

    private sealed record Cell(XElement Element, int Column, int Span, string Merge);

    private static List<Cell> Cells(XElement row)
    {
        var at = (int)(Number(row.Element(W + "trPr")?.Element(W + "gridBefore").Val()) ?? 0);
        var cells = new List<Cell>();
        foreach (var tc in row.Elements(W + "tc"))
        {
            var properties = tc.Element(W + "tcPr");
            var span = Math.Clamp((int)(Number(properties?.Element(W + "gridSpan").Val()) ?? 1), 1, 63);
            var merge = properties?.Element(W + "vMerge") is { } v ? v.Val() == "restart" ? "restart" : "cont" : string.Empty;
            cells.Add(new Cell(tc, at, span, merge));
            at += span;
        }

        return cells;
    }

    private static void FillWidths(List<double> grid, List<List<Cell>> rows)
    {
        foreach (var cell in rows.SelectMany(r => r).Where(c => c.Span == 1 && c.Column < grid.Count && grid[c.Column] < 1))
        {
            var width = cell.Element.Element(W + "tcPr")?.Element(W + "tcW");
            grid[cell.Column] = width.Val("type") is "pct" or "auto" ? 0 : Twips(width.Val("w")) ?? 0;
        }

        var missing = grid.Count(w => w < 1);
        var each = missing == 0 ? 0 : Math.Max(30, (450 - grid.Sum()) / missing);
        for (var i = 0; i < grid.Count; i++)
        {
            grid[i] = grid[i] < 1 ? each : grid[i];
        }
    }

    private static readonly string[] SlantSides = ["tl2br", "tr2bl"]; // hai đường chéo của ô

    private static string BorderCss(XElement? border)
    {
        if (border.Val() is null or "nil" or "none")
        {
            return "1px dashed var(--faint)"; // đường lưới mờ như Word hiện, không có khi in
        }

        var width = Math.Clamp((Number(border.Val("sz")) ?? 4) / 8, 0.5, 6);
        var kind = border.Val() switch { "double" => "double", "dashed" or "dashSmallGap" => "dashed", "dotted" => "dotted", _ => "solid" };
        return $"{DocxNames.Text(kind == "double" ? Math.Max(2.25, width * 3) : width)}pt {kind} #{DocxRunFormat.Hex(border.Val("color")) ?? "000000"}";
    }

    // ---- Bên trong đoạn ----

    /// <summary>Dựng phần chữ của một đoạn.</summary>
    private sealed class Inline(DocxFile file, string paragraph, XElement owner)
    {
        private readonly List<XElement> _field = []; // các mảnh của trường đang đọc dở
        private int _depth;

        public StringBuilder Html { get; } = new();

        public bool HasText { get; private set; }

        public bool EndsWithBreak { get; private set; }

        public void Add(XElement parent)
        {
            foreach (var child in parent.Elements())
            {
                var name = child.Name.LocalName;
                if (_depth > 0 || (child.Name == W + "r" && child.Element(W + "fldChar") is not null))
                {
                    _field.Add(child);
                    _depth += Depth(child);
                    if (_depth <= 0)
                    {
                        Field();
                    }
                }
                else if (child.Name.Namespace != W)
                {
                    if (child.Name.Namespace == M)
                    {
                        Keep(child, "công thức", $"<math>{MathHtml(child)}</math>", "k eq", isHtml: true, source: MathText.Read(child));
                    }
                    else
                    {
                        Keep(child, "nội dung nhúng", TextIn(child), "k box");
                    }
                }
                else if (name == "r")
                {
                    Run(child);
                }
                else if (name == "hyperlink")
                {
                    var id = file.NewId("h");
                    file._hyperlinks[id] = child;
                    var url = (string?)child.Attribute(R + "id") is { } link ? file._addresses.GetValueOrDefault(link) : null;
                    var isWeb = Uri.TryCreate(url, UriKind.Absolute, out var address) && address.Scheme is "http" or "https" or "mailto" or "tel";
                    var place = isWeb ? url : child.Val("anchor") is { Length: > 0 } anchor ? "#" + anchor : null;
                    Html.Append($"<a data-h=\"{id}\"{(place is null ? string.Empty : $" title=\"{Encode(place)}\"")}>");
                    Add(child);
                    Html.Append("</a>");
                }
                else if (name is "ins" or "moveTo")
                {
                    Keep(child, "chữ đang theo dõi thay đổi", TextIn(child), "k new");
                }
                else if (name is "del" or "moveFrom")
                {
                    Keep(child, "chữ đang theo dõi thay đổi", string.Concat(child.Descendants(W + "delText").Concat(child.Descendants(W + "t")).Select(t => t.Value)), "k old");
                }
                else if (name is "fldSimple")
                {
                    Keep(child, "trường tự động", TextIn(child), "k");
                }
                else if (name is "sdt" or "smartTag" or "customXml" or "dir" or "bdo")
                {
                    Keep(child, "ô điền nội dung", TextIn(child), "k");
                }
                else if (name is not ("pPr" or "proofErr"))
                {
                    Mark(child);
                }
            }

            if (_field.Count > 0 && parent.Name == W + "p")
            {
                Field();
            }
        }

        /// <param name="html">Đã mã hoá.</param>
        public void Text(string html, XElement? rPr)
        {
            var id = file.NewId("r");
            file._runs[id] = rPr;
            var css = file._styles.Run(rPr).ToCss();
            Html.Append($"<span data-r=\"{id}\"");
            if (rPr?.Element(W + "rStyle").Val() is { } style)
            {
                Html.Append($" data-c=\"{Encode(style)}\"");
            }

            if (css.Length > 0)
            {
                Html.Append($" style=\"{css}\"");
            }

            Html.Append('>').Append(html).Append("</span>");
            HasText = true;
            EndsWithBreak = html.EndsWith("<br>", StringComparison.Ordinal);
        }

        private void Run(XElement run)
        {
            var rPr = run.Element(W + "rPr");
            if (rPr.Flag("vanish") == true)
            {
                Mark(run); // chữ ẩn: giữ lại nhưng không hiện
                return;
            }

            var text = new StringBuilder();
            foreach (var child in run.Elements())
            {
                var name = child.Name.LocalName;
                if (child.Name == Mc + "AlternateContent")
                {
                    Other(child, Drawing);
                    continue;
                }

                switch (name)
                {
                    case "rPr" or "lastRenderedPageBreak":
                        break;
                    case "t":
                        text.Append(Encode(child.Value.Replace('\n', ' ')));
                        break;
                    case "tab":
                        text.Append('\t');
                        break;
                    case "noBreakHyphen":
                        text.Append('\u2011');
                        break;
                    case "softHyphen":
                        text.Append('\u00AD');
                        break;
                    case "cr":
                    case "br" when child.Val("type") is null or "textWrapping":
                        text.Append("<br>");
                        break;
                    case "br" when child.Val("type") == "page":
                        Flush();
                        Html.Append("<span class=\"pb\" contenteditable=\"false\"></span>");
                        (HasText, EndsWithBreak) = (true, false);
                        break;
                    case "drawing":
                        Other(child, Drawing);
                        break;
                    case "pict" or "object":
                        Other(child, (part, one) => Keep(one, name == "object" ? "đối tượng nhúng" : "hình vẽ", Boxed(part, name == "object" ? "Đối tượng nhúng" : "Hình vẽ"), "k box"));
                        break;
                    case "footnoteReference":
                        Other(child, (part, one) => Keep(one, "cước chú", $"{++file._footnotes}", "k fn", string.Empty, file._footnoteTexts.GetValueOrDefault(part.Val("id") ?? string.Empty)));
                        break;
                    case "endnoteReference":
                        Other(child, (_, one) => Keep(one, "cước chú cuối tài liệu", "*", "k", "vertical-align:super;"));
                        break;
                    case "sym":
                        Other(child, (part, one) => Keep(one, "ký hiệu đặc biệt", Symbol(part), "k"));
                        break;
                    default:
                        Other(child, (_, one) => Mark(one)); // dấu chú thích, ngắt cột…
                        break;
                }
            }

            Flush();

            void Flush()
            {
                if (text.Length > 0)
                {
                    Text(text.ToString(), rPr);
                    text.Clear();
                }
            }

            // Thứ lạ nằm chung mảnh với chữ: cho nó một mảnh riêng để chữ hai bên vẫn sửa được.
            void Other(XElement child, Action<XElement, XElement> show)
            {
                Flush();
                show(child, new XElement(W + "r", rPr, child));
            }
        }

        private static string Symbol(XElement symbol) =>
            int.TryParse(symbol.Val("char"), System.Globalization.NumberStyles.HexNumber, null, out var code) && code is > 32 and < 0xF000 ? char.ConvertFromUtf32(code is >= 0xD800 and <= 0xDFFF ? '•' : code) : "•";

        private void Drawing(XElement child, XElement run)
        {
            var frame = child.Name == W + "drawing" ? child.Elements().FirstOrDefault() : null;
            var blip = frame?.Element(A + "graphic")?.Element(A + "graphicData")?.Element(Pic + "pic")?.Element(Pic + "blipFill")?.Element(A + "blip");
            var (width, height) = ((Number((string?)frame?.Element(Wp + "extent")?.Attribute("cx")) ?? 0) / Emu, (Number((string?)frame?.Element(Wp + "extent")?.Attribute("cy")) ?? 0) / Emu);
            if (blip is not null && file.Picture((string?)blip.Attribute(R + "embed")) is { } source)
            {
                var id = file.NewId("k");
                file._kept[id] = new Kept(run, null, width, height);
                file._keptOwners[id] = owner;
                var make = (string?)frame?.Element(Wp + "docPr")?.Attribute("title") is { } title && title.StartsWith(MakePrefix, StringComparison.Ordinal) ? $" data-make=\"{Encode(title[MakePrefix.Length..])}\"" : string.Empty;
                Html.Append($"<img data-k=\"{id}\" data-src=\"{Encode(source)}\"{make} style=\"width:{DocxNames.Text(width)}pt;height:{DocxNames.Text(height)}pt\">");
                (HasText, EndsWithBreak) = (true, false);
                return;
            }

            var kind = (string?)child.Descendants(A + "graphicData").FirstOrDefault()?.Attribute("uri") ?? string.Empty;
            var name = kind.EndsWith("/chart", StringComparison.Ordinal) || kind.EndsWith("/chartex", StringComparison.Ordinal) ? "Biểu đồ" : kind.EndsWith("/diagram", StringComparison.Ordinal) ? "SmartArt" : blip is not null ? "Ảnh" : "Hình vẽ";
            Keep(run, name == "SmartArt" ? name : name.ToLowerInvariant(), Boxed(child, name), "k box");
        }

        private static string Boxed(XElement element, string name)
        {
            // Hộp chữ ghi hai lần (kiểu mới và kiểu cũ), chỉ lấy một.
            var text = TextOf(element.Element(Mc + "Choice") ?? element);
            return text.Length == 0 ? $"[{name}]" : $"[{name}] {(text.Length > 300 ? text[..300] + "…" : text)}";
        }

        private static string TextIn(XElement element) =>
            string.Concat(element.Descendants().Select(e => e.Name.LocalName switch { "t" => e.Value, "tab" when e.Parent?.Name == W + "r" => "\t", "br" => "\n", _ => string.Empty }));

        private void Field()
        {
            // Phần sau "separate" là kết quả đang hiện, phần trước là công thức của trường.
            var (depth, shown, text) = (0, false, new StringBuilder());
            foreach (var part in _field.SelectMany(f => f.DescendantsAndSelf()))
            {
                if (part.Name == W + "fldChar")
                {
                    var kind = part.Val("fldCharType");
                    depth += kind switch { "begin" => 1, "end" => -1, _ => 0 };
                    shown = kind == "separate" || (kind != "begin" && shown && depth > 0);
                }
                else if (shown && part.Name == W + "t")
                {
                    text.Append(part.Value);
                }
            }

            var holder = new XElement(W + "holder", _field); // nhiều mảnh trong một mã, xem Append ở phần lưu
            (_depth, var css) = (0, file._styles.Run(_field.Select(f => f.Element(W + "rPr")).LastOrDefault(r => r is not null)).ToCss());
            _field.Clear();
            Keep(holder, "trường tự động", text.ToString(), "k", css);
        }

        private void Keep(XElement element, string label, string text, string kind, string css = "", string? title = null, bool isHtml = false, string? source = null)
        {
            var id = file.NewId("k");
            file._kept[id] = new Kept(element, file._isInsideLocked ? null : label);
            file._keptOwners[id] = owner;
            file.Lock(label);
            Html.Append($"<span class=\"{kind}\" data-k=\"{id}\" contenteditable=\"false\" title=\"{Encode(title ?? $"Phần này chỉ xem: {label}")}\"{(css.Length > 0 ? $" style=\"{css}\"" : string.Empty)}{(source is null ? string.Empty : $" data-q=\"{Encode(source)}\"")}>{(isHtml ? text : Encode(text))}</span>");
            (HasText, EndsWithBreak) = (true, false);
        }

        private void Mark(XElement element)
        {
            var id = file.NewId("k");
            file._kept[id] = new Kept(element, null);
            file._keptOwners[id] = owner;
            if (!file._marks.TryGetValue(paragraph, out var marks))
            {
                file._marks[paragraph] = marks = [];
            }

            marks.Add(id);
            var comment = element.Name.LocalName.StartsWith("commentRange", StringComparison.Ordinal) ? element.Val("id") : element.Element(W + "commentReference").Val("id");
            if (comment is not null && file._comments.ContainsKey(comment))
            {
                var kind = element.Name.LocalName switch { "commentRangeStart" => "cs", "commentRangeEnd" => "ce", _ => "cr" };
                Html.Append($"<span class=\"z {kind}\" data-k=\"{id}\" data-cm=\"{Encode(comment)}\"></span>");
                return;
            }

            var name = element.Name == W + "bookmarkStart" && element.Val("name") is { } bookmark && bookmark != "_GoBack" ? bookmark : null;
            Html.Append(name is null ? $"<span class=\"z\" data-k=\"{id}\"></span>" : $"<span class=\"z bm\" data-k=\"{id}\" data-bm=\"{Encode(name)}\"></span>");
        }
    }

    /// <summary>Đứng đầu dòng ghi cách vẽ của hình dạng, biểu đồ, SmartArt, WordArt, để bấm đúp là sửa lại được.</summary>
    private const string MakePrefix = "N_PDF:";

    /// <summary>Phương trình của Word đổi ra MathML để trình duyệt vẽ; dạng lạ thì hiện phần chữ bên trong.</summary>
    private static string MathHtml(XElement math)
    {
        return string.Concat(math.Elements().Where(e => e.Name.Namespace == M).Select(Show));

        static string Part(XElement parent, string name) => $"<mrow>{(parent.Element(M + name) is { } part ? MathHtml(part) : string.Empty)}</mrow>";

        static string? Setting(XElement e, string name) => (string?)e.Element(M + (e.Name.LocalName + "Pr"))?.Element(M + name)?.Attribute(M + "val");

        static string Show(XElement e)
        {
            switch (e.Name.LocalName)
            {
                case "r":
                    var text = string.Concat(e.Elements(M + "t").Select(t => t.Value));
                    var tag = text.Length > 0 && text.All(c => char.IsDigit(c) || c is '.' or ',') ? "mn" : text.Any(char.IsLetter) ? "mi" : "mo";
                    return text.Length == 0 ? string.Empty : $"<{tag}>{Encode(text)}</{tag}>";
                case "f":
                    return $"<mfrac>{Part(e, "num")}{Part(e, "den")}</mfrac>";
                case "sSup":
                    return $"<msup>{Part(e, "e")}{Part(e, "sup")}</msup>";
                case "sSub":
                    return $"<msub>{Part(e, "e")}{Part(e, "sub")}</msub>";
                case "sSubSup":
                    return $"<msubsup>{Part(e, "e")}{Part(e, "sub")}{Part(e, "sup")}</msubsup>";
                case "rad":
                    return e.Element(M + "deg") is { HasElements: true } ? $"<mroot>{Part(e, "e")}{Part(e, "deg")}</mroot>" : $"<msqrt>{Part(e, "e")}</msqrt>";
                case "nary":
                    return $"<munderover><mo>{Encode(Setting(e, "chr") ?? "∫")}</mo>{Part(e, "sub")}{Part(e, "sup")}</munderover>{Part(e, "e")}";
                case "limLow":
                    return $"<munder>{Part(e, "e")}{Part(e, "lim")}</munder>";
                case "limUpp":
                    return $"<mover>{Part(e, "e")}{Part(e, "lim")}</mover>";
                case "d":
                    var inside = string.Join($"<mo>{Encode(Setting(e, "sepChr") ?? "|")}</mo>", e.Elements(M + "e").Select(MathHtml));
                    return $"<mrow><mo>{Encode(Setting(e, "begChr") ?? "(")}</mo>{inside}<mo>{Encode(Setting(e, "endChr") ?? ")")}</mo></mrow>";
                case "m":
                    return $"<mtable>{string.Concat(e.Elements(M + "mr").Select(r => $"<mtr>{string.Concat(r.Elements(M + "e").Select(c => $"<mtd>{MathHtml(c)}</mtd>"))}</mtr>"))}</mtable>";
                case "eqArr":
                    return $"<mtable>{string.Concat(e.Elements(M + "e").Select(c => $"<mtr><mtd>{MathHtml(c)}</mtd></mtr>"))}</mtable>";
                case var name when name.EndsWith("Pr", StringComparison.Ordinal):
                    return string.Empty;
                default:
                    return $"<mrow>{MathHtml(e)}</mrow>";
            }
        }
    }

    /// <summary>Phần chữ của tài liệu, mỗi đoạn một dòng.</summary>
    public string PlainText() => string.Join('\n', Body!.Descendants(W + "p").Select(p => string.Concat(p.Descendants().Select(e => e.Name == W + "t" ? e.Value : e.Name == W + "tab" && e.Parent?.Name == W + "r" ? "\t" : string.Empty))));

    // Tên ô có thể bị cắt làm nhiều mảnh chữ vì định dạng khác nhau: giá trị đặt vào mảnh đầu, bỏ phần còn lại ở các mảnh sau.
    private static void FillField(List<XElement> texts, string field, string value)
    {
        for (var next = 0; ;)
        {
            var all = string.Concat(texts.Select(t => t.Value));
            var start = all.IndexOf(field, next, StringComparison.OrdinalIgnoreCase);
            if (start < 0)
            {
                return;
            }

            var (at, end, isFirst) = (0, start + field.Length, true);
            foreach (var text in texts)
            {
                var (old, begin) = (text.Value, at);
                at += old.Length;
                var (cut, stop) = (Math.Max(start - begin, 0), Math.Min(end - begin, old.Length));
                if (cut >= stop)
                {
                    continue;
                }

                text.Value = old[..cut] + (isFirst ? value : string.Empty) + old[stop..];
                text.SetAttributeValue(XNamespace.Xml + "space", "preserve");
                isFirst = false;
            }

            next = start + value.Length;
        }
    }

    /// <summary>Trộn thư: thay các ô «Tên cột» bằng giá trị của một người nhận.</summary>
    public static byte[] Fill(byte[] file, IReadOnlyDictionary<string, string> values)
    {
        var package = DocxPackage.Read(file);
        foreach (var part in package.Names.Where(n => n.StartsWith("word/", StringComparison.OrdinalIgnoreCase) && n.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)).ToList())
        {
            if (package.Xml(part) is not { } xml || !xml.Descendants(W + "t").Any(t => t.Value.Contains('«')))
            {
                continue;
            }

            foreach (var texts in xml.Descendants(W + "t").GroupBy(t => t.Ancestors(W + "p").FirstOrDefault()).Select(g => g.ToList()).ToList())
            {
                foreach (var (name, value) in values)
                {
                    FillField(texts, $"«{name}»", new string(value.Where(c => XmlConvert.IsXmlChar(c) || char.IsSurrogate(c)).ToArray()));
                }
            }

            package.Write(part, xml);
        }

        return package.ToFile();
    }

    /// <summary>Mã ảnh để trang soạn thảo hiện; null là loại ảnh trình duyệt không vẽ được.</summary>
    private string? Picture(string? link)
    {
        if (link is null || !_links.TryGetValue(link, out var part) || !_package.Has(part))
        {
            return null;
        }

        var type = part[(part.LastIndexOf('.') + 1)..].ToLowerInvariant() switch
        {
            "png" => "image/png", "jpg" or "jpeg" or "jfif" => "image/jpeg", "gif" => "image/gif", "bmp" => "image/bmp", "webp" => "image/webp", "svg" => "image/svg+xml", _ => null,
        };
        if (type is null)
        {
            return null;
        }

        _images[part] ??= new JsonObject { ["type"] = type, ["data"] = Convert.ToBase64String(_package[part]) };
        return part;
    }
}
