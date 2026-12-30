using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using PdfTricc.Application.Common.Ai;
using PdfTricc.Application.Common.Interfaces;
using PdfTricc.Application.Common.Models;
using PdfTricc.Application.Common.Ocr;
using PdfTricc.Features.Editor.Services;

namespace PdfTricc.Features.AiChat.Services;

/// <summary>Đọc file người dùng đính kèm vào câu hỏi: ảnh thì thu gọn, còn lại lấy chữ ra. Mọi việc làm trên máy này.</summary>
public sealed class ChatFiles(IPdfEngine engine, IOcrEngine ocr)
{
    private const long MaxBytes = 50 * 1024 * 1024;
    private const int MaxText = 100_000;
    private const long MaxPdfBytes = 500 * 1024 * 1024;
    private const int MaxScans = 5; // số hình gửi kèm
    private const int MaxRead = 40; // số trang scan đọc chữ, khoảng 10 giây
    private const int ReadBatch = 8;

    private static readonly string[] Pictures = [".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff", ".webp"];
    private static readonly string[] Texts = [".txt", ".md", ".csv", ".json", ".xml", ".log", ".html", ".htm", ".yaml", ".yml", ".ini", ".sql", ".cs", ".py", ".js", ".ts"];

    public static IReadOnlyList<string> Extensions { get; } = [.. Pictures, ".pdf", ".docx", ".xlsx", .. Texts];

    /// <summary>Đọc một file. Không đọc được thì ném <see cref="ChatModelException"/> kèm lý do cho người dùng.</summary>
    public async Task<ChatFile> ReadAsync(string path)
    {
        var name = Path.GetFileName(path);
        var kind = Path.GetExtension(path).ToLowerInvariant();
        try
        {
            var most = kind == ".pdf" ? MaxPdfBytes : MaxBytes;
            if (new FileInfo(path).Length > most)
            {
                throw new ChatModelException($"{name} lớn hơn {most / 1024 / 1024} MB.");
            }

            if (Pictures.Contains(kind))
            {
                using var file = File.OpenRead(path);
                using var stream = file.AsRandomAccessStream();
                return new ChatFile { Name = name, Path = path, Pictures = [await ImageFiles.ToSmallJpegAsync(stream)] };
            }

            if (kind == ".pdf")
            {
                return await ReadPdfAsync(path, name);
            }

            var text = kind switch
            {
                ".docx" => await Task.Run(() => ReadWord(path)),
                ".xlsx" => await Task.Run(() => ReadExcel(path)),
                _ when Texts.Contains(kind) => await File.ReadAllTextAsync(path),
                _ => throw new ChatModelException($"Chưa đọc được loại file {(kind.Length > 0 ? kind : "này")}. Hãy dùng ảnh, PDF, Word (.docx), Excel (.xlsx) hoặc file chữ."),
            };
            return string.IsNullOrWhiteSpace(text) ? throw new ChatModelException($"{name} không có chữ nào.") : new ChatFile { Name = name, Path = path, Text = Cut(text) };
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or XmlException or System.Runtime.InteropServices.COMException)
        {
            Log.Warning(error, "Không đọc được file đính kèm cho trợ lý AI");
            throw new ChatModelException($"Không đọc được {name}. File có thể bị hỏng, có mật khẩu hoặc đang mở ở chương trình khác.");
        }
    }

    private async Task<ChatFile> ReadPdfAsync(string path, string name)
    {
        var opened = await engine.OpenAsync(path);
        if (opened.Document is not { } document)
        {
            throw new ChatModelException(opened.Status == PdfOpenStatus.PasswordRequired ? $"{name} có mật khẩu nên chưa đọc được." : $"Không mở được {name}.");
        }

        await using (document)
        {
            return await ReadAsync(document, name, path);
        }
    }

    /// <summary>Đọc một file PDF đang mở, kể cả phần vừa sửa chưa lưu. Trang scan thì máy tự đọc chữ, kèm vài hình đầu tiên.</summary>
    public async Task<ChatFile> ReadAsync(IPdfDocument document, string name, string? path)
    {
        var text = new StringBuilder();
        var pictures = new List<byte[]>();
        var read = new Dictionary<int, IReadOnlyList<OcrLine>>();
        var (tried, skipped) = (0, 0);
        for (var i = 0; i < document.Pages.Count && text.Length < MaxText; i++)
        {
            text.Append($"--- Trang {i + 1} ---\n");
            if (await LinesAsync(i) is { Count: > 0 } lines)
            {
                text.AppendJoin('\n', lines).Append('\n');
                continue;
            }

            if (!read.ContainsKey(i) && tried < MaxRead)
            {
                // Đọc luôn vài trang scan kế tiếp cùng lúc cho nhanh.
                var batch = new List<int>();
                for (var next = i; next < document.Pages.Count && batch.Count < Math.Min(ReadBatch, MaxRead - tried); next++)
                {
                    if ((await LinesAsync(next)).Count == 0)
                    {
                        batch.Add(next);
                    }
                }

                tried += batch.Count;
                foreach (var (page, seen) in await OcrPages.ReadAsync(document, batch, ocr, OcrLanguage.Vietnamese))
                {
                    read[page] = seen;
                }
            }

            if (!read.TryGetValue(i, out var words))
            {
                skipped++;
                text.Append("(trang scan, chưa đọc)\n");
                continue;
            }

            text.Append("(trang scan, máy đọc chữ từ hình nên có thể sai vài chỗ");
            if (pictures.Count < MaxScans && await document.RenderAsync(i, 1200) is { } picture)
            {
                pictures.Add(await ImageFiles.FromBmpAsync(picture, jpeg: true, 96));
                text.Append($"; nếu có hình kèm thì là hình thứ {pictures.Count} của file này");
            }

            text.Append(")\n").AppendJoin('\n', words.Select(line => line.Text)).Append('\n');
        }

        if (skipped > 0)
        {
            text.Append($"Còn {skipped} trang scan chưa đọc. Người dùng cần xem các trang đó thì mở file ở tab riêng rồi hỏi trong khung chat của tab đó.\n");
        }

        return new ChatFile { Name = name, Path = path, Text = Cut(text.ToString()), Pictures = pictures };

        async Task<List<string>> LinesAsync(int page)
        {
            var found = await document.ReadTextAsync(page);
            return [.. (found.Lines.Count > 0 ? found.Lines : found.Hidden).Select(line => line.Text)];
        }
    }

    private static string Cut(string text) => text.Length <= MaxText ? text : text[..MaxText] + "\n(File còn dài, phần sau không gửi kèm.)";

    private static XDocument? Load(ZipArchive zip, string name)
    {
        if (zip.GetEntry(name) is not { } entry)
        {
            return null;
        }

        if (entry.Length > 4 * MaxBytes)
        {
            throw new InvalidDataException("Nội dung giải nén quá lớn.");
        }

        using var stream = entry.Open();
        return XDocument.Load(stream);
    }

    // Lấy chữ theo đoạn; mỗi hàng của bảng là một dòng, các ô cách nhau bằng dấu |.
    private static string ReadWord(string path)
    {
        using var zip = new ZipArchive(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
        var body = Load(zip, "word/document.xml")?.Root?.Elements().FirstOrDefault(e => e.Name.LocalName == "body") ?? throw new InvalidDataException();
        var text = new StringBuilder();
        void Walk(XElement parent)
        {
            foreach (var item in parent.Elements())
            {
                switch (item.Name.LocalName)
                {
                    case "p":
                        text.Append(Paragraph(item)).Append('\n');
                        break;
                    case "tr":
                        text.AppendJoin(" | ", item.Elements().Where(e => e.Name.LocalName == "tc")
                            .Select(cell => string.Join(' ', cell.Descendants().Where(e => e.Name.LocalName == "p").Select(Paragraph)).Trim())).Append('\n');
                        break;
                    case "tbl" or "sdt" or "sdtContent":
                        Walk(item);
                        break;
                }
            }
        }

        Walk(body);
        return text.ToString();
    }

    private static string Paragraph(XElement paragraph) => string.Concat(paragraph.Descendants().Select(e => e.Name.LocalName switch
    {
        "t" => e.Value,
        "tab" when e.Parent?.Name.LocalName == "r" => "\t",
        "br" => "\n",
        _ => string.Empty,
    }));

    private static string ReadExcel(string path)
    {
        using var zip = new ZipArchive(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
        var book = Load(zip, "xl/workbook.xml")?.Root ?? throw new InvalidDataException();
        var links = Load(zip, "xl/_rels/workbook.xml.rels")?.Root?.Elements().ToDictionary(e => (string)e.Attribute("Id")!, e => (string)e.Attribute("Target")!) ?? [];
        var shared = Load(zip, "xl/sharedStrings.xml")?.Root?.Elements().Where(e => e.Name.LocalName == "si")
            .Select(e => string.Concat(e.Descendants().Where(t => t.Name.LocalName == "t" && t.Parent!.Name.LocalName != "rPh").Select(t => t.Value))).ToList() ?? [];
        var dates = DateStyles(Load(zip, "xl/styles.xml")?.Root);
        var from1904 = book.Descendants().Any(e => e.Name.LocalName == "workbookPr" && (string?)e.Attribute("date1904") is "1" or "true");
        var text = new StringBuilder();
        foreach (var sheet in book.Descendants().Where(e => e.Name.LocalName == "sheet"))
        {
            var id = (string?)sheet.Attributes().FirstOrDefault(a => a.Name.LocalName == "id" && a.Name.NamespaceName.Length > 0);
            if (id is null || !links.TryGetValue(id, out var target) || Load(zip, target.StartsWith('/') ? target[1..] : "xl/" + target)?.Root is not { } root)
            {
                continue;
            }

            text.Append($"--- Bảng {(string?)sheet.Attribute("name")} ---\n");
            foreach (var row in root.Descendants().Where(e => e.Name.LocalName == "row"))
            {
                var cells = row.Elements().Where(e => e.Name.LocalName == "c").Select(cell => (Place: (string?)cell.Attribute("r"), Value: Cell(cell, shared, dates, from1904))).Where(cell => cell.Value.Length > 0).ToList();
                if (cells.Count > 0)
                {
                    text.AppendJoin(" | ", cells.Select(cell => $"{cell.Place}: {cell.Value}")).Append('\n');
                }

                if (text.Length > MaxText)
                {
                    return text.ToString();
                }
            }
        }

        return text.ToString();
    }

    private static string Cell(XElement cell, List<string> shared, HashSet<int> dates, bool from1904)
    {
        var value = cell.Elements().FirstOrDefault(e => e.Name.LocalName == "v")?.Value ?? string.Empty;
        switch ((string?)cell.Attribute("t"))
        {
            case "s":
                return int.TryParse(value, out var index) && index >= 0 && index < shared.Count ? shared[index] : string.Empty;
            case "inlineStr":
                return string.Concat(cell.Descendants().Where(e => e.Name.LocalName == "t").Select(e => e.Value));
            case "b":
                return value == "1" ? "TRUE" : "FALSE";
            case null or "n" when dates.Contains((int?)cell.Attribute("s") ?? 0) && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var day) && day is >= 1 and < 2_900_000:
                var time = DateTime.FromOADate(from1904 ? day + 1462 : day);
                return time.TimeOfDay == TimeSpan.Zero ? $"{time:dd/MM/yyyy}" : $"{time:dd/MM/yyyy HH:mm}";
            default:
                return value;
        }
    }

    // Excel ghi ngày bằng số; phải xem kiểu của ô mới biết đó là ngày.
    private static HashSet<int> DateStyles(XElement? styles)
    {
        if (styles is null)
        {
            return [];
        }

        var custom = styles.Descendants().Where(e => e.Name.LocalName == "numFmt" && e.Parent!.Name.LocalName == "numFmts")
            .Where(e => System.Text.RegularExpressions.Regex.Replace((string?)e.Attribute("formatCode") ?? string.Empty, "\"[^\"]*\"|\\[[^\\]]*\\]|\\\\.", string.Empty).IndexOfAny(['d', 'D', 'y', 'Y']) >= 0)
            .Select(e => (int)e.Attribute("numFmtId")!).ToHashSet();
        return styles.Elements().FirstOrDefault(e => e.Name.LocalName == "cellXfs")?.Elements()
            .Select((e, i) => (Index: i, Format: (int?)e.Attribute("numFmtId") ?? 0))
            .Where(style => style.Format is >= 14 and <= 17 or 22 || custom.Contains(style.Format)).Select(style => style.Index).ToHashSet() ?? [];
    }
}
