using static PdfTricc.Infrastructure.Pdf.PdfiumNative;

namespace PdfTricc.Infrastructure.Pdf;

/// <summary>
/// PDFium bỏ mất khoảng cách chữ và từ (Tc, Tw: hay dùng để căn đều hai bên) khi ghi lại nội dung trang, làm mọi dòng
/// căn đều bị co lại. Cách tránh: tách trước các cụm đó thành cụm nhỏ, mỗi cụm đặt đúng vị trí cũ nên nhìn không khác.
/// </summary>
internal static class PdfiumSpacing
{
    private const double Tolerance = 0.03; // điểm

    /// <summary>Ghi thử trên bản sao để biết cụm chữ thứ mấy trên trang bị co.</summary>
    public static HashSet<int> FindLossy(IntPtr document, int physicalPage)
    {
        var copy = FPDF_CreateNewDocument();
        var page = IntPtr.Zero;
        try
        {
            if (FPDF_ImportPagesByIndex(copy, document, [physicalPage], 1, 0) == 0 || (page = FPDF_LoadPage(copy, 0)) == IntPtr.Zero)
            {
                return [];
            }

            var before = Origins(page);
            foreach (var (obj, _) in before)
            {
                FPDFPageObj_GetMatrix(obj, out var matrix);
                FPDFPageObj_SetMatrix(obj, ref matrix); // đánh dấu đã đổi để PDFium ghi lại
            }

            FPDFPage_GenerateContent(page);
            FPDF_ClosePage(page);
            page = FPDF_LoadPage(copy, 0);
            var after = Origins(page);
            return before.Count != after.Count
                ? []
                : [.. Enumerable.Range(0, before.Count).Where(i => before[i].Chars.Count != after[i].Chars.Count
                    || before[i].Chars.Zip(after[i].Chars).Any(p => Math.Abs(p.First.X - p.Second.X) + Math.Abs(p.First.Y - p.Second.Y) > Tolerance))];
        }
        finally
        {
            if (page != IntPtr.Zero)
            {
                FPDF_ClosePage(page);
            }

            FPDF_CloseDocument(copy);
        }
    }

    public static void Split(IntPtr document, IntPtr page, HashSet<int> lossy)
    {
        var texts = Origins(page);
        foreach (var i in lossy.Where(i => i < texts.Count).OrderDescending())
        {
            var (obj, chars) = texts[i];
            var pieces = Recreate(document, obj, chars);
            if (pieces.Count == 0)
            {
                continue;
            }

            var index = Enumerable.Range(0, FPDFPage_CountObjects(page)).First(n => FPDFPage_GetObject(page, n) == obj);
            FPDFPage_RemoveObject(page, obj);
            FPDFPageObj_Destroy(obj);
            for (var n = 0; n < pieces.Count; n++)
            {
                FPDFPage_InsertObjectAtIndex(page, pieces[n], (nuint)(index + n));
            }
        }
    }

    /// <summary>Tạo các cụm chữ mới nhìn giống hệt <paramref name="obj"/>, mỗi cụm đặt đúng chỗ của nó. Người gọi giữ các cụm này.</summary>
    public static List<IntPtr> Recreate(IntPtr document, IntPtr obj, List<(uint Unicode, double X, double Y)> chars)
    {
        var pieces = new List<IntPtr>();
        var font = FPDFTextObj_GetFont(obj);
        FPDFTextObj_GetFontSize(obj, out var size);
        FPDFPageObj_GetMatrix(obj, out var matrix);
        var stretch = Math.Sqrt(matrix.A * matrix.A + matrix.B * matrix.B);
        if (stretch == 0)
        {
            return pieces;
        }

        for (var from = 0; from < chars.Count;)
        {
            var to = from;
            var (x, y) = (chars[from].X, chars[from].Y);
            do
            {
                FPDFFont_GetGlyphWidth(font, chars[to].Unicode, size, out var width);
                x += width * matrix.A;
                y += width * matrix.B;
                to++;
            }
            while (to < chars.Count && Math.Abs(chars[to].X - x) + Math.Abs(chars[to].Y - y) < Tolerance);

            var text = string.Concat(chars[from..to].Select(c => char.ConvertFromUtf32((int)c.Unicode)));
            var piece = FPDFPageObj_CreateTextObj(document, font, size);
            FPDFText_SetText(piece, text);
            var placed = matrix with { E = (float)chars[from].X, F = (float)chars[from].Y };
            FPDFPageObj_SetMatrix(piece, ref placed);
            CopyLook(obj, piece);
            pieces.Add(piece);
            from = to;
        }

        return pieces;
    }

    public static void CopyLook(IntPtr from, IntPtr to)
    {
        if (FPDFPageObj_GetFillColor(from, out var r, out var g, out var b, out var a) != 0)
        {
            FPDFPageObj_SetFillColor(to, r, g, b, a);
        }

        if (FPDFPageObj_GetStrokeColor(from, out r, out g, out b, out a) != 0)
        {
            FPDFPageObj_SetStrokeColor(to, r, g, b, a);
        }

        if (FPDFPageObj_GetStrokeWidth(from, out var width) != 0)
        {
            FPDFPageObj_SetStrokeWidth(to, width);
        }

        FPDFTextObj_SetTextRenderMode(to, FPDFTextObj_GetTextRenderMode(from));
    }

    /// <summary>Các cụm chữ có ký tự đọc được, theo thứ tự trên trang, cùng vị trí từng ký tự.</summary>
    public static List<(IntPtr Object, List<(uint Unicode, double X, double Y)> Chars)> Origins(IntPtr page)
    {
        var chars = new Dictionary<IntPtr, List<(uint, double, double)>>();
        var text = FPDFText_LoadPage(page);
        for (var i = 0; i < FPDFText_CountChars(text); i++)
        {
            var unicode = FPDFText_GetUnicode(text, i);
            if (FPDFText_IsGenerated(text, i) == 1 || unicode is < 32 or > 0x10FFFF or (>= 0xD800 and < 0xE000))
            {
                continue;
            }

            var obj = FPDFText_GetTextObject(text, i);
            FPDFText_GetCharOrigin(text, i, out var x, out var y);
            if (!chars.TryGetValue(obj, out var list))
            {
                chars[obj] = list = [];
            }

            list.Add((unicode, x, y));
        }

        FPDFText_ClosePage(text);
        return [.. Enumerable.Range(0, FPDFPage_CountObjects(page)).Select(i => FPDFPage_GetObject(page, i)).Where(chars.ContainsKey).Select(o => (o, chars[o]))];
    }
}
