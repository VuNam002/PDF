using PdfTricc.Application.Common.Models;
using static PdfTricc.Infrastructure.Pdf.PdfiumNative;

namespace PdfTricc.Infrastructure.Pdf;

/// <summary>
/// PDFium ghi lại nội dung cả trang khi sửa và có thể làm mất thứ nó không hiểu. Chạy thử trên một bản sao rồi so ảnh:
/// ngoài vùng đang sửa mà có gì khác, hoặc chữ đọc lại không đúng, thì không sửa.
/// </summary>
internal static class PdfiumTrial
{
    /// <param name="create">Tạo thao tác sửa cho bản sao; null là không làm được.</param>
    /// <param name="removed">Chữ sẽ mất đi.</param>
    /// <param name="added">Chữ sẽ có thêm.</param>
    public static bool Run(IntPtr document, int physicalPage, PdfPageSize size, PageLoss loss, Func<IntPtr, IntPtr, EmbeddedFonts, ChangeObjects?> create, IEnumerable<char> removed, IEnumerable<char> added)
    {
        var copy = FPDF_CreateNewDocument();
        var copyFonts = new EmbeddedFonts(copy);
        var target = IntPtr.Zero;
        ChangeObjects? edit = null;
        try
        {
            if (FPDF_ImportPagesByIndex(copy, document, [physicalPage], 1, 0) == 0 || (target = FPDF_LoadPage(copy, 0)) == IntPtr.Zero)
            {
                return false;
            }

            var before = PagePicture.Take(target, size);
            var letters = Letters(target);
            loss.Prevent(copy, target);
            edit = create(copy, target, copyFonts);
            if (edit is null)
            {
                return false;
            }

            before.Mask(target, edit.Touched);
            edit.Apply(copy);
            before.Mask(target, edit.Touched);
            edit.Dispose();
            edit = null;
            FPDF_ClosePage(target);
            target = FPDF_LoadPage(copy, 0); // đọc lại từ nội dung vừa ghi

            foreach (var c in removed)
            {
                Count(letters, c, -1);
            }

            foreach (var c in added)
            {
                Count(letters, c, 1);
            }

            var after = Letters(target);
            return letters.Where(p => p.Value != 0).OrderBy(p => p.Key).SequenceEqual(after.OrderBy(p => p.Key)) && before.SameAs(PagePicture.Take(target, size));
        }
        catch (TextRejectedException)
        {
            return false;
        }
        finally
        {
            edit?.Dispose();
            if (target != IntPtr.Zero)
            {
                FPDF_ClosePage(target);
            }

            copyFonts.Close();
            FPDF_CloseDocument(copy);
        }
    }

    /// <summary>Tìm trên bản sao các đối tượng ứng với <paramref name="objects"/> của trang thật; null nếu có cái không tìm được.</summary>
    public static List<IntPtr>? Match(IntPtr page, IntPtr copy, IEnumerable<IntPtr> objects)
    {
        var index = Enumerable.Range(0, FPDFPage_CountObjects(page)).ToDictionary(i => FPDFPage_GetObject(page, i));
        var candidates = Enumerable.Range(0, FPDFPage_CountObjects(copy)).Select(i => (Index: i, Object: FPDFPage_GetObject(copy, i))).ToList();
        var result = new List<IntPtr>();
        foreach (var obj in objects)
        {
            var type = FPDFPageObj_GetType(obj);
            FPDFPageObj_GetBounds(obj, out var left, out var bottom, out var right, out var top);
            double Apart(IntPtr other) => FPDFPageObj_GetBounds(other, out var l, out var b, out var r, out var t) == 0
                ? double.MaxValue : Math.Abs(l - left) + Math.Abs(b - bottom) + Math.Abs(r - right) + Math.Abs(t - top);

            // Hình vừa vẽ và hình đọc lại từ file có khung lệch nhau cỡ một nét.
            var reach = type == ObjectPath ? 4 : 0.2;
            var found = candidates.Where(c => FPDFPageObj_GetType(c.Object) == type).Select(c => (c.Index, c.Object, Apart: Apart(c.Object)))
                .Where(c => c.Apart < reach).OrderBy(c => c.Apart < 0.2 ? 0 : c.Apart).ThenBy(c => Math.Abs(c.Index - index[obj])).FirstOrDefault();
            if (found.Object == IntPtr.Zero)
            {
                return null;
            }

            candidates.Remove((found.Index, found.Object));
            result.Add(found.Object);
        }

        return result;
    }

    /// <summary>Đối tượng của trang thật ứng với đối tượng nào trên bản sao, theo thứ tự trên trang; null nếu hai bên không khớp.</summary>
    public static Dictionary<IntPtr, IntPtr>? Twins(IntPtr page, IntPtr copy)
    {
        var count = FPDFPage_CountObjects(page);
        if (FPDFPage_CountObjects(copy) != count)
        {
            return null;
        }

        var twins = new Dictionary<IntPtr, IntPtr>(count);
        for (var i = 0; i < count; i++)
        {
            var (a, b) = (FPDFPage_GetObject(page, i), FPDFPage_GetObject(copy, i));
            var known = (FPDFPageObj_GetBounds(a, out var l1, out var b1, out var r1, out var t1) != 0) & (FPDFPageObj_GetBounds(b, out var l2, out var b2, out var r2, out var t2) != 0);
            if (FPDFPageObj_GetType(a) != FPDFPageObj_GetType(b) || (known && Math.Abs(l1 - l2) + Math.Abs(b1 - b2) + Math.Abs(r1 - r2) + Math.Abs(t1 - t2) > 4))
            {
                return null;
            }

            twins[a] = b;
        }

        return twins;
    }

    public static Dictionary<char, int> Letters(IntPtr from, IReadOnlySet<IntPtr>? only = null)
    {
        var letters = new Dictionary<char, int>();
        foreach (var (obj, c) in PdfiumPageText.Characters(from))
        {
            if (only is null || only.Contains(obj))
            {
                Count(letters, c, 1);
            }
        }

        return letters;
    }

    private static void Count(Dictionary<char, int> letters, char c, int by)
    {
        c = c switch { '\u00AD' => '-', '\u037E' => ';', _ => c }; // nhiều phông dùng chung một hình cho hai ký tự này
        if (!char.IsWhiteSpace(c) || c is < ' ' and not ('\t' or '\r' or '\n')) // .NET coi 0x1C..0x1F là khoảng trắng, ở đây là hình chữ thật
        {
            letters[c] = letters.GetValueOrDefault(c) + by;
        }
    }
}
