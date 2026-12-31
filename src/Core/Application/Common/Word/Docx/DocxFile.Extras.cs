using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using static PdfTricc.Application.Common.Word.Docx.DocxNames;

namespace PdfTricc.Application.Common.Word.Docx;

/// <summary>Những thứ nằm ngoài dòng chữ chính: thiết lập trang, đầu và chân trang, hình mờ, chú thích, cước chú cuối trang, mục lục.</summary>
public sealed partial class DocxFile
{
    /// <summary>Thiết lập của cả tài liệu lúc mở file, cùng tên với biến setup trong editor.js.</summary>
    private JsonObject Setup { get; }

    private JsonObject ReadSetup()
    {
        var section = Body!.Descendants(W + "sectPr").FirstOrDefault();
        var (head, foot) = (HeaderOf(section, "header"), HeaderOf(section, "footer"));
        var border = section?.Element(W + "pgBorders")?.Elements().FirstOrDefault();
        var settings = _package.Xml(_package.Linked(_main, "settings"))?.Root;
        return new JsonObject
        {
            ["cols"] = (int)Math.Clamp(Number(section?.Element(W + "cols").Val("num")) ?? 1, 1, 3),
            ["border"] = border.Val() switch { null or "nil" or "none" => string.Empty, "double" => "double", _ => Number(border.Val("sz")) >= 12 ? "thick" : "single" },
            ["color"] = settings.Flag("displayBackgroundShape") == true ? DocxRunFormat.Hex(_document.Root!.Element(W + "background").Val("color")) ?? string.Empty : string.Empty,
            ["head"] = head.Text,
            ["headAlign"] = head.Align,
            ["foot"] = foot.Text,
            ["footAlign"] = foot.Align,
            ["mark"] = head.Mark,
            ["first"] = section.Flag("titlePg") == true,
            ["rich"] = head.IsRich || foot.IsRich,
        };
    }

    private sealed record Header(string Text, string Align, string Mark, bool IsRich);

    private Header HeaderOf(XElement? section, string kind)
    {
        var link = (string?)section?.Elements(W + (kind + "Reference")).FirstOrDefault(r => r.Val("type") is null or "default")?.Attribute(R + "id");
        if (link is null || !_links.TryGetValue(link, out var part) || _package.Xml(part)?.Root is not { } root)
        {
            return new Header(string.Empty, "center", string.Empty, false);
        }

        var shapes = root.Descendants().Where(IsWatermark).ToList();
        var mark = (string?)shapes.Elements().FirstOrDefault(e => e.Name.LocalName == "textpath")?.Attribute("string") ?? string.Empty;
        var isRich = root.Descendants().Any(e => e.Name == W + "tbl" || e.Name == W + "drawing" || e.Name == W + "object" || (e.Name == W + "pict" && !e.Descendants().Any(IsWatermark)));
        var lines = root.Descendants(W + "p").Where(p => !p.Ancestors(W + "txbxContent").Any()).Select(p => (Paragraph: p, Text: TokensIn(p))).ToList();
        var first = lines.FirstOrDefault(l => l.Text.Trim().Length > 0);
        var align = DocxParagraphFormat.Read(first.Paragraph?.Element(W + "pPr")).Align is { } own and not "justify" ? own : first.Text is null ? "center" : "left";
        if (first.Text is ['\t', ..]) // kiểu đầu trang của Word: một tab là tới giữa, hai tab là tới lề phải
        {
            align = first.Text is ['\t', '\t', ..] ? "right" : "center";
        }

        return new Header(string.Join('\n', lines.Select(l => l.Text.Trim())).Trim('\n'), align, mark, isRich);
    }

    private static bool IsWatermark(XElement shape) => shape.Name.LocalName == "shape" && ((string?)shape.Attribute("id"))?.Contains("WaterMark", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>Chữ của đoạn, trường số trang đổi thành {PAGE} và {PAGES}.</summary>
    private static string TokensIn(XElement paragraph)
    {
        var text = new StringBuilder();
        var code = new StringBuilder();
        var (inCode, isHidden) = (false, false);
        Walk(paragraph);
        return text.ToString();

        void Walk(XElement parent)
        {
            foreach (var e in parent.Elements())
            {
                switch (e.Name.LocalName)
                {
                    case "pPr" or "rPr" or "pict" or "drawing" or "object" or "AlternateContent" or "del":
                        break;
                    case "fldSimple" when Token(e.Val("instr")) is { } token:
                        text.Append(token);
                        break;
                    case "fldChar" when e.Val("fldCharType") == "begin":
                        code.Clear();
                        (inCode, isHidden) = (true, false);
                        break;
                    case "fldChar":
                        if (inCode && Token(code.ToString()) is { } found)
                        {
                            text.Append(found);
                            isHidden = true;
                        }

                        inCode = false;
                        isHidden &= e.Val("fldCharType") != "end";
                        break;
                    case "instrText":
                        code.Append(e.Value);
                        break;
                    case "t" when !isHidden:
                        text.Append(e.Value);
                        break;
                    case "tab" when !isHidden:
                        text.Append('\t');
                        break;
                    case "br":
                        text.Append('\n');
                        break;
                    default:
                        Walk(e);
                        break;
                }
            }
        }

        static string? Token(string? instruction) => instruction?.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.ToUpperInvariant() switch { "PAGE" => "{PAGE}", "NUMPAGES" => "{PAGES}", _ => null };
    }

    private Dictionary<string, string> NotesOf(string kind, string name)
    {
        var notes = new Dictionary<string, string>();
        foreach (var note in _package.Xml(_package.Linked(_main, kind))?.Root!.Elements(W + name) ?? [])
        {
            if (note.Val("id") is { } id)
            {
                notes[id] = TextOf(note).Trim();
            }
        }

        return notes;
    }

    private JsonObject CommentsToJson()
    {
        var all = new JsonObject();
        foreach (var (id, comment) in _comments)
        {
            all[id] = new JsonObject
            {
                ["author"] = comment.Val("author") ?? string.Empty,
                ["date"] = comment.Val("date"),
                ["text"] = string.Join('\n', comment.Elements(W + "p").Select(p => string.Concat(p.Descendants(W + "t").Select(t => t.Value)))),
            };
        }

        return all;
    }

    private sealed partial class Saver
    {
        private static readonly XNamespace V = "urn:schemas-microsoft-com:vml";
        private static readonly XNamespace O = "urn:schemas-microsoft-com:office:office";

        private readonly Dictionary<string, string> _webLinks = [];
        private readonly Dictionary<string, string> _newComments = []; // mã trong editor.js → mã trong file
        private readonly HashSet<string> _commentReferences = [];
        private XDocument? _notes;
        private int _shape;

        private string WebLink(string url)
        {
            if (!_webLinks.TryGetValue(url, out var id))
            {
                _webLinks[url] = id = _package.Link(file._main, "hyperlink", url, isExternal: true);
            }

            return id;
        }

        /// <summary>Phần phụ của tài liệu theo loại; chưa có thì tạo mới và gắn vào tài liệu.</summary>
        private void WritePart(string kind, string root, Action<XElement> edit)
        {
            var part = file._package.Linked(file._main, kind);
            var isNew = part is null || !_package.Has(part);
            if (isNew)
            {
                part = Beside($"{kind}.xml");
                for (var i = 1; _package.Has(part); i++)
                {
                    part = Beside($"{kind}{i}.xml");
                }
            }

            var xml = _package.Xml(part) ?? new XDocument(new XElement(W + root, new XAttribute(XNamespace.Xmlns + "w", W.NamespaceName)));
            edit(xml.Root!);
            _package.Write(part!, xml);
            if (isNew)
            {
                Attach(part!, kind);
            }
        }

        private static XElement TextRun(string text, params object[] look) =>
            new(W + "r", look.Length > 0 ? new XElement(W + "rPr", look) : null, new XElement(W + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), Clean(text)));

        private static string Clean(string text) => new(text.Where(c => System.Xml.XmlConvert.IsXmlChar(c) || char.IsSurrogate(c)).ToArray());

        private static IEnumerable<XElement> TextParagraphs(string text) => text.ReplaceLineEndings("\n").Split('\n').Select(line => new XElement(W + "p", TextRun(line)));

        /// <param name="lines">Dạng "top:single:4:000000;left:…" như hàm bordersOf của editor.js; bên nào không có là không kẻ.</param>
        private static object[] Borders(string lines, bool isCell)
        {
            var all = lines.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split(':')).Where(l => l.Length == 4).ToDictionary(l => l[0]);
            var result = new List<object>();
            foreach (var side in new[] { "top", "left", "bottom", "right" }.Concat(isCell ? SlantSides : ["between"]))
            {
                if (all.TryGetValue(side, out var line))
                {
                    result.Add(new XElement(W + side, new XAttribute(W + "val", line[1]), new XAttribute(W + "sz", line[2]), new XAttribute(W + "space", isCell ? 0 : side is "left" or "right" ? 4 : 1), new XAttribute(W + "color", line[3])));
                }
                else if (isCell && !SlantSides.Contains(side))
                {
                    result.Add(new XElement(W + side, new XAttribute(W + "val", "nil")));
                }
            }

            return [.. result];
        }

        private static void AlignTable(XElement properties, string align)
        {
            properties.Drop("jc", "tblInd");
            if (align is not ("center" or "right"))
            {
                return;
            }

            // Trong tblPr, jc đứng ngay trước nhóm này.
            var fresh = new XElement(W + "jc", new XAttribute(W + "val", align));
            var next = properties.Elements().FirstOrDefault(e => e.Name.LocalName is "tblCellSpacing" or "tblBorders" or "shd" or "tblLayout" or "tblCellMar" or "tblLook" or "tblCaption" or "tblDescription" or "tblPrChange");
            if (next is null)
            {
                properties.Add(fresh);
            }
            else
            {
                next.AddBeforeSelf(fresh);
            }
        }

        private static void RowProperty(XElement row, string name, XElement? value)
        {
            var properties = row.Element(W + "trPr");
            properties.Drop(name);
            if (value is null)
            {
                return;
            }

            if (properties is null)
            {
                properties = new XElement(W + "trPr");
                if (row.Element(W + "tblPrEx") is { } before)
                {
                    before.AddAfterSelf(properties);
                }
                else
                {
                    row.AddFirst(properties);
                }
            }

            properties.AddFirst(value); // các thuộc tính của hàng đứng thứ tự nào cũng được, trừ dấu theo dõi thay đổi ở cuối
        }

        // ---- Cước chú cuối trang ----

        private XElement Footnote(string text)
        {
            if (_notes is null)
            {
                _notes = _package.Xml(file._package.Linked(file._main, "footnotes")) ?? new XDocument(new XElement(W + "footnotes", new XAttribute(XNamespace.Xmlns + "w", W.NamespaceName),
                    new XElement(W + "footnote", new XAttribute(W + "type", "separator"), new XAttribute(W + "id", -1), new XElement(W + "p", new XElement(W + "r", new XElement(W + "separator")))),
                    new XElement(W + "footnote", new XAttribute(W + "type", "continuationSeparator"), new XAttribute(W + "id", 0), new XElement(W + "p", new XElement(W + "r", new XElement(W + "continuationSeparator"))))));
            }

            var id = Math.Max(0, _notes.Root!.Elements().Select(n => Number(n.Val("id")) ?? 0).DefaultIfEmpty(0).Max()) + 1;
            var raise = new XElement(W + "vertAlign", new XAttribute(W + "val", "superscript"));
            var small = new XElement(W + "sz", new XAttribute(W + "val", 20));
            var paragraphs = text.ReplaceLineEndings("\n").Split('\n').Select(line => new XElement(W + "p", new XElement(W + "pPr", new XElement(W + "spacing", new XAttribute(W + "after", 0), new XAttribute(W + "line", 240), new XAttribute(W + "lineRule", "auto"))), TextRun(" " + line, small))).ToList();
            paragraphs[0].Element(W + "pPr")!.AddAfterSelf(new XElement(W + "r", new XElement(W + "rPr", raise), new XElement(W + "footnoteRef")));
            _notes.Root.Add(new XElement(W + "footnote", new XAttribute(W + "id", id), paragraphs));
            return new XElement(W + "r", new XElement(W + "rPr", raise), new XElement(W + "footnoteReference", new XAttribute(W + "id", id)));
        }

        private void WriteFootnotes()
        {
            if (_notes is not null)
            {
                WritePart("footnotes", "footnotes", root => root.ReplaceAll(_notes.Root!.Attributes(), _notes.Root.Elements()));
            }
        }

        // ---- Chú thích ----

        private IEnumerable<XElement> CommentMark(string key, bool isStart)
        {
            if (data["comments"]?[key] is null)
            {
                return [];
            }

            if (!_newComments.TryGetValue(key, out var id))
            {
                var last = file._comments.Keys.Select(k => Number(k) ?? 0).DefaultIfEmpty(-1).Max();
                _newComments[key] = id = $"{last + 1 + _newComments.Count}";
            }

            if (isStart)
            {
                return [new XElement(W + "commentRangeStart", new XAttribute(W + "id", id))];
            }

            var end = new XElement(W + "commentRangeEnd", new XAttribute(W + "id", id));
            return _commentReferences.Add(id) ? [end, new XElement(W + "r", new XElement(W + "commentReference", new XAttribute(W + "id", id)))] : [end];
        }

        private void WriteComments(XElement body)
        {
            var gone = (data["gone"] as JsonArray ?? new JsonArray()).Select(g => (string)g!).ToHashSet();
            body.Descendants().Where(e => e.Name.Namespace == W && e.Name.LocalName is "commentRangeStart" or "commentRangeEnd" or "commentReference" && e.Val("id") is { } id && gone.Contains(id)).ToList()
                .ForEach(e =>
                {
                    var run = e.Parent;
                    e.Remove();
                    if (run?.Name == W + "r" && run.Elements().All(x => x.Name == W + "rPr"))
                    {
                        run.Remove();
                    }
                });

            var texts = data["comments"] as JsonObject ?? new JsonObject();
            if (gone.Count == 0 && texts.Count == 0)
            {
                return;
            }

            WritePart("comments", "comments", root =>
            {
                root.Elements(W + "comment").Where(c => c.Val("id") is { } id && gone.Contains(id)).Remove();
                foreach (var (key, value) in texts)
                {
                    var content = TextParagraphs((string?)value!["text"] ?? string.Empty).ToList();
                    if (root.Elements(W + "comment").FirstOrDefault(c => c.Val("id") == key) is { } old)
                    {
                        content[^1].Add(old.Elements(W + "p").LastOrDefault()?.Attributes()); // các trả lời của chú thích bám vào mã đoạn này
                        old.ReplaceNodes(content);
                    }
                    else if (_newComments.TryGetValue(key, out var id) && _commentReferences.Contains(id))
                    {
                        var author = (string?)value["author"] is { Length: > 0 } name ? Clean(name) : "Người dùng";
                        var date = DateTime.TryParse((string?)value["date"], null, System.Globalization.DateTimeStyles.AdjustToUniversal, out var time) ? time : DateTime.UtcNow;
                        root.Add(new XElement(W + "comment", new XAttribute(W + "id", id), new XAttribute(W + "author", author), new XAttribute(W + "date", date.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture)), new XAttribute(W + "initials", author[..1]), content));
                    }
                }
            });
        }

        // ---- Mục lục ----

        private XElement Toc(JsonArray items)
        {
            var width = Page("w") - Page("left") - Page("right");
            var columns = (int?)Now("cols") ?? 1;
            width = (width - (36 * (columns - 1))) / columns;
            var lines = items.Select(item => new XElement(W + "p",
                new XElement(W + "pPr",
                    new XElement(W + "tabs", new XElement(W + "tab", new XAttribute(W + "val", "right"), new XAttribute(W + "leader", "dot"), new XAttribute(W + "pos", ToTwips(width)))),
                    new XElement(W + "spacing", new XAttribute(W + "after", 60)),
                    new XElement(W + "ind", new XAttribute(W + "left", (((int?)item!["lv"] ?? 1) - 1) * 220))),
                TextRun((string?)item["x"] ?? string.Empty),
                new XElement(W + "r", new XElement(W + "tab")),
                TextRun((string?)item["n"] ?? string.Empty))).ToList();
            if (lines.Count == 0)
            {
                lines.Add(new XElement(W + "p", new XElement(W + "pPr")));
            }

            lines[0].Element(W + "pPr")!.AddAfterSelf(
                Mark("begin"),
                new XElement(W + "r", new XElement(W + "instrText", new XAttribute(XNamespace.Xml + "space", "preserve"), " TOC \\o \"1-3\" \\h \\z \\u ")),
                Mark("separate"));
            lines.Add(new XElement(W + "p", Mark("end")));
            var title = new XElement(W + "p", new XElement(W + "pPr", new XElement(W + "spacing", new XAttribute(W + "after", 120))), TextRun("Mục lục", new XElement(W + "b"), new XElement(W + "sz", new XAttribute(W + "val", 28))));
            return new XElement(W + "sdt",
                new XElement(W + "sdtPr", new XElement(W + "docPartObj", new XElement(W + "docPartGallery", new XAttribute(W + "val", "Table of Contents")), new XElement(W + "docPartUnique"))),
                new XElement(W + "sdtContent", title, lines));

            static XElement Mark(string kind) => new(W + "r", new XElement(W + "fldChar", new XAttribute(W + "fldCharType", kind)));
        }

        // ---- Thiết lập trang ----

        private JsonObject? Changes => data["setup"] as JsonObject;

        private bool HasChanged(params string[] names) => names.Any(n => Changes?.ContainsKey(n) == true);

        /// <summary>Giá trị hiện tại của một thiết lập, dù có đổi hay không.</summary>
        private JsonNode? Now(string name) => Changes?[name] ?? file.Setup[name];

        private string NowText(string name) => (string?)Now(name) ?? string.Empty;

        private double Page(string side) => (double?)Changes?["page"]?[side] ?? (double)file.PageToJson()[side]!;

        private void WriteSetup(XElement root, XElement body)
        {
            if (Changes is null)
            {
                return;
            }

            if (!body.Descendants(W + "sectPr").Any())
            {
                body.Add(new XElement(W + "sectPr"));
            }

            var sections = body.Descendants(W + "sectPr").ToList();
            if (HasChanged("page"))
            {
                WritePage(sections);
            }

            foreach (var section in sections)
            {
                if (HasChanged("cols"))
                {
                    section.SetSection("cols", new XAttribute(W + "num", (int?)Now("cols") ?? 1), new XAttribute(W + "space", 720));
                }

                if (HasChanged("border"))
                {
                    section.Drop("pgBorders");
                    if (NowText("border") is { Length: > 0 } kind)
                    {
                        section.SetSection("pgBorders", new object[] { new XAttribute(W + "offsetFrom", "page") }.Concat(new[] { "top", "left", "bottom", "right" }.Select(side =>
                            new XElement(W + side, new XAttribute(W + "val", kind == "double" ? "double" : "single"), new XAttribute(W + "sz", kind == "thick" ? 18 : 6), new XAttribute(W + "space", 24), new XAttribute(W + "color", "auto")))).ToArray());
                    }
                }
            }

            if (HasChanged("color"))
            {
                root.Drop("background");
                if (NowText("color") is { Length: 6 } color)
                {
                    root.AddFirst(new XElement(W + "background", new XAttribute(W + "color", color)));
                    WritePart("settings", "settings", ShowBackground);
                }
            }

            WriteHeaders(sections);
        }

        // Chỉ ghi số đo nào thật sự đổi: các phần khác của tài liệu có thể đang dùng khổ giấy, lề riêng.
        private void WritePage(List<XElement> sections)
        {
            var old = file.PageToJson();
            bool Differs(string name) => Math.Abs(Page(name) - (double)old[name]!) > 0.06;
            foreach (var section in sections)
            {
                if (Differs("w") || Differs("h") || section.Element(W + "pgSz") is null)
                {
                    section.SetSection("pgSz", new XAttribute(W + "w", ToTwips(Page("w"))), new XAttribute(W + "h", ToTwips(Page("h"))), Page("w") > Page("h") ? new XAttribute(W + "orient", "landscape") : null!);
                }

                var margin = section.Element(W + "pgMar");
                if (margin is null)
                {
                    section.SetSection("pgMar", new XAttribute(W + "header", 708), new XAttribute(W + "footer", 708), new XAttribute(W + "gutter", 0));
                    margin = section.Element(W + "pgMar")!;
                }

                foreach (var side in new[] { "top", "right", "bottom", "left" })
                {
                    if (Differs(side) || margin.Attribute(W + side) is null)
                    {
                        margin.SetAttributeValue(W + side, ToTwips(Page(side)));
                    }
                }
            }
        }

        private static void ShowBackground(XElement settings)
        {
            settings.Drop("displayBackgroundShape");
            var last = settings.Elements().LastOrDefault(e => e.Name.LocalName is "writeProtection" or "view" or "zoom" or "removePersonalInformation" or "removeDateAndTime" or "doNotDisplayPageBoundaries");
            if (last is null)
            {
                settings.AddFirst(new XElement(W + "displayBackgroundShape"));
            }
            else
            {
                last.AddAfterSelf(new XElement(W + "displayBackgroundShape"));
            }
        }

        private void WriteHeaders(List<XElement> sections)
        {
            var (first, mark) = (sections[0], NowText("mark"));
            string[] types = file._package.Xml(file._package.Linked(file._main, "settings"))?.Root.Flag("evenAndOddHeaders") == true ? ["default", "even"] : ["default"];
            var isNewHead = HasChanged("head", "headAlign");
            if (HasChanged("first"))
            {
                sections.ForEach(s => s.Drop("titlePg"));
                if ((bool?)Now("first") == true)
                {
                    first.SetSection("titlePg");
                    References(first, "header", "first").Concat(References(first, "footer", "first")).ToList().ForEach(r => r.Remove());
                }
            }

            if (HasChanged("mark"))
            {
                // Hình mờ nằm trong đầu trang, nên phải đóng vào mọi đầu trang đang dùng.
                foreach (var id in sections.Elements(W + "headerReference").Select(r => (string?)r.Attribute(R + "id")).Distinct().ToList())
                {
                    if (id is not null && file._links.TryGetValue(id, out var part) && _package.Xml(part) is { } xml)
                    {
                        xml.Root!.Descendants().Where(IsWatermark).Select(s => s.Ancestors(W + "r").FirstOrDefault() ?? s).Distinct().ToList().ForEach(s => s.Remove());
                        if (mark.Length > 0)
                        {
                            var paragraph = xml.Root.Descendants(W + "p").FirstOrDefault();
                            if (paragraph is null)
                            {
                                xml.Root.Add(paragraph = new XElement(W + "p"));
                            }

                            paragraph.Add(Watermark(mark));
                        }

                        _package.Write(part, xml);
                    }
                }
            }

            if (isNewHead || (mark.Length > 0 && HasChanged("mark") && !References(first, "header", "default").Any()))
            {
                Replace("header", types, HeaderXml("hdr", NowText("head"), NowText("headAlign"), mark));
            }

            if (HasChanged("foot", "footAlign"))
            {
                Replace("footer", types, HeaderXml("ftr", NowText("foot"), NowText("footAlign"), string.Empty));
            }

            if (mark.Length > 0 && HasChanged("mark", "first") && first.Flag("titlePg") == true && !References(first, "header", "first").Any())
            {
                Replace("header", ["first"], HeaderXml("hdr", string.Empty, "left", mark));
            }

            static IEnumerable<XElement> References(XElement section, string kind, string type) => section.Elements(W + (kind + "Reference")).Where(r => (r.Val("type") ?? "default") == type);

            // Các phần sau không ghi gì thì dùng theo phần đầu.
            void Replace(string kind, string[] places, XElement content)
            {
                var number = 1;
                while (_package.Has(Beside($"{kind}{number}.xml")))
                {
                    number++;
                }

                var part = Beside($"{kind}{number}.xml");
                _package.Write(part, new XDocument(content));
                var id = Attach(part, kind);
                foreach (var place in places)
                {
                    sections.SelectMany(s => References(s, kind, place)).ToList().ForEach(r => r.Remove());
                    first.AddFirst(new XElement(W + (kind + "Reference"), new XAttribute(W + "type", place), new XAttribute(R + "id", id)));
                }
            }
        }

        private XElement HeaderXml(string root, string text, string align, string mark)
        {
            var lines = text.ReplaceLineEndings("\n").Split('\n').Select(line => new XElement(W + "p",
                new XElement(W + "pPr", new XElement(W + "spacing", new XAttribute(W + "after", 0)), new XElement(W + "jc", new XAttribute(W + "val", align))),
                Regex.Split(line, @"(\{PAGES?\})").Where(p => p.Length > 0).Select(p => p switch
                {
                    "{PAGE}" => Field("PAGE"),
                    "{PAGES}" => Field("NUMPAGES"),
                    _ => TextRun(p),
                }))).ToList();
            if (mark.Length > 0)
            {
                lines[0].Add(Watermark(mark));
            }

            return new XElement(W + root, new XAttribute(XNamespace.Xmlns + "w", W.NamespaceName), new XAttribute(XNamespace.Xmlns + "r", R.NamespaceName), lines);

            static XElement Field(string name) => new(W + "fldSimple", new XAttribute(W + "instr", $" {name} "), TextRun("1"));
        }

        /// <summary>Chữ nghệ thuật nằm chéo sau nội dung, đúng kiểu Word tự tạo nên Word nhận ra để sửa hay xoá được.</summary>
        private XElement Watermark(string text)
        {
            var width = Math.Min(500, (Page("w") - Page("left") - Page("right")) * 1.05);
            var height = Math.Min(150, width / Math.Max(2, text.Length) * 1.7);
            _shape++;
            return new XElement(W + "r", new XElement(W + "rPr", new XElement(W + "noProof")),
                new XElement(W + "pict",
                    new XAttribute(XNamespace.Xmlns + "v", V.NamespaceName), new XAttribute(XNamespace.Xmlns + "o", O.NamespaceName),
                    new XElement(V + "shapetype", new XAttribute("id", "_x0000_t136"), new XAttribute("coordsize", "21600,21600"), new XAttribute(O + "spt", 136), new XAttribute("adj", 10800), new XAttribute("path", "m@7,l@8,m@5,21600l@6,21600e"),
                        new XElement(V + "formulas", new[]
                        {
                            "sum #0 0 10800", "prod #0 2 1", "sum 21600 0 @1", "sum 0 0 @2", "sum 21600 0 @3", "if @0 @3 0", "if @0 21600 @1", "if @0 0 @2", "if @0 @4 21600", "mid @5 @6", "mid @8 @5", "mid @7 @8", "mid @6 @7", "sum @6 0 @5",
                        }.Select(f => new XElement(V + "f", new XAttribute("eqn", f)))),
                        new XElement(V + "path", new XAttribute("textpathok", "t"), new XAttribute(O + "connecttype", "custom"), new XAttribute(O + "connectlocs", "@9,0;@10,10800;@11,21600;@12,10800"), new XAttribute(O + "connectangles", "270,180,90,0")),
                        new XElement(V + "textpath", new XAttribute("on", "t"), new XAttribute("fitshape", "t"))),
                    new XElement(V + "shape", new XAttribute("id", $"PowerPlusWaterMarkObject{357476640 + _shape}"), new XAttribute(O + "spid", $"_x0000_s{2048 + _shape}"), new XAttribute("type", "#_x0000_t136"),
                        new XAttribute("style", $"position:absolute;margin-left:0;margin-top:0;width:{DocxNames.Text(width)}pt;height:{DocxNames.Text(height)}pt;rotation:315;z-index:-251658752;mso-position-horizontal:center;mso-position-horizontal-relative:margin;mso-position-vertical:center;mso-position-vertical-relative:margin"),
                        new XAttribute(O + "allowincell", "f"), new XAttribute("fillcolor", "silver"), new XAttribute("stroked", "f"),
                        new XElement(V + "fill", new XAttribute("opacity", ".5")),
                        new XElement(V + "textpath", new XAttribute("style", "font-family:\"Calibri\";font-size:1pt"), new XAttribute("string", Clean(text))))));
        }
    }
}
