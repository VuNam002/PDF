using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using PdfTricc.Application.Common.Models;

namespace PdfTricc.Application.Common.Word;

/// <summary>Ghi <see cref="WordContent"/> ra file .docx. Hình được lấy khi ghi tới nó, nên file dài không phải giữ hết trong bộ nhớ.</summary>
/// <param name="load">Lấy hình ra khỏi PDF; null là hình hỏng, bỏ qua.</param>
public sealed class WordWriter(WordContent content, WordOptions options, Func<WordPicture, Task<PdfImageFile?>> load)
{
    private const string W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private const string R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string Wp = "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
    private const string A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private const string Pic = "http://schemas.openxmlformats.org/drawingml/2006/picture";
    private const string Package = "http://schemas.openxmlformats.org/package/2006/";
    private const double Emu = 12700;

    private readonly Dictionary<string, List<(string Id, string Kind, string Target)>> _links = [];
    private readonly Dictionary<(int Page, int? Image, PdfRect Area, bool WithText), (string Target, bool Exists)> _media = [];
    private readonly List<(string Kind, string Pattern, int Start, double Hang, PdfTextStyle Style)> _lists = [];
    private readonly Dictionary<(string, string, int), (int Id, int Next)> _open = []; // danh sách đang đánh số dở
    private readonly List<(string Name, string Kind)> _parts = [];
    private readonly HashSet<string> _extensions = [];
    private ZipArchive _zip = null!;
    private int _drawings;

    private bool Exact => options.Layout == WordLayout.Exact;

    public async Task WriteAsync(Stream output, IProgress<int>? progress = null)
    {
        using var zip = _zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);

        // Hình phải ghi trước: file nén chỉ ghi được từng phần một.
        for (var i = 0; i < content.Pages.Count; i++)
        {
            var page = content.Pages[i];
            foreach (var picture in Pictures(page.Blocks.Concat(page.Header).Concat(page.Footer)))
            {
                await AddMediaAsync(picture);
            }

            progress?.Report(i + 1);
        }

        Part("word/document.xml", "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml", xml =>
        {
            Open(xml, "document");
            xml.WriteStartElement("body", W);
            if (Exact)
            {
                WriteExact(xml);
            }
            else
            {
                WriteFlow(xml);
            }

            xml.WriteEndElement();
            xml.WriteEndElement();
        });
        Part("word/styles.xml", "application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml", WriteStyles);
        Part("word/numbering.xml", "application/vnd.openxmlformats-officedocument.wordprocessingml.numbering+xml", WriteNumbering);
        Part("word/settings.xml", "application/vnd.openxmlformats-officedocument.wordprocessingml.settings+xml", WriteSettings);
        Link("word/document.xml", "styles", "styles.xml");
        Link("word/document.xml", "numbering", "numbering.xml");
        Link("word/document.xml", "settings", "settings.xml");
        Link(string.Empty, "officeDocument", "word/document.xml");
        foreach (var (part, links) in _links)
        {
            var at = part.LastIndexOf('/');
            Text($"{part[..(at + 1)]}_rels/{part[(at + 1)..]}.rels", $"""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="{Package}relationships">{string.Concat(links.Select(l => $"""<Relationship Id="{l.Id}" Type="{R}/{l.Kind}" Target="{l.Target}"/>"""))}</Relationships>""");
        }

        Text("[Content_Types].xml", $"""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Types xmlns="{Package}content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/>{string.Concat(_extensions.Select(e => $"""<Default Extension="{e}" ContentType="image/{e}"/>"""))}{string.Concat(_parts.Select(p => $"""<Override PartName="/{p.Name}" ContentType="{p.Kind}"/>"""))}</Types>""");
    }

    // ---- Các phần của file ----

    private void Part(string name, string kind, Action<XmlWriter> write)
    {
        // Ghi ra bộ nhớ trước vì phần này có thể tạo thêm phần khác (đầu trang) khi đang viết dở.
        using var buffer = new MemoryStream();
        using (var xml = XmlWriter.Create(buffer, new XmlWriterSettings { Encoding = new UTF8Encoding(false), CheckCharacters = false }))
        {
            xml.WriteStartDocument(true);
            write(xml);
            xml.WriteEndDocument();
        }

        _parts.Add((name, kind));
        using var stream = _zip.CreateEntry(name).Open();
        buffer.Position = 0;
        buffer.CopyTo(stream);
    }

    private void Text(string name, string text)
    {
        using var writer = new StreamWriter(_zip.CreateEntry(name).Open(), new UTF8Encoding(false));
        writer.Write(text);
    }

    private string Link(string part, string kind, string target)
    {
        if (!_links.TryGetValue(part, out var links))
        {
            _links[part] = links = [];
        }

        if (links.Find(l => l.Target == target) is { Id: not null } known)
        {
            return known.Id;
        }

        links.Add(($"rId{links.Count + 1}", kind, target));
        return links[^1].Id;
    }

    private static void Open(XmlWriter xml, string name)
    {
        xml.WriteStartElement("w", name, W);
        xml.WriteAttributeString("xmlns", "r", null, R);
        xml.WriteAttributeString("xmlns", "wp", null, Wp);
        xml.WriteAttributeString("xmlns", "a", null, A);
        xml.WriteAttributeString("xmlns", "pic", null, Pic);
    }

    private bool IsKept(WordPicture picture) => options.Pictures || picture.IsChosen;

    private IEnumerable<WordPicture> Pictures(IEnumerable<WordBlock> blocks) => blocks.SelectMany(b => b switch
    {
        WordPicture p => IsKept(p) ? [p] : [],
        WordTable t => t.Cells.SelectMany(c => Pictures(c.Blocks)),
        WordColumns c => c.Columns.SelectMany(k => Pictures(k.Blocks)),
        _ => [],
    });

    private static (int, int?, PdfRect, bool) KeyOf(WordPicture p) => (p.Page, p.Image, p.Image is null ? p.Bounds : default, p.WithText);

    private readonly Dictionary<string, string> _same = []; // logo lặp ở mọi trang chỉ ghi một lần

    private async Task AddMediaAsync(WordPicture picture)
    {
        if (_media.ContainsKey(KeyOf(picture)))
        {
            return;
        }

        if (await load(picture) is not { Data.Length: > 0 } file)
        {
            _media[KeyOf(picture)] = (string.Empty, false);
            return;
        }

        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(file.Data));
        if (!_same.TryGetValue(hash, out var target))
        {
            var extension = file.IsJpeg ? "jpeg" : "png";
            _extensions.Add(extension);
            _same[hash] = target = $"media/image{_same.Count + 1}.{extension}";
            using var stream = _zip.CreateEntry($"word/{target}", CompressionLevel.NoCompression).Open();
            stream.Write(file.Data);
        }

        _media[KeyOf(picture)] = (target, true);
    }

    // ---- Kiểu dễ sửa: chữ chảy liền ----

    private sealed record Piece(WordBlock Block, WordPage Page, (double Left, double Right) Frame, WordColumns? Columns)
    {
        /// <summary>Đứng đầu trang hoặc đầu cột: có thể là phần tiếp của khối phía trước.</summary>
        public bool AtEdge { get; init; }

        public bool StartsPage { get; init; }

        /// <summary>Thứ đầu tiên chiếm chỗ trên trang; hình nền không tính.</summary>
        public bool OnTop { get; init; }

        public bool Breaks { get; init; }
    }

    private IEnumerable<Piece> Pieces(WordPage page)
    {
        var (first, top) = (true, true);
        foreach (var block in page.Blocks)
        {
            if (block is not WordColumns columns)
            {
                yield return new Piece(block, page, Frame(page), null) { AtEdge = first, StartsPage = first, OnTop = top && block is not WordPicture { Behind: true } };
                (first, top) = (false, top && block is WordPicture { Behind: true });
                continue;
            }

            foreach (var column in columns.Columns)
            {
                for (var i = 0; i < column.Blocks.Count; i++)
                {
                    var content = i == 0 ? column.Blocks[i] with { Before = 0 } : column.Blocks[i];
                    yield return new Piece(content, page, (column.Left, column.Right), columns) { AtEdge = i == 0, StartsPage = first, OnTop = top };
                    (first, top) = (false, false);
                }
            }
        }
    }

    private void WriteFlow(XmlWriter xml)
    {
        const string part = "word/document.xml";
        Piece? held = null; // khối vừa đọc, chờ xem khối sau có phải phần tiếp của nó không
        WordPage? last = null;
        var section = new Section(0, false, null, true);
        foreach (var page in content.Pages)
        {
            var starts = last is not null && NewSection(last, page);
            var broken = last is not null && !starts && EndsEarly(last, page);
            if (starts)
            {
                Flush();
                Close(last!);
                section = new Section(page.Index, false, null, true);
            }

            var fresh = starts || broken || last is null;
            foreach (var next in Pieces(page))
            {
                var piece = next;
                piece = piece with { Breaks = piece.StartsPage && broken };
                if (piece.OnTop)
                {
                    var top = fresh ? Math.Clamp(piece.Block.Bounds.Y - content.Margins[page.Size].Top, 0, 400) : piece.Block is WordParagraph { Heading: 0 } ? Usual(page) : piece.Block.Before;
                    piece = piece with { Block = piece.Block with { Before = piece.Columns is null ? top : 0 } };
                }

                if (held is not null && piece.AtEdge && !piece.Breaks && (held.Page == page || !starts) && Join(held, piece) is { } joined)
                {
                    held = held with { Block = joined, Page = page, Frame = held.Frame };
                    continue;
                }

                Flush();
                if ((piece.Columns is null) != (section.Columns is null) || (piece.Columns is { } now && section.Columns is { } before && now.Columns.Count != before.Columns.Count))
                {
                    if (section.HasText)
                    {
                        Close(last ?? page, piece.Breaks ? 1 : (piece.Columns ?? piece.Block).Before);
                        section = new Section(section.First, !piece.Breaks, piece.Columns, false);
                        piece = piece with { Breaks = false };
                    }
                    else
                    {
                        section = section with { Columns = piece.Columns };
                    }
                }

                held = piece;
                section = section with { HasText = true };
                last = page;
            }

            if (broken && page.Blocks.Count == 0)
            {
                Flush();
                Break(xml);
            }

            last = page;
        }

        var ends = held is { Block: WordTable };
        Flush();
        if (last is not null)
        {
            if (ends)
            {
                Tiny(xml); // Word đòi có một đoạn sau bảng cuối cùng
            }

            WriteSection(xml, section, last);
        }

        void Flush()
        {
            if (held is not null)
            {
                Block(xml, part, held.Block, held.Frame, held.Breaks);
                held = null;
            }
        }

        void Close(WordPage page, double gap = 1)
        {
            xml.WriteStartElement("p", W);
            xml.WriteStartElement("pPr", W);
            Value(xml, "spacing", ("before", "0"), ("after", "0"), ("line", Twips(Math.Max(1, gap))), ("lineRule", "exact"));
            WriteSection(xml, section, page);
            xml.WriteEndElement();
            xml.WriteEndElement();
        }
    }

    /// <param name="First">Trang đầu của nhóm trang chung đầu và chân trang.</param>
    /// <param name="Continuous">Nối ngay dưới phần trước, không sang trang.</param>
    /// <param name="WithHeader">Phần đầu của nhóm; các phần sau tự dùng lại đầu trang của phần trước.</param>
    private sealed record Section(int First, bool Continuous, WordColumns? Columns, bool WithHeader)
    {
        public bool HasText { get; init; }
    }

    /// <summary>Đoạn văn hoặc bảng bị ngắt giữa hai trang, hai cột thì nối lại.</summary>
    private static WordBlock? Join(Piece above, Piece below) => (above.Block, below.Block) switch
    {
        (WordParagraph a, WordParagraph b) when Continues(a, b, above.Frame, below.Frame) =>
            a with { Lines = [.. a.Lines, .. b.Lines], Align = a.Align == PdfAlign.Left ? b.Align : a.Align, Bounds = b.Bounds },
        (WordTable { HasLines: true } a, WordTable { HasLines: true } b) when above.Page != below.Page && Math.Abs(a.Bounds.X - b.Bounds.X) < 3 && Math.Abs(a.Bounds.Right - b.Bounds.Right) < 3 => JoinTables(a, b),
        _ => null,
    };

    private static WordTable JoinTables(WordTable above, WordTable below)
    {
        var x = above.X.ToList();
        x.AddRange(below.X.Where(b => !above.X.Any(a => Math.Abs(a - b) < 3)));
        x.Sort();
        int At(double value) => Enumerable.Range(0, x.Count).MinBy(i => Math.Abs(x[i] - value));

        // Hàng tiêu đề lặp lại ở đầu mỗi trang: chỉ giữ một, Word tự lặp.
        static string TextOf(WordTable table) => string.Join('|', table.Cells.Where(c => c.Row == 0).OrderBy(c => c.Column).Select(c => string.Join(' ', c.Blocks.OfType<WordParagraph>().Select(p => p.Text))));
        var repeats = below.Rows > 1 && TextOf(above) is { } head && head.Trim('|').Length > 0 && head == TextOf(below) && below.Cells.All(c => c.Row > 0 || c.Rows == 1);
        var skip = repeats ? 1 : 0;
        var (rows, shift) = (above.Rows, above.Y[^1] - below.Y[skip]);
        WordCell Move(WordCell cell, int down) => cell with { Row = cell.Row + down, Column = At(cell.Bounds.X), Columns = Math.Max(1, At(cell.Bounds.Right) - At(cell.Bounds.X)) };
        return above with
        {
            X = x,
            Y = [.. above.Y, .. below.Y.Skip(skip + 1).Select(y => y + shift)],
            Cells = [.. above.Cells.Select(c => Move(c, 0)), .. below.Cells.Where(c => c.Row >= skip).Select(c => Move(c, rows - skip))],
            RepeatsHead = above.RepeatsHead || repeats,
        };
    }

    /// <summary>Khoảng cách trên đoạn hay dùng ở trang này, cho đoạn đầu trang vì không có gì phía trên để đo.</summary>
    private static double Usual(WordPage page) => page.Blocks.OfType<WordParagraph>().Skip(1).Where(p => p.Heading == 0).GroupBy(p => p.Before).MaxBy(g => g.Count())?.Key is { } usual ? Math.Min(usual, 12) : 0;

    private bool NewSection(WordPage before, WordPage page) => before.Size != page.Size || before.Border != page.Border
        || (options.Headers && (before.Header.Count == 0 && before.Footer.Count == 0) != (page.Header.Count == 0 && page.Footer.Count == 0));

    /// <summary>Trang trước còn trống nhiều mà vẫn sang trang: người viết cố ý ngắt.</summary>
    private bool EndsEarly(WordPage before, WordPage page)
    {
        // Trang có nền riêng, hoặc trang mở đầu bằng dòng chữ to nằm giữa ("Lời nói đầu").
        if (before.Blocks.Count == 0 || before.IsScan || page.IsScan || before.Blocks.Concat(page.Blocks).Any(b => b is WordPicture { Behind: true })
            || (page.Blocks.FirstOrDefault() is WordParagraph { Align: PdfAlign.Center } title && title.Style.Size > content.Body.Size + 0.9))
        {
            return true;
        }

        var limit = before.Size.Height - content.Margins[before.Size].Bottom;
        var end = before.Blocks.Where(b => b is not WordPicture { Behind: true }).Select(b => b.Bounds.Bottom).DefaultIfEmpty().Max();
        var next = page.Blocks.Count > 0 ? page.Blocks[0].Bounds.Height : 0;
        return limit - end > Math.Max(4 * content.Body.Size * PdfParagraphFormat.Single * content.Spacing, next + 20)
            || page.Blocks.Count > 0 && page.Blocks[0] is WordParagraph { Heading: 1 };
    }

    private static bool Continues(WordParagraph above, WordParagraph below, (double Left, double Right) from, (double Left, double Right) to)
    {
        var limit = from.Right;
        var last = above.Lines[^1];
        return above.Heading == 0 && below is { Heading: 0, Marker: null } && above.Tabs.Count == 0 && below.Tabs.Count == 0
            && above.Style.Family == below.Style.Family && Math.Abs(above.Style.Size - below.Style.Size) < 0.6
            && Math.Abs(above.Bounds.Right - limit) < 14 && last.Count > 0
            && Math.Abs(below.First - to.Left - (above.Lines.Count > 1 ? above.Left - from.Left : below.First - to.Left)) < 6
            && string.Concat(last.Select(r => r.Text)).TrimEnd() is { Length: > 0 } text && (text[^1] is not ('.' or ':' or ';' or '!' or '?') || char.IsLower(below.Text.FirstOrDefault()));
    }

    /// <summary>Khung chữ hiện tại: lề trái, phải tính từ mép trái trang.</summary>
    private (double Left, double Right) Frame(WordPage page) => content.Margins[page.Size] is var m ? (m.Left, page.Size.Width - m.Right) : default;

    private void Block(XmlWriter xml, string part, WordBlock block, (double Left, double Right) frame, bool newPage = false, bool inCell = false)
    {
        switch (block)
        {
            case WordParagraph p:
                Paragraph(xml, p, frame, newPage);
                break;

            case WordPicture picture when IsKept(picture) && _media.TryGetValue(KeyOf(picture), out var file) && file.Exists:
                xml.WriteStartElement("p", W);
                xml.WriteStartElement("pPr", W);
                Flag(xml, "pageBreakBefore", newPage);
                if (picture.Behind)
                {
                    Value(xml, "spacing", ("before", "0"), ("after", "0"), ("line", "20"), ("lineRule", "exact"));
                    xml.WriteEndElement();
                    Drawing(xml, part, picture, file.Target, 1, anchored: true);
                }
                else
                {
                    var room = Math.Max(10, frame.Right - frame.Left);
                    var scale = Math.Min(1, room / picture.Bounds.Width);
                    var (before, after) = (picture.Bounds.X - frame.Left, frame.Right - picture.Bounds.Right);
                    var align = scale < 1 || Math.Abs(before - after) < Math.Max(8, 0.06 * room) ? "center" : after < 6 && before > 20 ? "right" : "left";
                    Value(xml, "spacing", ("before", Twips(block.Before)), ("after", "0"));
                    if (align == "left" && before > 1)
                    {
                        Value(xml, "ind", ("left", Twips(before)));
                    }

                    Value(xml, "jc", ("val", align));
                    xml.WriteEndElement();
                    Drawing(xml, part, picture, file.Target, scale, anchored: false);
                }

                xml.WriteEndElement();
                break;

            case WordRule rule:
                xml.WriteStartElement("p", W);
                xml.WriteStartElement("pPr", W);
                Flag(xml, "pageBreakBefore", newPage);
                xml.WriteStartElement("pBdr", W);
                Border(xml, "top", new WordEdge(rule.Color, rule.Width));
                xml.WriteEndElement();
                Value(xml, "spacing", ("before", Twips(rule.Before)), ("after", "0"), ("line", "40"), ("lineRule", "exact"));
                Value(xml, "ind", ("left", Twips(rule.Bounds.X - frame.Left)), ("right", Twips(Math.Max(0, frame.Right - rule.Bounds.Right))));
                xml.WriteEndElement();
                xml.WriteEndElement();
                break;

            case WordTable table:
                if (newPage)
                {
                    Break(xml);
                }

                if (!inCell && table.Before > 1)
                {
                    Gap(xml, table.Before);
                }

                Table(xml, part, table, frame, null);
                break;
        }
    }

    // ---- Kiểu giống bản gốc: mỗi khối một chỗ cố định ----

    private void WriteExact(XmlWriter xml)
    {
        const string part = "word/document.xml";
        for (var i = 0; i < content.Pages.Count; i++)
        {
            var page = content.Pages[i];
            foreach (var block in (options.Headers ? page.Header : []).Concat(page.Blocks.SelectMany(Loose)).Concat(options.Headers ? page.Footer : []))
            {
                switch (block)
                {
                    case WordParagraph p:
                        Placed(xml, p, page.Size.Width);
                        break;
                    case WordTable table:
                        Table(xml, part, table, (table.Bounds.X, table.Bounds.Right), table.Bounds);
                        Tiny(xml); // hai bảng liền nhau thì Word nhập làm một
                        break;
                    case WordPicture picture when IsKept(picture) && _media.TryGetValue(KeyOf(picture), out var file) && file.Exists:
                        xml.WriteStartElement("p", W);
                        xml.WriteStartElement("pPr", W);
                        Value(xml, "spacing", ("before", "0"), ("after", "0"), ("line", "20"), ("lineRule", "exact"));
                        xml.WriteEndElement();
                        Drawing(xml, part, picture, file.Target, 1, anchored: true);
                        xml.WriteEndElement();
                        break;
                    case WordRule rule:
                        xml.WriteStartElement("p", W);
                        xml.WriteStartElement("pPr", W);
                        Value(xml, "framePr", ("w", Twips(rule.Bounds.Width)), ("h", "40"), ("hRule", "exact"), ("wrap", "around"), ("vAnchor", "page"), ("hAnchor", "page"), ("x", Twips(rule.Bounds.X)), ("y", Twips(Math.Max(0.05, rule.Bounds.Y))));
                        xml.WriteStartElement("pBdr", W);
                        Border(xml, "top", new WordEdge(rule.Color, rule.Width));
                        xml.WriteEndElement();
                        Value(xml, "spacing", ("before", "0"), ("after", "0"), ("line", "20"), ("lineRule", "exact"));
                        xml.WriteEndElement();
                        xml.WriteEndElement();
                        break;
                }
            }

            var last = i == content.Pages.Count - 1;
            if (!last)
            {
                xml.WriteStartElement("p", W);
                xml.WriteStartElement("pPr", W);
                Value(xml, "spacing", ("before", "0"), ("after", "0"), ("line", "20"), ("lineRule", "exact"));
                WriteSection(xml, new Section(i, false, null, true), page);
                xml.WriteEndElement();
                xml.WriteEndElement();
            }
            else
            {
                Tiny(xml);
                WriteSection(xml, new Section(i, false, null, true), page);
            }
        }
    }

    /// <summary>Đã đứng đúng chỗ thì không cần cột hay bảng không khung để giữ hàng nữa.</summary>
    private static IEnumerable<WordBlock> Loose(WordBlock block) => block switch
    {
        WordColumns columns => columns.Columns.SelectMany(c => c.Blocks).SelectMany(Loose),
        WordTable { HasLines: false } table when table.Cells.All(c => c.Fill is null) => table.Cells.SelectMany(c => c.Blocks).SelectMany(Loose),
        _ => [block],
    };

    private void Placed(XmlWriter xml, WordParagraph p, double pageWidth)
    {
        const double spare = 6; // font trên máy khác hẹp rộng hơn một chút cũng không bị xuống dòng
        var size = p.Style.Size;
        var pitch = p.Lines.Count > 1 ? (p.LastBaseline - p.Baseline) / (p.Lines.Count - 1) : size * PdfParagraphFormat.Single;
        var (left, right) = (p.Bounds.X, p.Bounds.Right);
        var align = p.Lines.Count == 1 && p.Align == PdfAlign.Justify ? PdfAlign.Left : p.Align;
        (left, right) = align switch
        {
            PdfAlign.Center => (left - spare, right + spare),
            PdfAlign.Right => (left - 2 * spare, right),
            PdfAlign.Justify => (left, right),
            _ => (left, Math.Min(pageWidth, right + 2 * spare)),
        };
        xml.WriteStartElement("p", W);
        xml.WriteStartElement("pPr", W);
        if (p.Heading > 0 && options.Headings)
        {
            Value(xml, "pStyle", ("val", $"Heading{p.Heading}"));
        }

        // Word đặt đường chân ở khoảng bốn phần năm chiều cao dòng khi giãn dòng cố định.
        var top = p.Baseline - 0.8 * pitch;
        Value(xml, "framePr", ("w", Twips(right - left)), ("wrap", "around"), ("vAnchor", "page"), ("hAnchor", "page"), ("x", Twips(Math.Max(0.05, left))), ("y", Twips(Math.Max(0.05, top))));
        if (p.Tabs.Count > 0)
        {
            Tabs(xml, p, left);
        }

        Value(xml, "spacing", ("before", "0"), ("after", "0"), ("line", Twips(pitch)), ("lineRule", "exact"));
        var body = p.Marker is not null && p.Lines.Count == 1 ? p.Left : p.Align is PdfAlign.Left or PdfAlign.Justify && p.Lines.Count > 1 ? p.Left : left;
        Indent(xml, body - left, (p.Align is PdfAlign.Left or PdfAlign.Justify ? Math.Max(p.First, left) : left) - left, 0);
        Value(xml, "jc", ("val", AlignName(align)));
        xml.WriteEndElement();
        if (p.Marker is { } marker)
        {
            Run(xml, new WordRun(marker.Text + "\t", marker.Style));
        }

        for (var i = 0; i < p.Lines.Count; i++)
        {
            foreach (var run in p.Lines[i])
            {
                Run(xml, i < p.Lines.Count - 1 && run == p.Lines[i][^1] ? run with { Text = run.Text.TrimEnd() } : run, plainNumber: true);
            }

            if (i < p.Lines.Count - 1)
            {
                xml.WriteStartElement("r", W);
                Value(xml, "br");
                xml.WriteEndElement();
            }
        }

        xml.WriteEndElement();
    }

    // ---- Đoạn văn ----

    private void Paragraph(XmlWriter xml, WordParagraph p, (double Left, double Right) frame, bool newPage)
    {
        var isList = p.Marker is not null && !(p.Heading > 0 && options.Headings);
        xml.WriteStartElement("p", W);
        xml.WriteStartElement("pPr", W);
        if (p.Heading > 0 && options.Headings)
        {
            Value(xml, "pStyle", ("val", $"Heading{p.Heading}"));
        }

        Flag(xml, "pageBreakBefore", newPage);
        var (left, first) = (p.Left - frame.Left, p.First - frame.Left);
        if (isList)
        {
            var hang = p.Left - p.First;
            if (hang is < 5 or > 60)
            {
                hang = 18;
                left = Math.Max(first, 0) + (p.Lines.Count > 1 && p.Left <= p.First ? 0 : hang);
                first = left - hang;
            }

            xml.WriteStartElement("numPr", W);
            Value(xml, "ilvl", ("val", "0"));
            Value(xml, "numId", ("val", $"{ListId(p.Marker!, left - first)}"));
            xml.WriteEndElement();
        }

        if (p.Tabs.Count > 0)
        {
            Tabs(xml, p, frame.Left);
        }

        var spacing = p.Lines.Count > 1 || p.Tabs.Count > 0 ? p.Spacing : Math.Min(p.Spacing, content.Spacing);
        Value(xml, "spacing", ("before", Twips(p.Before)), ("after", "0"), ("line", $"{Math.Round(spacing * 240)}"), ("lineRule", "auto"));
        Indent(xml, left, first, p.Right is { } end ? Math.Max(0, frame.Right - end) : 0);
        Value(xml, "jc", ("val", AlignName(p.Align)));
        xml.WriteEndElement();
        if (p.Marker is { } marker && !isList)
        {
            Run(xml, new WordRun(marker.Text + (p.Left - p.First is > 5 and < 60 ? "\t" : " "), marker.Style));
        }

        for (var i = 0; i < p.Lines.Count; i++)
        {
            var line = p.Lines[i];
            for (var k = 0; k < line.Count; k++)
            {
                // Nối các dòng lại; dấu gạch ở cuối dòng thì chữ sau dính liền.
                var glue = k == line.Count - 1 && i < p.Lines.Count - 1 && !line[k].Text.EndsWith(' ') && !(line[k].Text.Length > 1 && line[k].Text[^1] == '-' && char.IsLetter(line[k].Text[^2]));
                Run(xml, glue ? line[k] with { Text = line[k].Text + " " } : line[k]);
            }
        }

        xml.WriteEndElement();
    }

    private static void Tabs(XmlWriter xml, WordParagraph p, double left)
    {
        xml.WriteStartElement("tabs", W);
        foreach (var tab in p.Tabs)
        {
            Value(xml, "tab", ("val", tab.Right ? "right" : "left"), ("leader", tab.Dots ? "dot" : "none"), ("pos", Twips(tab.Stop - left)));
        }

        xml.WriteEndElement();
    }

    private static void Indent(XmlWriter xml, double left, double first, double right)
    {
        var shift = first - left;
        if (Math.Abs(left) < 0.75)
        {
            left = 0;
        }

        Value(xml, "ind", ("left", Twips(left)), ("right", Twips(right)), shift < 0 ? ("hanging", Twips(-shift)) : ("firstLine", Twips(shift < 0.75 ? 0 : shift)));
    }

    private static string AlignName(PdfAlign align) => align switch { PdfAlign.Center => "center", PdfAlign.Right => "right", PdfAlign.Justify => "both", _ => "left" };

    private static void Run(XmlWriter xml, WordRun run, bool plainNumber = false)
    {
        if (run.Text.Length == 0)
        {
            return;
        }

        if (run.IsPageNumber && !plainNumber)
        {
            Piece("fldChar", "begin");
            Piece("instrText", " PAGE ");
            Piece("fldChar", "separate");
            Piece("t", run.Text);
            Piece("fldChar", "end");
            return;
        }

        var parts = run.Text.Split('\t');
        for (var i = 0; i < parts.Length; i++)
        {
            if (i > 0)
            {
                Piece("tab", null);
            }

            if (parts[i].Length > 0)
            {
                Piece("t", parts[i]);
            }
        }

        void Piece(string name, string? value)
        {
            xml.WriteStartElement("r", W);
            Look(xml, run);
            xml.WriteStartElement(name, W);
            if (name == "fldChar")
            {
                xml.WriteAttributeString("fldCharType", W, value);
            }
            else if (value is not null)
            {
                xml.WriteAttributeString("xml", "space", null, "preserve");
                xml.WriteString(Valid(value));
            }

            xml.WriteEndElement();
            xml.WriteEndElement();
        }
    }

    private static void Look(XmlWriter xml, WordRun run)
    {
        var style = run.Style;
        xml.WriteStartElement("rPr", W);
        Font(xml, style.Family);
        Value(xml, "b", ("val", style.Bold ? "1" : "0"));
        Value(xml, "i", ("val", style.Italic ? "1" : "0"));
        Flag(xml, "strike", run.Strike);
        Value(xml, "color", ("val", Color(style.Color)));

        // Chỉ số trên, dưới: Word tự thu nhỏ còn hai phần ba nên phải ghi cỡ chữ gốc.
        var size = Math.Max(2, Math.Round((run.Raise == 0 ? style.Size : style.Size * 1.5) * 2)).ToString(CultureInfo.InvariantCulture);
        Value(xml, "sz", ("val", size));
        Value(xml, "szCs", ("val", size));
        if (run.Underline)
        {
            Value(xml, "u", ("val", "single"));
        }

        if (run.Highlight is { } back)
        {
            Value(xml, "shd", ("val", "clear"), ("color", "auto"), ("fill", Color(back)));
        }

        if (run.Raise != 0)
        {
            Value(xml, "vertAlign", ("val", run.Raise > 0 ? "superscript" : "subscript"));
        }

        xml.WriteEndElement();
    }

    private static void Font(XmlWriter xml, string family)
    {
        family = Valid(family.Length == 0 ? "Times New Roman" : family);
        Value(xml, "rFonts", ("ascii", family), ("hAnsi", family), ("eastAsia", family), ("cs", family));
    }

    // ---- Danh sách ----

    /// <summary>Mục nối tiếp số trước thì cùng danh sách; số quay lại từ đầu là danh sách mới.</summary>
    private int ListId(WordMarker marker, double hang)
    {
        var key = (marker.Kind, marker.Pattern, (int)Math.Round(marker.X / 6));
        if (_open.TryGetValue(key, out var open) && (marker.Kind == "bullet" || marker.Number == open.Next))
        {
            _open[key] = (open.Id, marker.Number + 1);
            return open.Id;
        }

        _lists.Add((marker.Kind, marker.Pattern, Math.Max(1, marker.Number), hang, marker.Style));
        _open[key] = (_lists.Count, marker.Number + 1);
        return _lists.Count;
    }

    private void WriteNumbering(XmlWriter xml)
    {
        Open(xml, "numbering");
        for (var i = 0; i < _lists.Count; i++)
        {
            var (kind, pattern, start, hang, style) = _lists[i];
            xml.WriteStartElement("abstractNum", W);
            xml.WriteAttributeString("abstractNumId", W, $"{i + 1}");
            Value(xml, "multiLevelType", ("val", "singleLevel"));
            xml.WriteStartElement("lvl", W);
            xml.WriteAttributeString("ilvl", W, "0");
            Value(xml, "start", ("val", $"{start}"));
            Value(xml, "numFmt", ("val", kind));
            Value(xml, "lvlText", ("val", Valid(pattern)));
            Value(xml, "lvlJc", ("val", "left"));
            xml.WriteStartElement("pPr", W);
            Value(xml, "ind", ("left", Twips(hang)), ("hanging", Twips(hang)));
            xml.WriteEndElement();
            xml.WriteStartElement("rPr", W);
            Font(xml, style.Family);
            Value(xml, "b", ("val", style.Bold ? "1" : "0"));
            Value(xml, "i", ("val", style.Italic ? "1" : "0"));
            Value(xml, "color", ("val", Color(style.Color)));
            xml.WriteEndElement();
            xml.WriteEndElement();
            xml.WriteEndElement();
        }

        for (var i = 1; i <= _lists.Count; i++)
        {
            xml.WriteStartElement("num", W);
            xml.WriteAttributeString("numId", W, $"{i}");
            Value(xml, "abstractNumId", ("val", $"{i}"));
            xml.WriteEndElement();
        }

        xml.WriteEndElement();
    }

    // ---- Bảng ----

    /// <param name="place">Chỗ cố định trên trang; null là đứng theo dòng chảy của chữ.</param>
    private void Table(XmlWriter xml, string part, WordTable table, (double Left, double Right) frame, PdfRect? place)
    {
        const double pad = 5.4;
        xml.WriteStartElement("tbl", W);
        xml.WriteStartElement("tblPr", W);
        if (place is { } at)
        {
            Value(xml, "tblpPr", ("leftFromText", "0"), ("rightFromText", "0"), ("vertAnchor", "page"), ("horzAnchor", "page"), ("tblpX", Twips(Math.Max(0.05, at.X))), ("tblpY", Twips(Math.Max(0.05, at.Y))));
            Value(xml, "tblOverlap", ("val", "overlap"));
        }

        Value(xml, "tblW", ("w", Twips(table.Bounds.Width)), ("type", "dxa"));
        if (place is null)
        {
            Value(xml, "tblInd", ("w", Twips(table.Bounds.X - frame.Left)), ("type", "dxa"));
        }

        Value(xml, "tblLayout", ("type", "fixed"));
        var side = table.HasLines ? pad : 0;
        xml.WriteStartElement("tblCellMar", W);
        Value(xml, "left", ("w", Twips(side)), ("type", "dxa"));
        Value(xml, "right", ("w", Twips(side)), ("type", "dxa"));
        xml.WriteEndElement();
        xml.WriteEndElement();
        xml.WriteStartElement("tblGrid", W);
        for (var c = 0; c < table.Columns; c++)
        {
            Value(xml, "gridCol", ("w", Twips(table.X[c + 1] - table.X[c])));
        }

        xml.WriteEndElement();
        for (var r = 0; r < table.Rows; r++)
        {
            xml.WriteStartElement("tr", W);
            xml.WriteStartElement("trPr", W);
            var height = table.Y[r + 1] - table.Y[r];
            if (height < 300)
            {
                Value(xml, "cantSplit");
            }

            if (r == 0 && table.RepeatsHead)
            {
                Value(xml, "tblHeader");
            }

            if (table.HasLines || place is not null || r < table.Rows - 1)
            {
                Value(xml, "trHeight", ("val", Twips(Math.Max(1, height - 0.5))), ("hRule", "atLeast"));
            }

            xml.WriteEndElement();
            foreach (var cell in table.Cells.Where(c => c.Row <= r && c.Row + c.Rows > r).OrderBy(c => c.Column))
            {
                Cell(xml, part, table, cell, r, side);
            }

            xml.WriteEndElement();
        }

        xml.WriteEndElement();
    }

    private void Cell(XmlWriter xml, string part, WordTable table, WordCell cell, int row, double pad)
    {
        xml.WriteStartElement("tc", W);
        xml.WriteStartElement("tcPr", W);
        Value(xml, "tcW", ("w", Twips(cell.Bounds.Width)), ("type", "dxa"));
        if (cell.Columns > 1)
        {
            Value(xml, "gridSpan", ("val", $"{cell.Columns}"));
        }

        if (cell.Rows > 1)
        {
            Value(xml, "vMerge", ("val", row == cell.Row ? "restart" : "continue"));
        }

        if (table.HasLines)
        {
            xml.WriteStartElement("tcBorders", W);
            Border(xml, "top", cell.Top);
            Border(xml, "left", cell.Left);
            Border(xml, "bottom", cell.Bottom);
            Border(xml, "right", cell.Right);
            xml.WriteEndElement();
        }

        if (cell.Fill is { } fill)
        {
            Value(xml, "shd", ("val", "clear"), ("color", "auto"), ("fill", Color(fill)));
        }

        if (cell.Middle)
        {
            Value(xml, "vAlign", ("val", "center"));
        }

        xml.WriteEndElement();
        var blocks = row == cell.Row ? cell.Blocks : [];
        var frame = (cell.Bounds.X + pad, cell.Bounds.Right - pad);
        for (var i = 0; i < blocks.Count; i++)
        {
            var above = blocks[i].Bounds.Y - cell.Bounds.Y;
            Block(xml, part, i == 0 ? blocks[i] with { Before = cell.Middle || !table.HasLines || above < 4 ? 0 : Math.Min(above - 2, 60) } : blocks[i], frame, inCell: true);
        }

        if (blocks.Count == 0 || blocks[^1] is WordTable || blocks.All(b => b is WordPicture p && !IsKept(p)))
        {
            Tiny(xml); // ô nào cũng phải có ít nhất một đoạn, và phải kết thúc bằng một đoạn
        }

        xml.WriteEndElement();
    }

    private static void Border(XmlWriter xml, string side, WordEdge? edge) => Value(xml, side,
        ("val", edge is null ? "nil" : "single"), ("sz", edge is null ? "0" : $"{Math.Clamp(Math.Round(edge.Width * 8), 2, 48)}"), ("space", "0"), ("color", edge is null ? "auto" : Color(edge.Color)));

    // ---- Hình ----

    private void Drawing(XmlWriter xml, string part, WordPicture picture, string target, double scale, bool anchored)
    {
        var (width, height) = (Length(picture.Bounds.Width * scale), Length(picture.Bounds.Height * scale));
        var id = $"{++_drawings}";
        xml.WriteStartElement("r", W);
        xml.WriteStartElement("drawing", W);
        xml.WriteStartElement(anchored ? "anchor" : "inline", Wp);
        foreach (var side in new[] { "distT", "distB", "distL", "distR" })
        {
            xml.WriteAttributeString(side, "0");
        }

        if (anchored)
        {
            foreach (var (name, value) in new[] { ("simplePos", "0"), ("relativeHeight", $"{251658240 + _drawings * 1024}"), ("behindDoc", "1"), ("locked", "0"), ("layoutInCell", "1"), ("allowOverlap", "1") })
            {
                xml.WriteAttributeString(name, value);
            }

            xml.WriteStartElement("simplePos", Wp);
            xml.WriteAttributeString("x", "0");
            xml.WriteAttributeString("y", "0");
            xml.WriteEndElement();
            foreach (var (name, offset) in new[] { ("positionH", picture.Bounds.X), ("positionV", picture.Bounds.Y) })
            {
                xml.WriteStartElement(name, Wp);
                xml.WriteAttributeString("relativeFrom", "page");
                xml.WriteElementString("posOffset", Wp, Length(offset));
                xml.WriteEndElement();
            }
        }

        Size("extent", Wp);
        if (anchored)
        {
            xml.WriteElementString("wrapNone", Wp, null);
        }

        xml.WriteStartElement("docPr", Wp);
        xml.WriteAttributeString("id", id);
        xml.WriteAttributeString("name", $"Hình {id}");
        xml.WriteEndElement();
        xml.WriteStartElement("graphic", A);
        xml.WriteStartElement("graphicData", A);
        xml.WriteAttributeString("uri", Pic);
        xml.WriteStartElement("pic", Pic);
        xml.WriteStartElement("nvPicPr", Pic);
        xml.WriteStartElement("cNvPr", Pic);
        xml.WriteAttributeString("id", id);
        xml.WriteAttributeString("name", $"Hình {id}");
        xml.WriteEndElement();
        xml.WriteElementString("cNvPicPr", Pic, null);
        xml.WriteEndElement();
        xml.WriteStartElement("blipFill", Pic);
        xml.WriteStartElement("blip", A);
        xml.WriteAttributeString("embed", R, Link(part, "image", target));
        xml.WriteEndElement();
        xml.WriteStartElement("stretch", A);
        xml.WriteElementString("fillRect", A, null);
        xml.WriteEndElement();
        xml.WriteEndElement();
        xml.WriteStartElement("spPr", Pic);
        xml.WriteStartElement("xfrm", A);
        xml.WriteStartElement("off", A);
        xml.WriteAttributeString("x", "0");
        xml.WriteAttributeString("y", "0");
        xml.WriteEndElement();
        Size("ext", A);
        xml.WriteEndElement();
        xml.WriteStartElement("prstGeom", A);
        xml.WriteAttributeString("prst", "rect");
        xml.WriteElementString("avLst", A, null);
        for (var i = 0; i < 8; i++) // prstGeom, spPr, pic, graphicData, graphic, inline, drawing, r
        {
            xml.WriteEndElement();
        }

        void Size(string name, string space)
        {
            xml.WriteStartElement(name, space);
            xml.WriteAttributeString("cx", width);
            xml.WriteAttributeString("cy", height);
            xml.WriteEndElement();
        }

        static string Length(double points) => Math.Round(points * Emu).ToString(CultureInfo.InvariantCulture);
    }

    // ---- Trang ----

    private void WriteSection(XmlWriter xml, Section section, WordPage page)
    {
        var first = section.First;
        var margins = content.Margins[page.Size];
        var (header, footer) = (0.5 * margins.Top, 0.4 * margins.Bottom);
        xml.WriteStartElement("sectPr", W);
        int? start = null;
        if (options.Headers && !Exact)
        {
            var sample = content.Pages.Skip(first).TakeWhile(p => p.Index <= page.Index).FirstOrDefault(p => p.Header.Count + p.Footer.Count > 0);
            header = sample?.Header.Count > 0 ? Math.Max(10, sample.Header.Min(b => b.Bounds.Y)) : header;
            footer = sample?.Footer.Count > 0 ? Math.Max(10, page.Size.Height - sample.Footer.Max(b => b.Bounds.Bottom)) : footer;
            if (section.WithHeader)
            {
                Reference("header", sample?.Header ?? []);
                Reference("footer", sample?.Footer ?? []);
            }

            start = !section.WithHeader ? null : content.Pages.Skip(first).TakeWhile(p => p.Index <= page.Index).Select((p, i) => p.Number - i).FirstOrDefault(n => n is not null);
        }

        Value(xml, "type", ("val", section.Continuous ? "continuous" : "nextPage"));
        var size = page.Size;
        if (size.Width > size.Height)
        {
            Value(xml, "pgSz", ("w", Twips(size.Width)), ("h", Twips(size.Height)), ("orient", "landscape"));
        }
        else
        {
            Value(xml, "pgSz", ("w", Twips(size.Width)), ("h", Twips(size.Height)));
        }

        // Chừa ra vài điểm vì chữ của Word có thể rộng hơn một chút, không thì dòng cuối nhảy sang trang sau.
        Value(xml, "pgMar", ("top", Twips(Exact ? 20 : margins.Top)), ("right", Twips(Exact ? 20 : margins.Right - 0.5)), ("bottom", Twips(Exact ? 10 : Math.Max(20, margins.Bottom - 8))), ("left", Twips(Exact ? 20 : margins.Left)), ("header", Twips(Exact ? 0 : header)), ("footer", Twips(Exact ? 0 : footer)), ("gutter", "0"));
        if (page.Border is { } border)
        {
            xml.WriteStartElement("pgBorders", W);
            xml.WriteAttributeString("offsetFrom", W, "page");
            foreach (var (side, gap) in new[] { ("top", border.Bounds.Y), ("left", border.Bounds.X), ("bottom", size.Height - border.Bounds.Bottom), ("right", size.Width - border.Bounds.Right) })
            {
                Value(xml, side, ("val", border.Double ? "double" : "single"), ("sz", $"{Math.Clamp(Math.Round(border.Width * 8), 4, 48)}"), ("space", $"{Math.Clamp(Math.Round(gap), 0, 31)}"), ("color", Color(border.Color)));
            }

            xml.WriteEndElement();
        }

        if (start is > 0)
        {
            Value(xml, "pgNumType", ("start", $"{start}"));
        }

        if (section.Columns is { } columns)
        {
            Value(xml, "cols", ("num", $"{columns.Columns.Count}"), ("space", Twips(Math.Max(6, columns.Columns[1].Left - columns.Columns[0].Right))));
        }

        xml.WriteEndElement();

        void Reference(string kind, IReadOnlyList<WordBlock> blocks)
        {
            var name = $"{kind}{_parts.Count(p => p.Name.Contains(kind, StringComparison.Ordinal)) + 1}.xml";
            Part($"word/{name}", $"application/vnd.openxmlformats-officedocument.wordprocessingml.{kind}+xml", part =>
            {
                Open(part, kind == "header" ? "hdr" : "ftr");
                foreach (var block in blocks)
                {
                    Block(part, $"word/{name}", block is WordPicture picture ? picture with { Behind = true } : block, Frame(page));
                }

                if (blocks.Count == 0 || blocks[^1] is WordTable)
                {
                    Tiny(part);
                }

                part.WriteEndElement();
            });
            xml.WriteStartElement($"{kind}Reference", W);
            xml.WriteAttributeString("type", W, "default");
            xml.WriteAttributeString("id", R, Link("word/document.xml", kind, name));
            xml.WriteEndElement();
        }
    }

    private void WriteStyles(XmlWriter xml)
    {
        Open(xml, "styles");
        xml.WriteStartElement("docDefaults", W);
        xml.WriteStartElement("rPrDefault", W);
        xml.WriteStartElement("rPr", W);
        Font(xml, content.Body.Family);
        Value(xml, "sz", ("val", $"{Math.Round(content.Body.Size * 2)}"));
        Value(xml, "szCs", ("val", $"{Math.Round(content.Body.Size * 2)}"));
        Value(xml, "lang", ("val", "vi-VN"));
        xml.WriteEndElement();
        xml.WriteEndElement();
        xml.WriteElementString("pPrDefault", W, null);
        xml.WriteEndElement();
        Style("paragraph", "Normal", "Normal", true, null);
        for (var level = 1; level <= 3; level++)
        {
            var sample = content.Pages.SelectMany(p => p.Blocks).SelectMany(b => b is WordColumns c ? c.Columns.SelectMany(k => k.Blocks) : [b]).OfType<WordParagraph>().Where(p => p.Heading == level).GroupBy(p => p.Style).MaxBy(g => g.Count())?.Key
                ?? content.Body with { Bold = true, Size = content.Body.Size + 4 - level };
            var outline = level - 1;
            Style("paragraph", $"Heading{level}", $"heading {level}", false, () =>
            {
                xml.WriteStartElement("pPr", W);
                Value(xml, "keepNext");
                Value(xml, "outlineLvl", ("val", $"{outline}"));
                xml.WriteEndElement();
                Look(xml, new WordRun(string.Empty, sample));
            });
        }

        xml.WriteEndElement();

        void Style(string type, string id, string name, bool isDefault, Action? look)
        {
            xml.WriteStartElement("style", W);
            xml.WriteAttributeString("type", W, type);
            if (isDefault)
            {
                xml.WriteAttributeString("default", W, "1");
            }

            xml.WriteAttributeString("styleId", W, id);
            Value(xml, "name", ("val", name));
            if (!isDefault)
            {
                Value(xml, "basedOn", ("val", "Normal"));
                Value(xml, "next", ("val", "Normal"));
            }

            Value(xml, "qFormat");
            look?.Invoke();
            xml.WriteEndElement();
        }
    }

    // Không có phần này thì Word mở file ở chế độ tương thích với bản 2007.
    private static void WriteSettings(XmlWriter xml)
    {
        Open(xml, "settings");
        xml.WriteStartElement("compat", W);
        Value(xml, "compatSetting", ("name", "compatibilityMode"), ("uri", "http://schemas.microsoft.com/office/word"), ("val", "15"));
        xml.WriteEndElement();
        xml.WriteEndElement();
    }

    // ---- Việc vặt ----

    private static void Break(XmlWriter xml)
    {
        xml.WriteStartElement("p", W);
        xml.WriteStartElement("pPr", W);
        Value(xml, "pageBreakBefore");
        Value(xml, "spacing", ("before", "0"), ("after", "0"), ("line", "20"), ("lineRule", "exact"));
        xml.WriteEndElement();
        xml.WriteEndElement();
    }

    private static void Tiny(XmlWriter xml) => Gap(xml, 1);

    /// <summary>Khoảng trống trước bảng; bảng của Word không có khoảng cách phía trên như đoạn văn.</summary>
    private static void Gap(XmlWriter xml, double height)
    {
        xml.WriteStartElement("p", W);
        xml.WriteStartElement("pPr", W);
        Value(xml, "spacing", ("before", "0"), ("after", "0"), ("line", Twips(Math.Max(1, height))), ("lineRule", "exact"));
        xml.WriteStartElement("rPr", W);
        Value(xml, "sz", ("val", "2"));
        xml.WriteEndElement();
        xml.WriteEndElement();
        xml.WriteEndElement();
    }

    private static void Flag(XmlWriter xml, string name, bool on)
    {
        if (on)
        {
            Value(xml, name);
        }
    }

    private static void Value(XmlWriter xml, string name, params (string Name, string Value)[] attributes)
    {
        xml.WriteStartElement(name, W);
        foreach (var (key, value) in attributes)
        {
            xml.WriteAttributeString(key, W, value);
        }

        xml.WriteEndElement();
    }

    private static string Color(int color) => color.ToString("X6", CultureInfo.InvariantCulture);

    private static string Twips(double points) => (Math.Round(points * 20) + 0.0).ToString(CultureInfo.InvariantCulture);

    // Chữ trong PDF có thể lẫn ký tự điều khiển mà XML cấm.
    private static string Valid(string text) => string.Concat(text.Where(XmlConvert.IsXmlChar));
}
