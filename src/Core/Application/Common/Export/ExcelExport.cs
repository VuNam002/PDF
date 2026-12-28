using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using PdfTricc.Application.Common.Models;

namespace PdfTricc.Application.Common.Export;

/// <summary>
/// Xuất chữ trong file ra .xlsx, mỗi trang một sheet. PDF không lưu bảng, nên cột được đoán từ các ô nằm thẳng nhau;
/// không có đường kẻ và ô gộp.
/// </summary>
public static class ExcelExport
{
    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string Relations = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string Packages = "http://schemas.openxmlformats.org/package/2006/relationships";
    private const string General = "General";

    /// <param name="firstPage">Số của trang đầu trong <paramref name="pages"/>, để đặt tên sheet.</param>
    public static void WriteXlsx(Stream output, IReadOnlyList<PdfPageText> pages, int firstPage = 1)
    {
        var styles = new List<(string Format, bool Bold)> { (General, false) };
        using var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);
        for (var i = 0; i < pages.Count; i++)
        {
            Write(zip, $"xl/worksheets/sheet{i + 1}.xml", xml => WriteSheet(xml, pages[i], styles));
        }

        Write(zip, "xl/styles.xml", xml => WriteStyles(xml, styles));
        Write(zip, "xl/workbook.xml", xml =>
        {
            xml.WriteStartElement("workbook", Main);
            xml.WriteAttributeString("xmlns", "r", null, Relations);
            xml.WriteStartElement("sheets", Main);
            for (var i = 1; i <= pages.Count; i++)
            {
                xml.WriteStartElement("sheet", Main);
                xml.WriteAttributeString("name", $"Trang {firstPage + i - 1}");
                xml.WriteAttributeString("sheetId", $"{i}");
                xml.WriteAttributeString("id", Relations, $"rId{i}");
                xml.WriteEndElement();
            }

            xml.WriteEndElement();
            xml.WriteEndElement();
        });
        Write(zip, "xl/_rels/workbook.xml.rels", xml =>
        {
            xml.WriteStartElement("Relationships", Packages);
            for (var i = 1; i <= pages.Count; i++)
            {
                Relation(xml, $"rId{i}", "worksheet", $"worksheets/sheet{i}.xml");
            }

            Relation(xml, $"rId{pages.Count + 1}", "styles", "styles.xml");
            xml.WriteEndElement();
        });
        Write(zip, "_rels/.rels", xml =>
        {
            xml.WriteStartElement("Relationships", Packages);
            Relation(xml, "rId1", "officeDocument", "xl/workbook.xml");
            xml.WriteEndElement();
        });
        Write(zip, "[Content_Types].xml", xml =>
        {
            const string types = "http://schemas.openxmlformats.org/package/2006/content-types";
            const string sheet = "application/vnd.openxmlformats-officedocument.spreadsheetml.";
            xml.WriteStartElement("Types", types);
            Type("Default", "Extension", "rels", "application/vnd.openxmlformats-package.relationships+xml");
            Type("Default", "Extension", "xml", "application/xml");
            Type("Override", "PartName", "/xl/workbook.xml", sheet + "sheet.main+xml");
            Type("Override", "PartName", "/xl/styles.xml", sheet + "styles+xml");
            for (var i = 1; i <= pages.Count; i++)
            {
                Type("Override", "PartName", $"/xl/worksheets/sheet{i}.xml", sheet + "worksheet+xml");
            }

            xml.WriteEndElement();

            void Type(string element, string key, string value, string type)
            {
                xml.WriteStartElement(element, types);
                xml.WriteAttributeString(key, value);
                xml.WriteAttributeString("ContentType", type);
                xml.WriteEndElement();
            }
        });
    }

    /// <summary>Các hàng của trang, mỗi ô kèm cột của nó (từ 0).</summary>
    public static IReadOnlyList<IReadOnlyList<(int Column, PdfTextLine Line)>> Table(PdfPageText page)
    {
        var rows = TextExport.Rows(page);
        var columns = Columns(rows);
        return [.. rows.Select(r => r.Select(l => (ColumnOf(l, columns), l)).ToList())];
    }

    /// <summary>
    /// Đọc số viết kiểu Việt Nam lẫn kiểu Anh. null là để nguyên thành chữ, gồm cả số không chắc cách đọc
    /// ("1.234" có thể là một nghìn hai trăm hoặc một phẩy hai) và mã có số 0 ở đầu.
    /// </summary>
    public static (double Value, string Format)? Number(string text)
    {
        text = text.Trim();
        if (text.Count(char.IsAsciiDigit) > 15) // Excel chỉ giữ được 15 chữ số
        {
            return null;
        }

        if (Regex.IsMatch(text, @"^-?(0|[1-9][0-9]*)$"))
        {
            return (double.Parse(text, CultureInfo.InvariantCulture), "0");
        }

        foreach (var (group, point) in new[] { ('.', ','), (',', '.') })
        {
            var grouped = Regex.Match(text, $@"^-?[1-9][0-9]{{0,2}}(\{group}[0-9]{{3}})+(\{point}([0-9]+))?$");
            if (grouped.Success && (grouped.Groups[1].Captures.Count > 1 || grouped.Groups[3].Success))
            {
                return (Parse(text.Replace($"{group}", string.Empty), point), "#,##0" + Decimals(grouped.Groups[3].Length));
            }

            var plain = Regex.Match(text, $@"^-?(0|[1-9][0-9]*)\{point}([0-9]+)$");
            if (plain.Success && (plain.Groups[2].Length != 3 || plain.Groups[1].Value == "0"))
            {
                return (Parse(text, point), "0" + Decimals(plain.Groups[2].Length));
            }
        }

        return null;

        static double Parse(string value, char point) => double.Parse(value.Replace(point, '.'), CultureInfo.InvariantCulture);
        static string Decimals(int count) => count == 0 ? string.Empty : "." + new string('0', count);
    }

    // Ô hẹp xét trước: ô rộng phủ lên nhiều cột (tiêu đề chung) không được làm các cột đó nhập một.
    private static List<(double Left, double Right)> Columns(IReadOnlyList<IReadOnlyList<PdfTextLine>> rows)
    {
        var columns = new List<(double Left, double Right)>();
        foreach (var cell in rows.Where(r => r.Count > 1).SelectMany(r => r).OrderBy(l => l.Width))
        {
            var (left, right) = (cell.X, cell.X + cell.Width);
            var hits = Enumerable.Range(0, columns.Count).Where(i => columns[i].Left < right && columns[i].Right > left).ToList();
            if (hits.Count == 0)
            {
                columns.Add((left, right));
            }
            else if (hits.Count == 1)
            {
                var column = columns[hits[0]];
                columns[hits[0]] = (Math.Min(column.Left, left), Math.Max(column.Right, right));
            }
        }

        if (columns.Count == 0)
        {
            columns.Add((0, 0)); // trang không có bảng: tất cả ở cột A
        }

        columns.Sort();
        return columns;
    }

    private static int ColumnOf(PdfTextLine cell, List<(double Left, double Right)> columns)
    {
        // Theo mép trái, để tiêu đề chung nằm ở cột đầu tiên nó phủ lên.
        var hit = columns.FindIndex(c => c.Left < cell.X + cell.Width && c.Right > cell.X);
        return hit >= 0 ? hit : Enumerable.Range(0, columns.Count).MinBy(i => Math.Abs(columns[i].Left - cell.X));
    }

    private static void WriteSheet(XmlWriter xml, PdfPageText page, List<(string Format, bool Bold)> styles)
    {
        var rows = Table(page);
        xml.WriteStartElement("worksheet", Main);
        var widths = rows.Where(r => r.Count > 1).SelectMany(r => r).GroupBy(c => c.Column).OrderBy(g => g.Key).ToList();
        if (widths.Count > 0)
        {
            xml.WriteStartElement("cols", Main);
            foreach (var column in widths)
            {
                xml.WriteStartElement("col", Main);
                xml.WriteAttributeString("min", $"{column.Key + 1}");
                xml.WriteAttributeString("max", $"{column.Key + 1}");
                xml.WriteAttributeString("width", Math.Clamp(column.Max(c => c.Line.Text.Length) + 3, 6, 60).ToString(CultureInfo.InvariantCulture));
                xml.WriteAttributeString("customWidth", "1");
                xml.WriteEndElement();
            }

            xml.WriteEndElement();
        }

        xml.WriteStartElement("sheetData", Main);
        for (var i = 0; i < rows.Count; i++)
        {
            xml.WriteStartElement("row", Main);
            xml.WriteAttributeString("r", $"{i + 1}");
            foreach (var cell in rows[i].GroupBy(c => c.Column).OrderBy(g => g.Key))
            {
                WriteCell(xml, $"{ColumnName(cell.Key)}{i + 1}", cell.Key == 0, [.. cell.Select(c => c.Line)], styles);
            }

            xml.WriteEndElement();
        }

        xml.WriteEndElement();
        xml.WriteEndElement();
    }

    private static void WriteCell(XmlWriter xml, string name, bool first, IReadOnlyList<PdfTextLine> lines, List<(string Format, bool Bold)> styles)
    {
        var text = string.Join(' ', lines.Select(l => l.Text));
        var number = Number(text);
        if (first && number is { Format: not "0" })
        {
            number = null; // cột đầu hay là số mục (1.1, 1.10), không phải số lẻ
        }

        var style = (number?.Format ?? General, lines[0].Style.Bold);
        if (!styles.Contains(style))
        {
            styles.Add(style);
        }

        xml.WriteStartElement("c", Main);
        xml.WriteAttributeString("r", name);
        xml.WriteAttributeString("s", $"{styles.IndexOf(style)}");
        if (number is { } n)
        {
            xml.WriteElementString("v", Main, n.Value.ToString("R", CultureInfo.InvariantCulture));
        }
        else
        {
            xml.WriteAttributeString("t", "inlineStr");
            xml.WriteStartElement("is", Main);
            xml.WriteStartElement("t", Main);
            xml.WriteAttributeString("xml", "space", null, "preserve");
            xml.WriteString(string.Concat(text.Where(XmlConvert.IsXmlChar)));
            xml.WriteEndElement();
            xml.WriteEndElement();
        }

        xml.WriteEndElement();
    }

    private static void WriteStyles(XmlWriter xml, List<(string Format, bool Bold)> styles)
    {
        var formats = styles.Select(s => s.Format).Where(f => f != General).Distinct().ToList();
        xml.WriteStartElement("styleSheet", Main);
        if (formats.Count > 0)
        {
            Start("numFmts", formats.Count);
            for (var i = 0; i < formats.Count; i++)
            {
                xml.WriteStartElement("numFmt", Main);
                xml.WriteAttributeString("numFmtId", $"{164 + i}");
                xml.WriteAttributeString("formatCode", formats[i]);
                xml.WriteEndElement();
            }

            xml.WriteEndElement();
        }

        xml.WriteRaw("""<fonts count="2"><font><sz val="11"/><name val="Calibri"/></font><font><b/><sz val="11"/><name val="Calibri"/></font></fonts><fills count="2"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill></fills><borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders><cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>""");
        Start("cellXfs", styles.Count);
        foreach (var (format, bold) in styles)
        {
            xml.WriteStartElement("xf", Main);
            xml.WriteAttributeString("numFmtId", format == General ? "0" : $"{164 + formats.IndexOf(format)}");
            xml.WriteAttributeString("fontId", bold ? "1" : "0");
            xml.WriteAttributeString("fillId", "0");
            xml.WriteAttributeString("borderId", "0");
            xml.WriteAttributeString("xfId", "0");
            xml.WriteAttributeString("applyNumberFormat", "1");
            xml.WriteAttributeString("applyFont", "1");
            xml.WriteEndElement();
        }

        xml.WriteEndElement();
        xml.WriteEndElement();

        void Start(string name, int count)
        {
            xml.WriteStartElement(name, Main);
            xml.WriteAttributeString("count", $"{count}");
        }
    }

    private static string ColumnName(int column) =>
        column < 26 ? $"{(char)('A' + column)}" : ColumnName(column / 26 - 1) + (char)('A' + column % 26);

    private static void Relation(XmlWriter xml, string id, string type, string target)
    {
        xml.WriteStartElement("Relationship", Packages);
        xml.WriteAttributeString("Id", id);
        xml.WriteAttributeString("Type", $"{Relations}/{type}");
        xml.WriteAttributeString("Target", target);
        xml.WriteEndElement();
    }

    private static void Write(ZipArchive zip, string name, Action<XmlWriter> content)
    {
        using var stream = zip.CreateEntry(name).Open();
        using var xml = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false) });
        xml.WriteStartDocument(true);
        content(xml);
        xml.WriteEndDocument();
    }
}
