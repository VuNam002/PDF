using PdfTricc.Application.Common.Models;
using static PdfTricc.Infrastructure.Pdf.PdfiumNative;

namespace PdfTricc.Infrastructure.Pdf;

/// <summary>Biến trang ảnh scan thành chữ thật nhìn thấy và sửa được: xoá ảnh, ghi chữ từ OCR bằng phông thường. Mất con dấu, chữ ký; bố cục gần đúng.</summary>
internal static class PdfiumVisibleText
{
    /// <summary>Phông chữ thật cho chữ hiện ra; có đủ chữ tiếng Việt.</summary>
    private static readonly SystemFont Serif = SystemFont.Get("Times New Roman", false, false);

    /// <summary>Xoá mọi ảnh và lớp chữ ẩn trên trang, thay bằng chữ nhìn thấy đọc từ ảnh; null nếu không có chữ nào.</summary>
    public static ChangeObjects? Replace(PageContext context, EmbeddedFonts fonts, IReadOnlyList<OcrLine> lines)
    {
        // Bỏ ảnh scan và lớp chữ ẩn cũ (nếu có); để lại chữ thật, chú thích, hình vẽ.
        var remove = Enumerable.Range(0, FPDFPage_CountObjects(context.Page))
            .Select(i => (Object: FPDFPage_GetObject(context.Page, i), Index: i))
            .Where(o => FPDFPageObj_GetType(o.Object) is var t
                && (t == ObjectImage || (t == ObjectText && FPDFTextObj_GetTextRenderMode(o.Object) == RenderInvisible)))
            .ToList();

        var toPage = PdfiumItems.DisplayMatrix(context.Page, context.Size).Invert();
        var font = fonts.Get(Serif);
        var tilt = Tilt(lines);
        var added = new List<IntPtr>();
        foreach (var line in lines)
        {
            for (var i = 0; i < line.Words.Count; i++)
            {
                added.Add(Build(context.Document, font, line, line.Words[i], tilt, isLast: i == line.Words.Count - 1, toPage));
            }
        }

        return added.Count == 0 ? null : new ChangeObjects(context.Page, [.. remove], added, []);
    }

    private static IntPtr Build(IntPtr document, IntPtr font, OcrLine line, OcrWord word, double tilt, bool isLast, Matrix toPage)
    {
        var (whole, part, from, to) = (Upright(line.Bounds, line.Turn), Upright(word.Bounds, line.Turn), Upright(line.From, line.Turn), Upright(line.To, line.Turn));

        // Phông thiếu ký tự nào thì thay bằng dấu hỏi để thấy chỗ cần sửa.
        var text = string.Concat(word.Text.Select(c => Serif.Has(c) ? c : '?'));
        var size = Math.Max(1, whole.Height * 0.95 - Math.Abs(Math.Tan(tilt)) * whole.Width);
        var natural = text.Sum(c => FPDFFont_GetGlyphWidth(font, c, 1000, out var w) != 0 ? w / 1000.0 : 0) * size;
        var stretch = part.Width / Math.Max(0.1, natural);
        var middle = (X: (from.X + to.X) / 2, Y: (from.Y + to.Y) / 2);
        var (x, y) = (part.X, middle.Y + (part.X - middle.X) * Math.Tan(tilt));
        var obj = FPDFPageObj_CreateTextObj(document, font, (float)size);
        if (obj == IntPtr.Zero || FPDFText_SetText(obj, isLast ? text : text + ' ') == 0)
        {
            throw new InvalidOperationException("PDFium không tạo được chữ.");
        }

        var (cos, sin) = (Math.Cos(tilt), Math.Sin(tilt));
        var matrix = new Matrix((float)(cos * stretch), (float)(sin * stretch), (float)sin, (float)-cos, (float)x, (float)y).Then(TurnBack(line.Turn)).Then(toPage);
        FPDFPageObj_SetMatrix(obj, ref matrix);
        FPDFPageObj_SetFillColor(obj, 0, 0, 0, 255);
        return obj;
    }

    /// <summary>Độ nghiêng chung của trang. Lấy từng dòng thì dòng ngắn bị sai nhiều.</summary>
    private static double Tilt(IReadOnlyList<OcrLine> lines)
    {
        var tilts = lines.Select(l => (From: Upright(l.From, l.Turn), To: Upright(l.To, l.Turn))).Where(l => l.To.X - l.From.X > 100)
            .Select(l => (l.To.Y - l.From.Y) / (l.To.X - l.From.X)).Order().ToList();
        return tilts.Count == 0 ? 0 : Math.Atan(tilts[tilts.Count / 2]);
    }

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

    private static Matrix TurnBack(int turn) => turn switch
    {
        1 => new(0, -1, 1, 0, 0, 0),
        2 => new(-1, 0, 0, -1, 0, 0),
        3 => new(0, 1, -1, 0, 0, 0),
        _ => new(1, 0, 0, 1, 0, 0),
    };
}
