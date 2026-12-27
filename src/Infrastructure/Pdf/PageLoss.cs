using PdfTricc.Application.Common.Models;
using static PdfTricc.Infrastructure.Pdf.PdfiumNative;

namespace PdfTricc.Infrastructure.Pdf;

/// <summary>
/// Những thứ trên một trang mà PDFium làm mất khi ghi lại nội dung, dù không ai sửa tới: khoảng cách chữ (<see cref="PdfiumSpacing"/>),
/// màu không phải RGB, hình nhúng thẳng trong nội dung (LaTeX qua dvips vẽ đường kẻ bằng hình 1×1). Cách tránh: trước khi sửa thì thay
/// bằng thứ nhìn giống hệt mà PDFium ghi được.
/// </summary>
/// <param name="Spacing">Cụm chữ thứ mấy trong các cụm đọc được.</param>
/// <param name="Images">Đối tượng thứ mấy trên trang.</param>
/// <param name="Colors">Đối tượng thứ mấy trên trang.</param>
internal sealed record PageLoss(HashSet<int> Spacing, HashSet<int> Images, HashSet<int> Colors)
{
    public static readonly PageLoss None = new([], [], []);

    private bool IsEmpty => Spacing.Count + Images.Count + Colors.Count == 0;

    /// <summary>Ghi thử trên bản sao để biết trang này mất những gì.</summary>
    public static PageLoss Find(IntPtr document, int physicalPage, PdfPageSize size)
    {
        var loss = None;
        PagePicture? picture = null;
        OnCopy(document, physicalPage, (copy, page) =>
        {
            picture = PagePicture.Take(page, size);
            var texts = PdfiumSpacing.Origins(page);
            var before = Look.Of(page);
            foreach (var look in before)
            {
                FPDFPageObj_GetMatrix(look.Object, out var matrix);
                FPDFPageObj_SetMatrix(look.Object, ref matrix); // đánh dấu đã đổi để PDFium ghi lại
            }

            FPDFPage_GenerateContent(page);
            FPDF_ClosePage(page);
            page = FPDF_LoadPage(copy, 0);
            if (page != IntPtr.Zero)
            {
                var (images, colors) = Compare(before, Look.Of(page));
                loss = new PageLoss(PdfiumSpacing.FindLossy(texts, PdfiumSpacing.Origins(page)), images, colors);
            }

            return page;
        });

        // Thay xong mà nhìn khác trước (màu chuyển sắc, hình lạ) thì thôi, không được làm trang đang xem đổi hình.
        PageLoss[] choices = [loss, loss with { Images = [] }, loss with { Images = [], Colors = [] }];
        return choices.Distinct().FirstOrDefault(c => c.IsEmpty || c.KeepsLook(document, physicalPage, size, picture!)) ?? None;
    }

    /// <summary>Thay trên một trang còn nguyên như trong file. Nhìn trang không đổi.</summary>
    public void Prevent(IntPtr document, IntPtr page)
    {
        var objects = Enumerable.Range(0, FPDFPage_CountObjects(page)).Select(i => FPDFPage_GetObject(page, i)).ToArray();
        foreach (var obj in Colors.Where(i => i < objects.Length).Select(i => objects[i]))
        {
            if (FPDFPageObj_GetFillColor(obj, out var r, out var g, out var b, out var a) != 0)
            {
                FPDFPageObj_SetFillColor(obj, r, g, b, a);
            }

            if (FPDFPageObj_GetStrokeColor(obj, out r, out g, out b, out a) != 0)
            {
                FPDFPageObj_SetStrokeColor(obj, r, g, b, a);
            }
        }

        foreach (var i in Images.Where(i => i < objects.Length))
        {
            FPDFPageObj_GetMatrix(objects[i], out var place);
            if (FPDFPageObj_GetFillColor(objects[i], out var r, out var g, out var b, out var a) == 0)
            {
                (r, g, b, a) = (0, 0, 0, 255);
            }

            var box = FPDFPageObj_CreateNewRect(0, 0, 1, 1);
            FPDFPath_SetDrawMode(box, 1, 0);
            FPDFPageObj_SetFillColor(box, r, g, b, a);
            FPDFPageObj_SetMatrix(box, ref place);
            FPDFPage_RemoveObject(page, objects[i]);
            FPDFPageObj_Destroy(objects[i]);
            FPDFPage_InsertObjectAtIndex(page, box, (nuint)i);
        }

        PdfiumSpacing.Split(document, page, Spacing);
    }

    private bool KeepsLook(IntPtr document, int physicalPage, PdfPageSize size, PagePicture picture)
    {
        var same = false;
        OnCopy(document, physicalPage, (copy, page) =>
        {
            Prevent(copy, page);
            same = picture.SameAs(PagePicture.Take(page, size));
            return page;
        });
        return same;
    }

    private static void OnCopy(IntPtr document, int physicalPage, Func<IntPtr, IntPtr, IntPtr> use)
    {
        var copy = FPDF_CreateNewDocument();
        var page = IntPtr.Zero;
        try
        {
            if (FPDF_ImportPagesByIndex(copy, document, [physicalPage], 1, 0) != 0 && (page = FPDF_LoadPage(copy, 0)) != IntPtr.Zero)
            {
                page = use(copy, page);
            }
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

    // Ghi lại chỉ làm mất bớt đối tượng chứ không đổi thứ tự, nên dò từ đầu tới cuối trong từng loại là khớp được.
    private static (HashSet<int> Images, HashSet<int> Colors) Compare(List<Look> before, List<Look> after)
    {
        var (images, colors) = (new HashSet<int>(), new HashSet<int>());
        foreach (var kind in before.GroupBy(l => l.Type))
        {
            var left = new Queue<Look>(after.Where(l => l.Type == kind.Key));
            foreach (var look in kind)
            {
                if (left.TryPeek(out var next) && next.IsAt(look))
                {
                    left.Dequeue();
                    if (kind.Key is ObjectText or ObjectPath && (next.Fill != look.Fill || next.Stroke != look.Stroke))
                    {
                        colors.Add(look.Index);
                    }
                }
                else if (look.IsDot)
                {
                    images.Add(look.Index);
                }
            }
        }

        return (images, colors);
    }

    private sealed record Look(IntPtr Object, int Index, int Type, RectF Box, (uint, uint, uint, uint) Fill, (uint, uint, uint, uint) Stroke, bool IsDot)
    {
        public static List<Look> Of(IntPtr page) => [.. Enumerable.Range(0, FPDFPage_CountObjects(page)).Select(i =>
        {
            var obj = FPDFPage_GetObject(page, i);
            var type = FPDFPageObj_GetType(obj);
            FPDFPageObj_GetBounds(obj, out var left, out var bottom, out var right, out var top);
            FPDFPageObj_GetFillColor(obj, out var r, out var g, out var b, out var a);
            FPDFPageObj_GetStrokeColor(obj, out var r2, out var g2, out var b2, out var a2);
            var dot = type == ObjectImage && FPDFImageObj_GetImagePixelSize(obj, out var width, out var height) != 0 && width == 1 && height == 1;
            return new Look(obj, i, type, new RectF(left, top, right, bottom), (r, g, b, a), (r2, g2, b2, a2), dot);
        })];

        public bool IsAt(Look other) => Math.Abs(Box.Left - other.Box.Left) + Math.Abs(Box.Bottom - other.Box.Bottom) < 0.2
            && (Type == ObjectText || Math.Abs(Box.Right - other.Box.Right) + Math.Abs(Box.Top - other.Box.Top) < 0.2);
    }
}
