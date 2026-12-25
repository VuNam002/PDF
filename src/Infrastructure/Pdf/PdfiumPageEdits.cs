using System.Runtime.InteropServices;
using static PdfTricc.Infrastructure.Pdf.PdfiumNative;

namespace PdfTricc.Infrastructure.Pdf;

/// <summary>Xoá hoặc đổi chỗ trang: chỉ đổi danh sách thứ tự, trang bị xoá vẫn nằm trong bộ nhớ nên hoàn tác lại nguyên vẹn.</summary>
internal sealed class ReorderPages(Action<int[]> setOrder, int[] before, int[] after) : PdfiumEdit
{
    public override void Apply(IntPtr document) => setOrder(after);

    public override void Revert(IntPtr document) => setOrder(before);
}

/// <summary>Xoay thêm một số lần 90° theo chiều kim đồng hồ.</summary>
internal sealed class RotatePages(int[] physicalPages, int quarterTurns, Func<int, IntPtr> openPage, Action<int, IntPtr> closePage) : PdfiumEdit
{
    public override void Apply(IntPtr document) => Turn(quarterTurns);

    public override void Revert(IntPtr document) => Turn(-quarterTurns);

    private void Turn(int quarters)
    {
        var pages = new List<(int Index, IntPtr Page)>();
        try
        {
            // Mở được hết mới xoay, để lỗi giữa chừng không làm xoay dở dang.
            foreach (var index in physicalPages)
            {
                var page = openPage(index);
                pages.Add(page != IntPtr.Zero ? (index, page) : throw new InvalidOperationException("Trang bị hỏng, không xoay được."));
            }

            foreach (var (_, page) in pages)
            {
                FPDFPage_SetRotation(page, (FPDFPage_GetRotation(page) + quarters % 4 + 4) % 4);
            }
        }
        finally
        {
            foreach (var (index, page) in pages)
            {
                closePage(index, page);
            }
        }
    }
}

/// <summary>Ghép trang từ file khác: chép vào cuối file trong bộ nhớ một lần, còn vị trí hiện ra do danh sách thứ tự quyết định.</summary>
internal sealed class InsertPages(Action<int[]> setOrder, int[] before, int position, IntPtr source, int[] sourcePhysicalPages) : PdfiumEdit
{
    private int[]? _after;

    public override void Apply(IntPtr document)
    {
        _after ??= Import(document);
        setOrder(_after);
    }

    public override void Revert(IntPtr document) => setOrder(before);

    private int[] Import(IntPtr document)
    {
        foreach (var index in sourcePhysicalPages.Distinct())
        {
            FlattenFormFields(index);
        }

        var first = FPDF_GetPageCount(document);
        if (FPDF_ImportPagesByIndex(document, source, sourcePhysicalPages, (uint)sourcePhysicalPages.Length, first) == 0
            || FPDF_GetPageCount(document) != first + sourcePhysicalPages.Length)
        {
            throw new InvalidOperationException("Không lấy được trang từ file nguồn.");
        }

        return [.. before[..position], .. Enumerable.Range(first, sourcePhysicalPages.Length), .. before[position..]];
    }

    // Ô biểu mẫu và khung chữ ký số không đi theo trang khi chép, nên biến chúng thành nội dung thường.
    // Chỉ sửa bản trong bộ nhớ của file nguồn, file trên đĩa không đổi.
    private void FlattenFormFields(int index)
    {
        var page = FPDF_LoadPage(source, index);
        if (page == IntPtr.Zero)
        {
            throw new InvalidOperationException("Trang nguồn bị hỏng, không ghép được.");
        }

        var hasField = false;
        for (var i = 0; i < FPDFPage_GetAnnotCount(page) && !hasField; i++)
        {
            var annotation = FPDFPage_GetAnnot(page, i);
            hasField = annotation != IntPtr.Zero && FPDFAnnot_GetSubtype(annotation) == AnnotationWidget;
            FPDFPage_CloseAnnot(annotation);
        }

        if (hasField)
        {
            FPDFPage_Flatten(page, FlattenForDisplay);
        }

        FPDF_ClosePage(page);
    }
}
