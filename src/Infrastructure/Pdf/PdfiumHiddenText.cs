using PdfTricc.Application.Common.Models;
using static PdfTricc.Infrastructure.Pdf.PdfiumNative;

namespace PdfTricc.Infrastructure.Pdf;

/// <summary>Lớp chữ không nhìn thấy nằm đúng trên chữ của ảnh scan, để tìm, chép và xuất chữ được. Mắt nhìn trang không đổi.</summary>
internal static class PdfiumHiddenText
{
    private const string Mark = "NPDF_Ocr2"; // đổi tên khi bộ đọc tốt lên hẳn, để trang cũ được đọc lại lúc tìm

    /// <summary>Lớp chữ ẩn trên trang do bộ đọc hiện nay ghi.</summary>
    public static bool IsThorough(IntPtr page) => Find(page).Exists(o => PdfiumMarks.HasMark(o.Object, Mark));

    /// <summary>Thay lớp chữ ẩn đang có bằng lớp mới; null nếu ghi lại trang sẽ làm hỏng trang.</summary>
    public static ChangeObjects? Replace(PageContext context, EmbeddedFonts fonts, IReadOnlyList<OcrLine> lines)
    {
        var old = Find(context.Page);
        var letters = PdfiumTrial.Letters(context.Page, old.Select(o => o.Object).ToHashSet());
        if (!context.IsSafe((_, target, _) => Find(target) is var same && same.Count == old.Count ? new ChangeObjects(target, same, [PdfiumItems.Speck()], []) : null,
            letters.SelectMany(l => Enumerable.Repeat(l.Key, l.Value))))
        {
            return null;
        }

        // Chữ thật nằm trên ảnh (số trang vừa đặt, chữ gõ đè) đã tìm được rồi, không ghi thêm lần nữa.
        var visible = PdfiumPageText.Lines(context.Page, context.Size, PdfiumPageText.Rows(context.Page));
        var toPage = PdfiumItems.DisplayMatrix(context.Page, context.Size).Invert();
        var font = fonts.Get(SystemFont.Hollow);
        var tilt = Tilt(lines);
        var added = new List<IntPtr>();
        foreach (var line in lines)
        {
            var words = line.Words.Where(w => !visible.Exists(v => v.Contains(w.Bounds.X + w.Bounds.Width / 2, w.Bounds.Y + w.Bounds.Height / 2))).ToList();
            for (var i = 0; i < words.Count; i++)
            {
                added.Add(Build(context.Document, font, line, words[i], tilt, isLast: i == words.Count - 1, toPage));
            }
        }

        if (added.Count > 0)
        {
            FPDFPageObj_AddMark(added[0], Mark);
        }

        return new ChangeObjects(context.Page, old, added, []);
    }

    private static List<(IntPtr Object, int Index)> Find(IntPtr page) =>
        [.. Enumerable.Range(0, FPDFPage_CountObjects(page)).Select(i => (Object: FPDFPage_GetObject(page, i), i))
            .Where(o => FPDFPageObj_GetType(o.Object) == ObjectText && FPDFTextObj_GetTextRenderMode(o.Object) == RenderInvisible)];

    /// <summary>Độ nghiêng chung của trang. Lấy từng dòng thì dòng ngắn bị sai nhiều.</summary>
    private static double Tilt(IReadOnlyList<OcrLine> lines)
    {
        var tilts = lines.Select(l => (From: Upright(l.From, l.Turn), To: Upright(l.To, l.Turn))).Where(l => l.To.X - l.From.X > 100)
            .Select(l => (l.To.Y - l.From.Y) / (l.To.X - l.From.X)).Order().ToList();
        return tilts.Count == 0 ? 0 : Math.Atan(tilts[tilts.Count / 2]);
    }

    /// <summary>Xoay quanh gốc toạ độ cho dòng chữ đứng thẳng.</summary>
    private static (double X, double Y) Upright((double X, double Y) at, int turn) => turn switch
    {
        1 => (-at.Y, at.X),
        2 => (-at.X, -at.Y),
        3 => (at.Y, -at.X),
        _ => at,
    };

    private static PdfRect Upright(PdfRect box, int turn)
    {
        var (a, b) = (Upright((box.X, box.Y), turn), Upright((box.Right, box.Bottom), turn));
        return new PdfRect(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
    }

    /// <summary>Ngược lại với <see cref="Upright(PdfRect, int)"/>.</summary>
    private static Matrix TurnBack(int turn) => turn switch
    {
        1 => new(0, -1, 1, 0, 0, 0),
        2 => new(-1, 0, 0, -1, 0, 0),
        3 => new(0, 1, -1, 0, 0, 0),
        _ => new(1, 0, 0, 1, 0, 0),
    };

    private static IntPtr Build(IntPtr document, IntPtr font, OcrLine line, OcrWord word, double tilt, bool isLast, Matrix toPage)
    {
        var (whole, part, from, to) = (Upright(line.Bounds, line.Turn), Upright(word.Bounds, line.Turn), Upright(line.From, line.Turn), Upright(line.To, line.Turn));

        // Phông không có ký tự nào đó thì PDFium lặng lẽ bỏ: thay bằng dấu hỏi để còn thấy chỗ thiếu.
        var text = string.Concat(word.Text.Select(c => SystemFont.Hollow.Has(c) ? c : '?'));
        var size = Math.Max(1, whole.Height * 0.95 - Math.Abs(Math.Tan(tilt)) * whole.Width);
        var natural = text.Sum(c => FPDFFont_GetGlyphWidth(font, c, 1000, out var w) != 0 ? w / 1000.0 : 0) * size;
        var stretch = part.Width / Math.Max(0.1, natural);
        var middle = (X: (from.X + to.X) / 2, Y: (from.Y + to.Y) / 2);
        var (x, y) = (part.X, middle.Y + (part.X - middle.X) * Math.Tan(tilt));
        var obj = FPDFPageObj_CreateTextObj(document, font, (float)size);
        if (obj == IntPtr.Zero || FPDFText_SetText(obj, isLast ? text : text + ' ') == 0)
        {
            throw new InvalidOperationException("PDFium không tạo được chữ ẩn.");
        }

        var (cos, sin) = (Math.Cos(tilt), Math.Sin(tilt));
        var matrix = new Matrix((float)(cos * stretch), (float)(sin * stretch), (float)sin, (float)-cos, (float)x, (float)y).Then(TurnBack(line.Turn)).Then(toPage);
        FPDFPageObj_SetMatrix(obj, ref matrix);
        FPDFTextObj_SetTextRenderMode(obj, RenderInvisible);
        return obj;
    }
}
