using System.Text;
using System.Text.RegularExpressions;
using PdfTricc.Application.Common.Models;
using static PdfTricc.Infrastructure.Pdf.PdfiumNative;

namespace PdfTricc.Infrastructure.Pdf;

/// <summary>
/// Một đối tượng chữ của PDF: có thể là cả dòng, vài từ, hoặc chỉ một ký tự, tuỳ chương trình tạo file.
/// Vị trí tính theo hướng chữ: <see cref="Start"/>, <see cref="End"/> dọc theo dòng, <see cref="Across"/> là đường chân chữ.
/// </summary>
internal sealed record TextRun(IntPtr Object, int Index, IntPtr Font, string FontName, float FontSize, Matrix Matrix, int RenderMode, (uint R, uint G, uint B, uint A) Color)
{
    public string Text { get; set; } = string.Empty;

    public double End { get; set; }

    /// <summary>Hết ký tự cuối cùng không phải dấu cách.</summary>
    public double TextEnd { get; set; }

    public double Stretch { get; } = Math.Sqrt(Matrix.A * Matrix.A + Matrix.B * Matrix.B);

    public (double X, double Y) Direction => Stretch > 0 ? (Matrix.A / Stretch, Matrix.B / Stretch) : (1, 0);

    public double Start => Along(Matrix.E, Matrix.F);

    public double Across => -Matrix.E * Direction.Y + Matrix.F * Direction.X;

    /// <summary>Cỡ chữ thật trên trang (điểm).</summary>
    public double Height => FontSize * Math.Abs(-Matrix.C * Direction.Y + Matrix.D * Direction.X);

    public bool Bold => Regex.IsMatch(FontName, "bold|black|heavy|demi|^(CM|VN|SF|EC)(BX|SSBX|B)[A-Z]*[0-9]+$", RegexOptions.IgnoreCase);

    public bool Italic => Regex.IsMatch(FontName, "italic|oblique|^(CM|VN|SF|EC)(BX|SS)?(TI|SL|I)[0-9]+$", RegexOptions.IgnoreCase) || (FPDFFont_GetFlags(Font) & FontItalic) != 0;

    public double Along(double x, double y) => x * Direction.X + y * Direction.Y;

    public PdfTextStyle Style => new(
        SystemFont.FamilyFor(FontName) ?? Regex.Split(FontName, "[-,]")[0],
        Math.Round(Height, 1), Bold, Italic, (int)(Color.R << 16 | Color.G << 8 | Color.B));
}

/// <summary>PDF không có khái niệm "dòng": dòng là các đối tượng chữ cùng đường chân, cách nhau không quá một cỡ chữ.</summary>
internal sealed record TextRow(List<TextRun> Runs)
{
    /// <summary>Các dòng thật trên trang nếu đây là dấu đầu dòng nhập với dòng chữ đứng rời sau nó.</summary>
    public (TextRow Marker, TextRow Line)? Joined { get; init; }

    public TextRun First => Runs[0];

    public static TextRow Join(TextRow marker, TextRow line) =>
        new([.. marker.Runs.Select((r, i) => i == marker.Runs.Count - 1 ? r with { Text = r.Text.TrimEnd() + ' ', End = r.End, TextEnd = r.TextEnd } : r), .. line.Runs]) { Joined = (marker, line) };

    public string Text => string.Concat(Runs.Select(r => r.Text)).TrimEnd();

    public double End => Runs.Max(r => r.TextEnd);
}

/// <summary>Đọc các dòng chữ của một trang đang mở. Chỉ gọi khi giữ <see cref="PdfiumEngine.Gate"/>.</summary>
internal static class PdfiumPageText
{
    private const int DisplayScale = 50; // PDFium đổi toạ độ ra số nguyên nên phải phóng lên để không mất độ chính xác

    /// <summary>Khoảng hở (theo cỡ chữ) được coi là dấu cách.</summary>
    private const double SpaceGap = 0.17;

    // Phông chữ thường của LaTeX; phông ký hiệu toán (CMSY, CMMI, CMEX) dùng các mã này cho hình khác.
    private const string LatexText = "^((CM|VN|SF|EC)(R|B|BX|TI|SL|SS|CSC|DUNH|BXTI|BXSL|SSBX|SSI|SSDC|RM|SX|SI)[0-9]+$|LM(Roman|Sans)|TeXGyre)";

    public static string FontName(IntPtr font)
    {
        var length = FPDFFont_GetBaseFontName(font, null, 0);
        if (length <= 1)
        {
            return string.Empty;
        }

        var buffer = new byte[length];
        FPDFFont_GetBaseFontName(font, buffer, length);
        return Regex.Replace(Encoding.UTF8.GetString(buffer, 0, (int)length - 1), "^[A-Z]{6}[+_]", string.Empty);
    }

    /// <summary>Các ký tự đọc được trên trang cùng đối tượng chứa nó, bỏ các dấu cách và xuống dòng do PDFium tự thêm.</summary>
    public static IEnumerable<(IntPtr Object, char Character)> Characters(IntPtr page)
    {
        var text = FPDFText_LoadPage(page);
        try
        {
            for (var i = 0; i < FPDFText_CountChars(text); i++)
            {
                if (FPDFText_IsGenerated(text, i) != 1)
                {
                    var unicode = FPDFText_GetUnicode(text, i);
                    var obj = FPDFText_GetTextObject(text, i);
                    if (Ligature(obj, unicode) is { } letters)
                    {
                        foreach (var letter in letters)
                        {
                            yield return (obj, letter);
                        }

                        continue;
                    }

                    yield return (obj, unicode == 0xA0 ? '\u00A0' : Clean(unicode));
                }
            }
        }
        finally
        {
            FPDFText_ClosePage(text);
        }
    }

    public static List<TextRow> Rows(IntPtr page) => Group(Runs(page, hidden: false));

    /// <summary>Các dòng của lớp chữ ẩn trên ảnh scan: tìm và chép được, không sửa được.</summary>
    public static List<TextRow> HiddenRows(IntPtr page) => Group(Runs(page, hidden: true));

    public static PdfPageText Read(IntPtr page, PdfPageSize size)
    {
        var rows = Rows(page);
        var text = new PdfPageText(rows.Count > 0 ? PdfPageTextKind.Editable : KindWithoutRows(page), Lines(page, size, rows))
        {
            Hidden = [.. HiddenRows(page).Select((row, i) => ToLine(page, size, row, PdfPageText.FirstHidden + i))],
        };
        return text with { IsPicture = HasPagePicture(page, size.Width * size.Height), IsHiddenThorough = text.Hidden.Count > 0 && PdfiumHiddenText.IsThorough(page) };
    }

    private static PdfPageTextKind KindWithoutRows(IntPtr page)
    {
        var hasImage = Enumerable.Range(0, FPDFPage_CountObjects(page)).Any(i => FPDFPageObj_GetType(FPDFPage_GetObject(page, i)) == ObjectImage);
        var hasText = Characters(page).Any(c => !char.IsWhiteSpace(c.Character));
        return hasImage ? PdfPageTextKind.Scan : hasText ? PdfPageTextKind.Locked : PdfPageTextKind.Empty;
    }

    /// <summary>Các ảnh, kể cả nằm trong khối lồng một lớp, phủ quá nửa trang. Máy scan hay cắt trang thành nhiều dải nên phải cộng lại.</summary>
    private static bool HasPagePicture(IntPtr page, double area)
    {
        double covered = 0;
        for (var i = 0; i < FPDFPage_CountObjects(page); i++)
        {
            var obj = FPDFPage_GetObject(page, i);
            var type = FPDFPageObj_GetType(obj);
            var isPicture = type == ObjectImage || (type == ObjectForm && Enumerable.Range(0, FPDFFormObj_CountObjects(obj)).Any(n => FPDFPageObj_GetType(FPDFFormObj_GetObject(obj, (uint)n)) == ObjectImage));
            if (isPicture && FPDFPageObj_GetBounds(obj, out var left, out var bottom, out var right, out var top) != 0)
            {
                covered += (double)(right - left) * (top - bottom);
            }
        }

        return covered > area / 2;
    }

    /// <summary>Từ toạ độ trong file ra toạ độ trên trang đang hiện (điểm, gốc trên trái, đã tính hướng xoay).</summary>
    public static (double X, double Y) ToDisplay(IntPtr page, PdfPageSize size, double x, double y)
    {
        FPDF_PageToDevice(page, 0, 0, (int)(size.Width * DisplayScale), (int)(size.Height * DisplayScale), 0, x, y, out var left, out var top);
        return ((double)left / DisplayScale, (double)top / DisplayScale);
    }

    public static (double X, double Y) FromDisplay(IntPtr page, PdfPageSize size, double x, double y)
    {
        FPDF_DeviceToPage(page, 0, 0, (int)(size.Width * DisplayScale), (int)(size.Height * DisplayScale), 0, (int)(x * DisplayScale), (int)(y * DisplayScale), out var pageX, out var pageY);
        return (pageX, pageY);
    }

    /// <summary>
    /// Chữ ghép (fi, fl) trong phông LaTeX không khai Unicode: PDFium trả về mã trong phông, theo bảng mã OT1 hoặc T1. null nếu không phải.
    /// </summary>
    public static string? Ligature(IntPtr obj, uint unicode)
    {
        var letters = unicode switch
        {
            0x0B or 0x1B => "ff",
            0x0C or 0x1C => "fi",
            0x0D or 0x1D => "fl",
            0x0E or 0x1E => "ffi",
            0x0F or 0x1F => "ffl",
            _ => null,
        };
        return letters is not null && obj != IntPtr.Zero && Regex.IsMatch(FontName(FPDFTextObj_GetFont(obj)), LatexText, RegexOptions.IgnoreCase) ? letters : null;
    }

    private static char Clean(uint unicode) => unicode switch
    {
        0xA0 => ' ',
        2 => '-', // dấu nối cuối dòng
        0 or > 0xFFFF or (>= 0xD800 and < 0xE000) => '\uFFFD',
        _ => (char)unicode,
    };

    private static List<TextRun> Runs(IntPtr page, bool hidden)
    {
        var runs = new Dictionary<IntPtr, TextRun>();
        for (var i = 0; i < FPDFPage_CountObjects(page); i++)
        {
            var obj = FPDFPage_GetObject(page, i);
            if (FPDFPageObj_GetType(obj) != ObjectText || FPDFTextObj_GetTextRenderMode(obj) == RenderInvisible != hidden)
            {
                continue;
            }

            FPDFPageObj_GetMatrix(obj, out var matrix);
            FPDFTextObj_GetFontSize(obj, out var size);
            if (FPDFPageObj_GetFillColor(obj, out var r, out var g, out var b, out var a) == 0)
            {
                (r, g, b, a) = (0, 0, 0, 255);
            }

            var font = FPDFTextObj_GetFont(obj);
            runs[obj] = new TextRun(obj, i, font, FontName(font), size, matrix, FPDFTextObj_GetTextRenderMode(obj), (r, g, b, a));
        }

        var text = FPDFText_LoadPage(page);
        var space = false; // PDFium thấy có dấu cách trước ký tự kế tiếp
        var last = IntPtr.Zero;
        for (var i = 0; i < FPDFText_CountChars(text); i++)
        {
            if (FPDFText_IsGenerated(text, i) == 1)
            {
                space = true;
                continue;
            }

            var obj = FPDFText_GetTextObject(text, i);
            var unicode = FPDFText_GetUnicode(text, i);
            var ligature = Ligature(obj, unicode);
            if (runs.TryGetValue(obj, out var run) && (ligature is not null || unicode is 0 or 2 or >= 32))
            {
                var isFirst = run.Text.Length == 0;
                run.Text += (space && last == obj && !run.Text.EndsWith(' ') ? " " : string.Empty) + (ligature ?? Clean(unicode).ToString());
                FPDFText_GetCharOrigin(text, i, out var x, out var y);
                var width = (ligature ?? string.Empty).Sum(c => FPDFFont_GetGlyphWidth(run.Font, c, run.FontSize, out var part) != 0 && part > 0 ? part : run.FontSize * 0.29f);
                if (ligature is null)
                {
                    FPDFFont_GetGlyphWidth(run.Font, unicode, run.FontSize, out width);
                }

                var end = run.Along(x, y) + width * run.Stretch;
                run.End = isFirst ? end : Math.Max(run.End, end);
                run.TextEnd = unicode is 32 or 0xA0 ? run.TextEnd : run.End;
            }

            space = false;
            last = obj;
        }

        FPDFText_ClosePage(text);
        return [.. runs.Values.Where(r => r.Text.Length > 0 && r.Height > 0.5)];
    }

    private static List<TextRow> Group(List<TextRun> runs)
    {
        var all = new List<TextRow>();
        foreach (var direction in runs.GroupBy(r => (int)Math.Round(Math.Atan2(r.Direction.Y, r.Direction.X) * 180 / Math.PI)).OrderBy(g => Math.Abs(g.Key)))
        {
            var rows = new List<TextRow>();
            var baseline = new List<TextRun>();
            foreach (var run in direction.OrderByDescending(r => r.Across).ThenBy(r => r.Start))
            {
                if (baseline.Count > 0 && baseline[0].Across - run.Across > 0.2 * Math.Min(run.Height, baseline[0].Height))
                {
                    Split(baseline, rows);
                    baseline = [];
                }

                baseline.Add(run);
            }

            Split(baseline, rows);
            do
            {
                JoinRaised(rows);
            }
            while (JoinAcross(rows));

            all.AddRange(rows);
        }

        foreach (var row in all)
        {
            for (var i = 1; i < row.Runs.Count; i++)
            {
                var (left, right) = (row.Runs[i - 1], row.Runs[i]);
                if (right.Start - left.End > SpaceGap * Math.Min(left.Height, right.Height) && !left.Text.EndsWith(' ') && !right.Text.StartsWith(' '))
                {
                    left.Text += ' ';
                }
            }
        }

        return [.. all.Where(r => !string.IsNullOrWhiteSpace(r.Text))];

        static void Split(List<TextRun> baseline, List<TextRow> rows)
        {
            var row = new List<TextRun>();
            foreach (var run in baseline.OrderBy(r => r.Start))
            {
                if (row.Count > 0)
                {
                    var gap = run.Start - row[^1].End;
                    var height = Math.Min(run.Height, row[^1].Height);
                    // Hở rộng là sang ô khác của bảng; đè lên nhau là chữ in chồng, không phải nối tiếp.
                    if (gap > Math.Max(run.Height, row[^1].Height) || gap < -height / 2)
                    {
                        rows.Add(new TextRow(row));
                        row = [];
                    }
                }

                row.Add(run);
            }

            if (row.Count > 0)
            {
                rows.Add(new TextRow(row));
            }
        }
    }

    /// <summary>Chỉ số trên, chỉ số dưới (m², H₂O) có đường chân riêng nhưng dính sát chữ bên cạnh: nhập vào cùng dòng.</summary>
    private static void JoinRaised(List<TextRow> rows)
    {
        for (var i = 0; i < rows.Count; i++)
        {
            for (var j = rows.Count - 1; j > i; j--)
            {
                if (Touches(rows[i], rows[j]) || Touches(rows[j], rows[i]))
                {
                    rows[i] = new TextRow([.. rows[i].Runs.Concat(rows[j].Runs).OrderBy(r => r.Start)]);
                    rows.RemoveAt(j);
                    j = rows.Count;
                }
            }
        }

        static bool Touches(TextRow left, TextRow right) => left.Runs.Any(l =>
        {
            var r = right.First;
            var height = Math.Max(l.Height, r.Height);
            var (gap, raised) = (r.Start - l.TextEnd, Math.Abs(l.Across - r.Across));
            // Chữ A và E trong chữ "LaTeX" lùi hẳn vào chữ đứng trước.
            var nested = right.Runs.Count == 1 && r.Text.Trim().Length == 1 && raised < 0.3 * height && r.Start > l.Start;
            return raised < 0.5 * height && gap > (nested ? -0.45 : -0.1) * height && gap < 0.3 * height;
        });
    }

    /// <summary>Nhập chỉ số vào dòng xong thì chỗ hở quanh công thức hẹp lại: hai nửa cùng đường chân chữ mà không còn cách xa thì là một dòng.</summary>
    private static bool JoinAcross(List<TextRow> rows)
    {
        for (var i = 0; i < rows.Count; i++)
        {
            for (var j = 0; j < rows.Count; j++)
            {
                if (i != j && Follows(rows[i], rows[j]))
                {
                    rows[Math.Min(i, j)] = new TextRow([.. rows[i].Runs.Concat(rows[j].Runs).OrderBy(r => r.Start)]);
                    rows.RemoveAt(Math.Max(i, j));
                    return true;
                }
            }
        }

        return false;

        static bool Follows(TextRow left, TextRow right)
        {
            var (first, end) = (right.First, left.End);
            var height = left.Runs.Max(r => r.Height);
            return left.Runs.Count > 1 && first.Start - end <= Math.Max(height, first.Height) && first.Start - end >= -0.1 * first.Height
                && left.Runs.Any(l => Math.Abs(l.Across - first.Across) < 0.05 * first.Height && Math.Abs(l.Height - first.Height) < 0.2 * first.Height);
        }
    }

    public static List<PdfTextLine> Lines(IntPtr page, PdfPageSize size, List<TextRow> rows) => [.. rows.Select((row, i) => ToLine(page, size, row, i))];

    /// <summary>Khung của một đoạn trong dòng. Chỉ cần gần đúng nên chia bề ngang mỗi cụm theo bề rộng ký tự.</summary>
    public static PdfRect PartOf(IntPtr page, PdfPageSize size, TextRow row, int start, int length)
    {
        var (from, to) = (double.MaxValue, double.MinValue);
        var at = 0;
        foreach (var run in row.Runs)
        {
            var widths = run.Text.Select(c => FPDFFont_GetGlyphWidth(run.Font, c, run.FontSize, out var w) != 0 && w > 0 ? w : run.FontSize * 0.25).ToArray();
            var letters = run.Text.TrimEnd().Length;
            var scale = (run.TextEnd - run.Start) / Math.Max(0.01, widths.Take(letters).Sum());
            for (int i = Math.Max(0, start - at), end = Math.Min(run.Text.Length, start + length - at); i < end; i++)
            {
                var left = run.Start + widths.Take(i).Sum() * scale;
                from = Math.Min(from, left);
                to = Math.Max(to, left + widths[i] * scale);
            }

            at += run.Text.Length;
        }

        return Box(page, size, row, from, to);
    }

    /// <summary>Chữ bôi được trên trang scan: lớp chữ ẩn chưa bị che, cùng chữ thật gõ đè lên trang.</summary>
    public static PdfInk Ink(IntPtr page, PdfPageSize size)
    {
        var hidden = HiddenRows(page);
        if (hidden.Count == 0)
        {
            return PdfInk.Empty;
        }

        var covers = PdfiumMarks.Covers(page, size);
        return new PdfInk([.. hidden.SelectMany(r => Seen(ToInk(page, size, r, isHidden: true), covers)), .. Rows(page).Select(r => ToInk(page, size, r, isHidden: false))]);
    }

    private static PdfInkLine ToInk(IntPtr page, PdfPageSize size, TextRow row, bool isHidden)
    {
        var (line, start) = (ToLine(page, size, row, 0), row.First.Start);
        var (length, edges) = (Math.Max(0.01, row.End - start), new List<float>());
        var end = 0.0;
        foreach (var run in row.Runs)
        {
            var widths = run.Text.Select(c => FPDFFont_GetGlyphWidth(run.Font, c, run.FontSize, out var w) != 0 && w > 0 ? w : run.FontSize * 0.25).ToArray();
            var scale = (run.TextEnd - run.Start) / Math.Max(0.01, widths.Take(run.Text.TrimEnd().Length).Sum());
            var at = run.Start - start;
            foreach (var width in widths)
            {
                end = Math.Clamp(at / length, end, 1);
                edges.Add((float)end);
                at += width * scale;
            }
        }

        edges.RemoveRange(line.Text.Length, edges.Count - line.Text.Length);
        edges.Add(1);
        return new PdfInkLine(line.Text, new PdfRect(line.X, line.Y, line.Width, line.Height), line.Turn, [.. edges], isHidden);
    }

    /// <summary>Các đoạn của dòng không nằm dưới miếng che.</summary>
    private static IEnumerable<PdfInkLine> Seen(PdfInkLine line, IReadOnlyList<PdfRect> covers)
    {
        var near = covers.Where(c => c.X < line.Bounds.Right && c.Right > line.Bounds.X && c.Y < line.Bounds.Bottom && c.Bottom > line.Bounds.Y).ToList();
        if (near.Count == 0)
        {
            yield return line;
            yield break;
        }

        for (int from = 0, to; from < line.Text.Length; from = to)
        {
            var isSeen = IsSeen(from);
            for (to = from + 1; to < line.Text.Length && IsSeen(to) == isSeen; to++)
            {
            }

            if (isSeen && !string.IsNullOrWhiteSpace(line.Text[from..to]))
            {
                var (first, length) = (line.Edges[from], Math.Max(1e-6f, line.Edges[to] - line.Edges[from]));
                yield return line with { Text = line.Text[from..to], Bounds = line.Part(from, to), Edges = [.. line.Edges[from..(to + 1)].Select(e => (e - first) / length)] };
            }
        }

        bool IsSeen(int at)
        {
            var box = line.Part(at, at + 1);
            return !near.Exists(c => c.Contains(box.X + box.Width / 2, box.Y + box.Height / 2));
        }
    }

    public static PdfTextLine ToLine(IntPtr page, PdfPageSize size, TextRow row, int id)
    {
        var box = Box(page, size, row, row.First.Start, row.End);
        var (dx, dy) = row.First.Direction;
        var (from, to) = (ToDisplay(page, size, 0, 0), ToDisplay(page, size, dx * 100, dy * 100));
        var turn = -(int)Math.Round(Math.Atan2(to.Y - from.Y, to.X - from.X) / (Math.PI / 2)) & 3;
        return new PdfTextLine(id, row.Text, box.X, box.Y, box.Width, box.Height, row.First.Style) { Turn = turn };
    }

    private static PdfRect Box(IntPtr page, PdfPageSize size, TextRow row, double from, double to)
    {
        var (dx, dy) = row.First.Direction;
        var height = row.Runs.Max(r => r.Height);
        (double X, double Y) At(double along, double across) => ToDisplay(page, size, along * dx - across * dy, along * dy + across * dx);
        var across = row.First.Across;
        (double X, double Y)[] corners =
        [
            At(from, across - 0.25 * height), At(to, across - 0.25 * height),
            At(from, across + 0.95 * height), At(to, across + 0.95 * height),
        ];
        var (left, top) = (corners.Min(c => c.X), corners.Min(c => c.Y));
        return new PdfRect(left, top, corners.Max(c => c.X) - left, corners.Max(c => c.Y) - top);
    }
}
