using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using PdfTricc.Application.Common.Models;

namespace PdfTricc.Application.Common.Export;

/// <summary>Xuất phần chữ của file ra .txt hoặc .docx. Chỉ có chữ, không có hình và đường kẻ bảng.</summary>
public static class TextExport
{
    private const string Word = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    /// <summary>Xếp các dòng từ trên xuống; các ô cùng hàng của bảng đứng chung một hàng, từ trái sang. Chữ nằm ngang, lộn ngược thì xếp riêng, theo chiều đọc của nó.</summary>
    public static IReadOnlyList<IReadOnlyList<PdfTextLine>> Rows(PdfPageText page) =>
        [.. page.Lines.GroupBy(l => l.Turn).OrderBy(g => g.Key).SelectMany(g => UprightRows(g.Key == 0 ? g : Upright([.. g], g.Key, page.Lines.Min(l => l.X))))];

    private static IEnumerable<PdfTextLine> Upright(List<PdfTextLine> lines, int turn, double left)
    {
        var turned = lines.ConvertAll(l => turn switch
        {
            1 => l with { X = -l.Y - l.Height, Y = l.X, Width = l.Height, Height = l.Width },
            2 => l with { X = -l.X - l.Width, Y = -l.Y - l.Height },
            _ => l with { X = l.Y, Y = -l.X - l.Width, Width = l.Height, Height = l.Width },
        });
        var (x, y) = (turned.Min(l => l.X), turned.Min(l => l.Y));
        return turned.Select(l => l with { X = l.X - x + left, Y = l.Y - y });
    }

    private static List<IReadOnlyList<PdfTextLine>> UprightRows(IEnumerable<PdfTextLine> lines)
    {
        var rows = new List<List<PdfTextLine>>();
        foreach (var line in lines.OrderBy(l => l.Y + l.Height))
        {
            // So với đáy dòng vì chữ cỡ khác nhau trên cùng hàng vẫn chung đường chân.
            if (rows.Count > 0 && rows[^1][0] is var first && Math.Abs(first.Y + first.Height - line.Y - line.Height) < 0.4 * Math.Min(first.Height, line.Height))
            {
                rows[^1].Add(line);
            }
            else
            {
                rows.Add([line]);
            }
        }

        return [.. rows.Select(r => r.OrderBy(l => l.X).ToList())];
    }

    public static string ToText(IEnumerable<PdfPageText> pages) =>
        string.Join("\r\n\r\n", pages.Select(p => string.Join("\r\n", Rows(p).Select(r => string.Join('\t', r.Select(l => l.Text))))));

    public static void WriteDocx(Stream output, IReadOnlyList<PdfPageText> pages, IReadOnlyList<PdfPageSize> sizes)
    {
        using var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);
        Add("[Content_Types].xml", """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/></Types>""");
        Add("_rels/.rels", """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/></Relationships>""");
        using var stream = zip.CreateEntry("word/document.xml").Open();
        using var xml = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false) });
        xml.WriteStartDocument(true);
        xml.WriteStartElement("w", "document", Word);
        xml.WriteStartElement("body", Word);
        for (var i = 0; i < pages.Count; i++)
        {
            WritePage(xml, pages[i], newPage: i > 0);
        }

        var size = sizes.Count > 0 ? sizes[0] : new PdfPageSize(595, 842);
        xml.WriteStartElement("sectPr", Word);
        Element(xml, "pgSz", ("w", Twips(size.Width)), ("h", Twips(size.Height)));
        Element(xml, "pgMar", ("top", "850"), ("right", "850"), ("bottom", "850"), ("left", "1134"), ("header", "400"), ("footer", "400"), ("gutter", "0"));
        xml.WriteEndElement();
        xml.WriteEndElement();
        xml.WriteEndElement();
        xml.WriteEndDocument();

        void Add(string name, string content)
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
            writer.Write(content);
        }
    }

    private static void WritePage(XmlWriter xml, PdfPageText page, bool newPage)
    {
        var rows = Rows(page);
        var left = page.Lines.Count == 0 ? 0 : page.Lines.Min(l => l.X);
        if (rows.Count == 0)
        {
            Paragraph(xml, newPage, 0, []);
        }

        for (var i = 0; i < rows.Count; i++)
        {
            Paragraph(xml, newPage && i == 0, rows[i][0].X - left, rows[i]);
        }
    }

    private static void Paragraph(XmlWriter xml, bool newPage, double indent, IReadOnlyList<PdfTextLine> cells)
    {
        xml.WriteStartElement("p", Word);
        xml.WriteStartElement("pPr", Word);
        if (newPage)
        {
            Element(xml, "pageBreakBefore");
        }

        Element(xml, "spacing", ("before", "0"), ("after", "60"));
        Element(xml, "ind", ("left", Twips(Math.Max(0, indent))));
        xml.WriteEndElement();
        for (var i = 0; i < cells.Count; i++)
        {
            var style = cells[i].Style;
            xml.WriteStartElement("r", Word);
            xml.WriteStartElement("rPr", Word);
            var family = Valid(style.Family);
            Element(xml, "rFonts", ("ascii", family), ("hAnsi", family), ("cs", family));
            if (style.Bold)
            {
                Element(xml, "b");
            }

            if (style.Italic)
            {
                Element(xml, "i");
            }

            Element(xml, "color", ("val", style.Color.ToString("X6", CultureInfo.InvariantCulture)));
            Element(xml, "sz", ("val", Math.Max(2, Math.Round(style.Size * 2)).ToString(CultureInfo.InvariantCulture)));
            xml.WriteEndElement();
            if (i > 0)
            {
                Element(xml, "tab");
            }

            xml.WriteStartElement("t", Word);
            xml.WriteAttributeString("xml", "space", null, "preserve");
            xml.WriteString(Valid(cells[i].Text));
            xml.WriteEndElement();
            xml.WriteEndElement();
        }

        xml.WriteEndElement();
    }

    private static void Element(XmlWriter xml, string name, params (string Name, string Value)[] attributes)
    {
        xml.WriteStartElement(name, Word);
        foreach (var (key, value) in attributes)
        {
            xml.WriteAttributeString(key, Word, value);
        }

        xml.WriteEndElement();
    }

    private static string Twips(double points) => Math.Round(points * 20).ToString(CultureInfo.InvariantCulture);

    // Chữ trong PDF có thể lẫn ký tự điều khiển mà XML cấm.
    private static string Valid(string text) => string.Concat(text.Where(XmlConvert.IsXmlChar));
}
