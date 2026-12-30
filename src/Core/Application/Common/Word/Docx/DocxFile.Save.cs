using System.Text.Json.Nodes;
using System.Xml;
using System.Xml.Linq;
using static PdfTricc.Application.Common.Word.Docx.DocxNames;

namespace PdfTricc.Application.Common.Word.Docx;

/// <param name="Content">Nội dung file .docx.</param>
/// <param name="Lost">Những thứ có lúc mở file mà nay không còn, app không tạo lại được.</param>
/// <param name="Version">Bước sửa mà bản này ứng với, để editor.js biết từ đó tới nay có sửa thêm không.</param>
public sealed record DocxSave(byte[] Content, IReadOnlyList<string> Lost, int Version);

public sealed partial class DocxFile
{
    /// <summary>Ghép nội dung lấy từ hàm save() của editor.js vào file gốc. File gốc trong bộ nhớ không đổi, nên lưu bao nhiêu lần cũng được.</summary>
    public DocxSave Save(string json)
    {
        var data = JsonNode.Parse(json)!.AsObject();
        var blocks = data["blocks"]!.AsArray();
        var version = (int?)data["version"] ?? 0;
        var isExtraSame = data["setup"] is null && data["gone"] is not JsonArray { Count: > 0 } && data["comments"] is not JsonObject { Count: > 0 };
        if (isExtraSame && blocks.Select(b => (string?)b!["same"]).SequenceEqual(_topLevel))
        {
            return new DocxSave(_source, [], version); 
        }

        lock (_document) 
        {
            var saver = new Saver(this, data);
            return new DocxSave(saver.Write(blocks), saver.Lost, version);
        }
    }

    private sealed partial class Saver(DocxFile file, JsonObject data)
    {
        private readonly DocxPackage _package = file._package.Copy();
        private readonly Dictionary<string, string> _newLists = [];
        private readonly HashSet<string> _newStyles = [];
        private readonly HashSet<string> _used = []; 
        private readonly HashSet<string> _present = []; 
        private readonly HashSet<XElement> _whole = []; 
        private readonly Dictionary<string, string> _media = [];
        private XDocument? _numbering;
        private bool _hasNewNumbering;
        private long _drawing;

        public List<string> Lost { get; } = [];

        public byte[] Write(JsonArray blocks)
        {
            Scan(blocks);
            var gone = file._kept.Where(k => k.Value.Label is not null && !_present.Contains(k.Key)).Select(k => k.Value.Label!)
                .Concat(file._lockedBlocks.Where(b => !_present.Contains(b.Key) && !file._blocks[b.Key][0].Ancestors().Any(_whole.Contains)).Select(b => b.Value));
            var hasNewToc = blocks.Any(b => (string?)b!["t"] == "toc"); 
            foreach (var group in gone.Where(label => !hasNewToc || label != TocLabel).GroupBy(label => label))
            {
                Lost.Add(group.Count() > 1 ? $"{group.Key} ({group.Count()} chỗ)" : group.Key);
            }

            _drawing = file._document.Descendants(Wp + "docPr").Select(d => (long)(Number((string?)d.Attribute("id")) ?? 0)).DefaultIfEmpty(0).Max();
            var root = new XElement(file._document.Root!);
            var body = root.Element(W + "body")!;
            var section = body.Element(W + "sectPr");
            var content = Blocks(blocks);
            body.RemoveNodes();
            body.Add(content);
            if (content.Count == 0 || content[^1].Name == W + "tbl")
            {
                body.Add(new XElement(W + "p")); 
            }

            if (section is not null)
            {
                body.Add(section);
            }

            WriteSetup(root, body);
            WriteComments(body);
            Pair(body);
            _package.Write(file._main, new XDocument(root));
            WriteFootnotes();
            WriteStyles();
            WriteNumbering();
            return _package.ToFile();
        }

        private void Scan(JsonArray blocks)
        {
            foreach (var block in blocks)
            {
                if ((string?)block!["same"] is { } same)
                {
                    _present.Add(same);
                    foreach (var element in file._blocks.GetValueOrDefault(same) ?? [])
                    {
                        _whole.Add(element);
                        PresentIn(element);
                    }
                }
                else if (block["rows"] is JsonArray rows)
                {
                    foreach (var cell in rows.SelectMany(r => r!["c"]!.AsArray()))
                    {
                        Scan(cell!["c"]!.AsArray());
                    }
                }
                else if (block["c"] is JsonArray items)
                {
                    foreach (var id in items.Select(i => (string?)i!["k"]).OfType<string>())
                    {
                        _present.Add(id);
                    }
                }
                else if ((string?)block["id"] is { } kept)
                {
                    _present.Add(kept);
                }
            }
        }

        private ILookup<XElement, string>? _keptIn; 

        private void PresentIn(XElement element)
        {
            _keptIn ??= file._keptOwners.ToLookup(k => k.Value, k => k.Key);
            foreach (var p in element.DescendantsAndSelf(W + "p"))
            {
                _present.UnionWith(_keptIn[p]);
            }
        }

        private List<XElement> Blocks(JsonArray blocks)
        {
            var result = new List<XElement>();
            foreach (var block in blocks)
            {
                var id = (string?)block!["same"] ?? (string?)block["id"] ?? string.Empty;
                var isFirst = id.Length > 0 && _used.Add(id);
                if (isFirst && file._before.TryGetValue(id, out var before))
                {
                    result.AddRange(before.Select(e => new XElement(e)));
                }

                if (block["same"] is not null || (string?)block["t"] == "keep")
                {
                    foreach (var element in file._blocks.GetValueOrDefault(id) ?? [])
                    {
                        var copy = new XElement(element);
                        if (!isFirst)
                        {
                            DropIds(copy);
                        }

                        result.Add(copy);
                    }
                }
                else if ((string?)block["t"] == "tbl")
                {
                    if (Table(block) is { } table)
                    {
                        if (result.Count > 0 && result[^1].Name == W + "tbl")
                        {
                            result.Add(new XElement(W + "p")); 
                        }

                        result.Add(table);
                    }
                }
                else if ((string?)block["t"] == "toc")
                {
                    result.Add(Toc(block["items"]!.AsArray()));
                }
                else
                {
                    result.Add(Paragraph(block, isFirst ? id : null));
                }

                if (isFirst && file._after.TryGetValue(id, out var after))
                {
                    result.AddRange(after.Select(e => new XElement(e)));
                }
            }

            return result;
        }

        /// <summary>Mã đoạn của Word phải là duy nhất trong file.</summary>
        private static void DropIds(XElement element)
        {
            foreach (var part in element.DescendantsAndSelf())
            {
                part.SetAttributeValue(W14 + "paraId", null);
                part.SetAttributeValue(W14 + "textId", null);
            }
        }

        private XElement? Original(JsonNode block) => file._blocks.GetValueOrDefault((string?)block["base"] ?? string.Empty)?[0];

        /// <param name="id">Mã khối gốc nếu đây vẫn là đoạn đó; null là đoạn mới, chỉ mượn định dạng.</param>
        private XElement Paragraph(JsonNode block, string? id)
        {
            var source = Original(block) is { } found && found.Name == W + "p" ? found : null;
            var result = new XElement(W + "p", source?.Attributes());
            if (id is null)
            {
                DropIds(result);
            }

            var old = source?.Element(W + "pPr");
            var properties = old is null ? new XElement(W + "pPr") : new XElement(old);
            Format(block, properties, old);
            result.Add(properties);

            var content = new List<XElement>();
            XElement? link = null;
            string? linkId = null;
            foreach (var item in block["c"]!.AsArray())
            {
                var parts = Item(item!, properties).ToList();
                var to = (string?)item!["l"] ?? (string?)item["p"]?["l"];
                if (to?.StartsWith("url:", StringComparison.Ordinal) == true)
                {
                    if (to != linkId)
                    {
                        content.Add(link = new XElement(W + "hyperlink", to[4] == '#' ? new XAttribute(W + "anchor", to[5..]) : new XAttribute(R + "id", WebLink(to[4..]))));
                        linkId = to;
                    }

                    link!.Add(parts);
                }
                else if (to is not null && file._hyperlinks.TryGetValue(to, out var original))
                {
                    if (to != linkId)
                    {
                        content.Add(link = new XElement(W + "hyperlink", original.Attributes()));
                        linkId = to;
                    }

                    link!.Add(parts);
                }
                else
                {
                    linkId = null;
                    content.AddRange(parts);
                }
            }

            foreach (var mark in id is null ? [] : file._marks.GetValueOrDefault(id) ?? [])
            {
                if (_present.Add(mark))
                {
                    var element = new XElement(file._kept[mark].Element);
                    content.Insert(element.Name.LocalName.EndsWith("Start", StringComparison.Ordinal) ? 0 : content.Count, element);
                }
            }

            result.Add(content);
            if (!properties.HasElements)
            {
                properties.Remove();
            }

            return result;
        }

        private void Format(JsonNode block, XElement properties, XElement? old)
        {
            properties.Drop("pPrChange");
            var style = (string?)block["st"] is { Length: > 0 } chosen ? chosen : file._styles.Default;
            var before = old?.Element(W + "pStyle").Val() is { } named && file._styles.Get(named) is not null ? named : file._styles.Default;
            if (style != before)
            {
                properties.Drop("pStyle");
                if (style != file._styles.Default)
                {
                    properties.SetParagraph("pStyle", new XAttribute(W + "val", style));
                    UseStyle(style);
                }
            }

            if (block["sect"]?.GetValue<bool>() != true)
            {
                properties.Drop("sectPr");
            }

            var num = (string?)block["num"] ?? string.Empty;
            var level = (int?)block["lv"] ?? 0;
            (string Num, int Level)? now = num.Length > 0 ? (num, level) : null;
            if (now != file.ListOf(old, before) || style != before)
            {
                properties.Drop("numPr");
                var styled = file._styles.ListOf(style).Num is { } own and not "0" ? own : null;
                if (now is not null && num != styled)
                {
                    properties.SetParagraph("numPr", new XElement(W + "ilvl", new XAttribute(W + "val", level)), new XElement(W + "numId", new XAttribute(W + "val", ListId(num))));
                }
                else if (now is not null && file._numbering.LevelFor(num, style) != level)
                {
                    properties.SetParagraph("numPr", new XElement(W + "ilvl", new XAttribute(W + "val", level)), new XElement(W + "numId", new XAttribute(W + "val", num)));
                }
                else if (now is null && styled is not null)
                {
                    properties.SetParagraph("numPr", new XElement(W + "numId", new XAttribute(W + "val", "0"))); 
                }
            }

            new DocxParagraphFormat
            {
                Align = (string?)block["al"] is { Length: > 0 } align ? align : null,
                Line = (string?)block["li"] is { Length: > 1 } line ? line : null,
                Before = (double?)block["be"],
                After = (double?)block["af"],
                Left = (double?)block["le"],
                Right = (double?)block["ri"],
                First = (double?)block["fi"],
            }.Write(properties, DocxParagraphFormat.Read(old));

            if ((string?)block["bd"] is { } borders)
            {
                properties.Drop("pBdr");
                if (borders.Length > 0)
                {
                    properties.SetParagraph("pBdr", Borders(borders, isCell: false));
                }
            }

            if ((string?)block["sh"] is { } shade)
            {
                properties.Drop("shd");
                if (shade.Length == 6)
                {
                    properties.SetParagraph("shd", new XAttribute(W + "val", "clear"), new XAttribute(W + "color", "auto"), new XAttribute(W + "fill", shade));
                }
            }

            var frame = old?.Element(W + "framePr");
            if ((string?)block["dc"] != frame.DropLines())
            {
                properties.Drop("framePr");
                if (Number((string?)block["dc"]) is { } tall)
                {
                    properties.SetParagraph("framePr", new XAttribute(W + "dropCap", "drop"), new XAttribute(W + "lines", (int)tall), new XAttribute(W + "wrap", "around"), new XAttribute(W + "vAnchor", "text"), new XAttribute(W + "hAnchor", "text"));
                    properties.SetParagraph("keepNext");
                }
            }

            foreach (var (code, name) in ParagraphFlags)
            {
                var isOn = ((string?)block["fl"])?.Contains(code);
                if (isOn is { } on && on != (old.Flag(name) == true))
                {
                    properties.SetParagraph(name, on ? Array.Empty<object>() : new object[] { new XAttribute(W + "val", "0") });
                }
            }
        }

        private IEnumerable<XElement> Item(JsonNode item, XElement paragraph)
        {
            switch ((string?)item["t"])
            {
                case "r":
                    return Run(item, paragraph);

                case "pb":
                    return [new XElement(W + "r", new XElement(W + "br", new XAttribute(W + "type", "page")))];

                case "k" when (string?)item["k"] is { } id && file._kept.TryGetValue(id, out var kept):
                    return kept.Element.Name == W + "holder" ? [.. kept.Element.Elements().Select(e => new XElement(e))] : [new XElement(kept.Element)];

                case "fn" when (string?)item["x"] is { Length: > 0 } note:
                    return [Footnote(note)];

                case "gone" when (string?)item["k"] is { } removed: 
                    _present.Add(removed);
                    return [];

                case "eq" when (string?)item["x"] is { Length: > 0 } formula:
                    if ((string?)item["k"] is { } before)
                    {
                        _present.Add(before); 
                    }

                    return [XElement.Parse(formula)];

                case "bm" when (string?)item["x"] is { Length: > 0 } name:
                    return Bookmark(name);

                case "cs" or "ce" when (string?)item["c"] is { } comment:
                    return CommentMark(comment, isStart: (string?)item["t"] == "cs");

                case "i":
                    return Picture(item) is { } picture ? [picture] : [];

                default:
                    return [];
            }
        }

        private IEnumerable<XElement> Run(JsonNode item, XElement paragraph)
        {
            var look = item["p"]!;
            var source = (string?)look["r"] is { } id ? file._runs.GetValueOrDefault(id) : null;
            var properties = source is null ? new XElement(W + "rPr") : new XElement(source);
            properties.Drop("rPrChange");
            new DocxRunFormat
            {
                Bold = (bool?)look["b"],
                Italic = (bool?)look["i"],
                Underline = (bool?)look["u"],
                UnderlineKind = (string?)look["us"],
                Strike = (bool?)look["s"],
                Font = (string?)look["f"],
                Size = (double?)look["z"],
                Color = (string?)look["c"],
                Highlight = (string?)look["h"],
                Raise = (string?)look["v"],
                Caps = (bool?)look["cp"],
                SmallCaps = (bool?)look["sc"],
                Spacing = (double?)look["sp"],
            }.Write(properties, file._styles.Run(source));

            var text = (string?)item["x"] ?? string.Empty;
            if (text.Length == 0)
            {
                if (source is null && !properties.HasElements)
                {
                    return []; 
                }
                paragraph.Drop("rPr");
                if (properties.HasElements)
                {
                    paragraph.SetParagraph("rPr", properties.Elements());
                }

                return [];
            }

            var run = new XElement(W + "r");
            if (properties.HasElements)
            {
                run.Add(properties);
            }

            var start = 0;
            for (var i = 0; i <= text.Length; i++)
            {
                var special = i == text.Length ? null : text[i] switch { '\t' => "tab", '\n' => "br", '\u2011' => "noBreakHyphen", '\u00AD' => "softHyphen", _ => null };
                if (special is null && i < text.Length)
                {
                    continue;
                }

                var piece = new string(text[start..i].Where(c => XmlConvert.IsXmlChar(c) || char.IsSurrogate(c)).ToArray());
                if (piece.Length > 0)
                {
                    run.Add(new XElement(W + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), piece));
                }

                if (special is not null)
                {
                    run.Add(new XElement(W + special));
                }

                start = i + 1;
            }

            return [run];
        }

        private XElement? Picture(JsonNode item)
        {
            var (width, height) = ((double?)item["w"] ?? 0, (double?)item["h"] ?? 0);
            if ((string?)item["k"] is { Length: > 0 } id)
            {
                if (!file._kept.TryGetValue(id, out var kept))
                {
                    return null;
                }

                var copy = new XElement(kept.Element);
                if (width > 0 && height > 0 && (Math.Abs(width - kept.Width) > 0.6 || Math.Abs(height - kept.Height) > 0.6))
                {
                    var frame = copy.Element(W + "drawing")?.Elements().FirstOrDefault();
                    foreach (var size in new[] { frame?.Element(Wp + "extent"), frame?.Descendants(Pic + "spPr").FirstOrDefault()?.Element(A + "xfrm")?.Element(A + "ext") })
                    {
                        size?.SetAttributeValue("cx", (long)(width * Emu));
                        size?.SetAttributeValue("cy", (long)(height * Emu));
                    }
                }

                return copy;
            }

            if ((string?)item["n"] is not { Length: > 0 } name || data["media"]?[name] is not { } media)
            {
                return null;
            }

            if (!_media.TryGetValue(name, out var link))
            {
                var extension = (string?)media["type"] switch { "image/jpeg" => "jpeg", "image/gif" => "gif", "image/bmp" => "bmp", _ => "png" };
                var folder = file._main[..(file._main.LastIndexOf('/') + 1)];
                var number = 1;
                while (_package.Has($"{folder}media/anh{number}.{extension}"))
                {
                    number++;
                }

                var part = $"{folder}media/anh{number}.{extension}";
                _package[part] = Convert.FromBase64String((string)media["data"]!);
                _package.Declare(part, $"image/{extension}", byExtension: true);
                _media[name] = link = _package.Link(file._main, "image", $"media/anh{number}.{extension}");
            }

            _drawing++;
            var (cx, cy) = ((long)(Math.Max(1, width) * Emu), (long)(Math.Max(1, height) * Emu));
            return new XElement(W + "r", new XElement(W + "drawing",
                new XElement(Wp + "inline", new XAttribute("distT", 0), new XAttribute("distB", 0), new XAttribute("distL", 0), new XAttribute("distR", 0),
                    new XElement(Wp + "extent", new XAttribute("cx", cx), new XAttribute("cy", cy)),
                    new XElement(Wp + "docPr", new XAttribute("id", _drawing), new XAttribute("name", $"Picture {_drawing}"),
                        (string?)item["a"] is { Length: > 0 } about ? new XAttribute("descr", Clean(about)) : null, (string?)item["d"] is { Length: > 0 } make ? new XAttribute("title", MakePrefix + Clean(make)) : null),
                    new XElement(A + "graphic",
                        new XElement(A + "graphicData", new XAttribute("uri", Pic.NamespaceName),
                            new XElement(Pic + "pic",
                                new XElement(Pic + "nvPicPr", new XElement(Pic + "cNvPr", new XAttribute("id", _drawing), new XAttribute("name", $"Picture {_drawing}")), new XElement(Pic + "cNvPicPr")),
                                new XElement(Pic + "blipFill", new XElement(A + "blip", new XAttribute(R + "embed", link)), new XElement(A + "stretch", new XElement(A + "fillRect"))),
                                new XElement(Pic + "spPr",
                                    new XElement(A + "xfrm", new XElement(A + "off", new XAttribute("x", 0), new XAttribute("y", 0)), new XElement(A + "ext", new XAttribute("cx", cx), new XAttribute("cy", cy))),
                                    new XElement(A + "prstGeom", new XAttribute("prst", "rect"), new XElement(A + "avLst")))))))));
        }

        private readonly HashSet<string> _bookmarks = new(StringComparer.OrdinalIgnoreCase);
        private int _bookmark;

        private IEnumerable<XElement> Bookmark(string name)
        {
            if (_bookmark == 0)
            {
                var old = file._document.Descendants(W + "bookmarkStart").ToList();
                _bookmark = (int)old.Select(b => Number(b.Val("id")) ?? 0).DefaultIfEmpty(0).Max();
                _bookmarks.UnionWith(old.Select(b => b.Val("name")).OfType<string>());
            }

            if (!_bookmarks.Add(name))
            {
                return []; 
            }

            _bookmark++;
            return [new XElement(W + "bookmarkStart", new XAttribute(W + "id", _bookmark), new XAttribute(W + "name", name)), new XElement(W + "bookmarkEnd", new XAttribute(W + "id", _bookmark))];
        }

        private XElement? Table(JsonNode block)
        {
            var source = Original(block) is { } found && found.Name == W + "tbl" ? found : null;
            var rows = block["rows"]!.AsArray();
            if (rows.Count == 0)
            {
                return null;
            }

            var grid = block["grid"]!.AsArray().Select(w => (double)w!).ToList();
            var result = new XElement(W + "tbl", source?.Attributes());
            if (source is null)
            {
                UseStyle(file._styles.TableGrid);
                result.Add(new XElement(W + "tblPr",
                    new XElement(W + "tblStyle", new XAttribute(W + "val", file._styles.TableGrid)),
                    new XElement(W + "tblW", new XAttribute(W + "w", ToTwips(grid.Sum())), new XAttribute(W + "type", "dxa")),
                    new XElement(W + "tblLayout", new XAttribute(W + "type", "fixed")),
                    new XElement(W + "tblLook", new XAttribute(W + "val", "04A0"))));
            }
            else
            {
                result.Add(source.Element(W + "tblPr") is { } properties ? new XElement(properties) : new XElement(W + "tblPr"));
            }

            var oldGrid = source?.Element(W + "tblGrid");
            var isSameGrid = oldGrid is not null && oldGrid.Elements(W + "gridCol").Count() == grid.Count && block["gw"] is null;
            var table = result.Element(W + "tblPr")!;
            if (block["gw"] is not null && table.Element(W + "tblW") is { } whole && whole.Val("type") == "dxa")
            {
                whole.SetAttributeValue(W + "w", ToTwips(grid.Sum()));
            }

            if ((string?)block["al"] is { } align)
            {
                AlignTable(table, align);
            }

            result.Add(isSameGrid ? new XElement(oldGrid!) : new XElement(W + "tblGrid", grid.Select(w => new XElement(W + "gridCol", new XAttribute(W + "w", ToTwips(w))))));
            var loose = source is null ? [] : source.Elements().Concat(source.Elements(W + "tr").Elements()).Where(IsLooseMark).Select(e => new XElement(e)).ToList();
            result.Add(loose.Where(e => e.Name.LocalName.EndsWith("Start", StringComparison.Ordinal)));
            foreach (var row in rows)
            {
                result.Add(Row(row!, grid, isSameGrid));
            }

            result.Add(loose.Where(e => e.Name.LocalName.EndsWith("End", StringComparison.Ordinal)));
            return result;
        }

        private XElement Row(JsonNode row, List<double> grid, bool isSameGrid)
        {
            var source = Original(row);
            var result = new XElement(W + "tr", source?.Attributes(), source?.Element(W + "tblPrEx"), source?.Element(W + "trPr"));
            if ((string?)row["id"] is not { Length: > 0 })
            {
                DropIds(result);
                result.Element(W + "trPr").Drop("tblHeader"); 
            }

            if ((string?)row["head"] is { } head && (head == "1") != (result.Element(W + "trPr").Flag("tblHeader") == true))
            {
                RowProperty(result, "tblHeader", head == "1" ? new XElement(W + "tblHeader") : null);
            }

            if (Number((string?)row["rh"]) is { } tall)
            {
                RowProperty(result, "trHeight", tall > 0 ? new XElement(W + "trHeight", new XAttribute(W + "val", ToTwips(tall))) : null);
            }

            var column = (int)(Number(source?.Element(W + "trPr")?.Element(W + "gridBefore").Val()) ?? 0);
            foreach (var cell in row["c"]!.AsArray())
            {
                var original = Original(cell!)?.Element(W + "tcPr");
                var properties = original is null ? new XElement(W + "tcPr") : new XElement(original);
                var span = (int?)cell!["span"] ?? 1;
                if (!isSameGrid || original is null)
                {
                    properties.SetCell("tcW", new XAttribute(W + "w", ToTwips(grid.Skip(column).Take(span).Sum())), new XAttribute(W + "type", "dxa"));
                }

                properties.Drop("gridSpan", "vMerge");
                if (span > 1)
                {
                    properties.SetCell("gridSpan", new XAttribute(W + "val", span));
                }

                if ((string?)cell["vm"] is { Length: > 0 } merge)
                {
                    properties.SetCell("vMerge", merge == "restart" ? new object[] { new XAttribute(W + "val", "restart") } : []);
                }

                if ((string?)cell["bd"] is { } borders)
                {
                    properties.SetCell("tcBorders", Borders(borders, isCell: true));
                }

                if ((string?)cell["fill"] is { } fill)
                {
                    properties.SetCell("shd", new XAttribute(W + "val", "clear"), new XAttribute(W + "color", "auto"), new XAttribute(W + "fill", fill.Length == 6 ? fill : "auto"));
                }

                if ((string?)cell["va"] is { } place)
                {
                    properties.SetCell("vAlign", new XAttribute(W + "val", place is "center" or "bottom" ? place : "top"));
                }

                var content = Blocks(cell["c"]!.AsArray());
                if (content.Count == 0 || content[^1].Name != W + "p")
                {
                    content.Add(new XElement(W + "p")); 
                }

                result.Add(new XElement(W + "tc", properties, content));
                column += span;
            }

            return result;
        }

        private void UseStyle(string id)
        {
            if (file._styles.Missing(id) is not null)
            {
                _newStyles.Add(id);
            }
        }

        private void WriteStyles()
        {
            if (_newStyles.Count == 0)
            {
                return;
            }

            var part = file._package.Linked(file._main, "styles");
            var isNew = part is null || !_package.Has(part);
            part ??= Beside("styles.xml");
            var xml = _package.Xml(part) ?? new XDocument(new XElement(W + "styles", new XAttribute(XNamespace.Xmlns + "w", W.NamespaceName)));
            xml.Root!.Add(_newStyles.Select(id => new XElement(file._styles.Missing(id)!)));
            _package.Write(part, xml);
            if (isNew)
            {
                Attach(part, "styles");
            }
        }

        private string ListId(string num)
        {
            if (!num.StartsWith("new:", StringComparison.Ordinal))
            {
                return num;
            }

            if (!_newLists.TryGetValue(num, out var id))
            {
                if (_numbering is null)
                {
                    _hasNewNumbering = file._numberingXml is null;
                    _numbering = file._numberingXml is null ? new XDocument(new XElement(W + "numbering", new XAttribute(XNamespace.Xmlns + "w", W.NamespaceName))) : new XDocument(file._numberingXml);
                }

                _newLists[num] = id = DocxNumbering.Add(_numbering, data["lists"]?[num] as JsonArray ?? new JsonArray());
            }

            return id;
        }

        private void WriteNumbering()
        {
            if (_numbering is null)
            {
                return;
            }

            var part = _hasNewNumbering ? Beside("numbering.xml") : file._package.Linked(file._main, "numbering")!;
            _package.Write(part, _numbering);
            if (_hasNewNumbering)
            {
                Attach(part, "numbering");
            }
        }

        private string Beside(string name) => file._main[..(file._main.LastIndexOf('/') + 1)] + name;

        private string Attach(string part, string kind)
        {
            _package.Declare(part, $"application/vnd.openxmlformats-officedocument.wordprocessingml.{kind}+xml", byExtension: false);
            return _package.Link(file._main, kind, part[(part.LastIndexOf('/') + 1)..]);
        }

        /// <summary>Dấu trang, vùng chú thích phải đủ cặp đầu và cuối; xoá đoạn hoặc chép đoạn có thể làm lẻ hay trùng.</summary>
        private static void Pair(XElement body)
        {
            foreach (var kind in new[] { "bookmark", "commentRange", "perm" })
            {
                var starts = body.Descendants(W + (kind + "Start")).ToList();
                var ends = body.Descendants(W + (kind + "End")).ToList();
                var (startIds, endIds) = (starts.Select(e => e.Val("id")).ToHashSet(), ends.Select(e => e.Val("id")).ToHashSet());
                foreach (var (list, others) in new[] { (starts, endIds), (ends, startIds) })
                {
                    var seen = new HashSet<string?>();
                    foreach (var mark in list)
                    {
                        if (!others.Contains(mark.Val("id")) || !seen.Add(mark.Val("id")))
                        {
                            mark.Remove();
                        }
                    }
                }
            }
        }
    }
}
