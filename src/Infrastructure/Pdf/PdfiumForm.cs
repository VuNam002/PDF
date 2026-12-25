using System.Runtime.InteropServices;
using static PdfTricc.Infrastructure.Pdf.PdfiumNative;

namespace PdfTricc.Infrastructure.Pdf;

/// <summary>
/// Lớp biểu mẫu của PDFium. FPDF_RenderPageBitmap không vẽ ô biểu mẫu và khung chữ ký số, phải vẽ thêm qua lớp này.
/// Chỉ để hiển thị: không cho nhập, không chạy JavaScript trong file.
/// </summary>
internal sealed class PdfiumForm
{
    // FPDF_FORMFILLINFO: số phiên bản rồi tới các con trỏ hàm, để 0 hết vì không cần tương tác. Cấp dư để đủ cho mọi phiên bản.
    private const int InfoSize = 1024;

    private readonly IntPtr _form;
    private readonly IntPtr _info;

    private PdfiumForm(IntPtr form, IntPtr info)
    {
        _form = form;
        _info = info;
    }

    /// <summary>null khi file không có biểu mẫu.</summary>
    public static unsafe PdfiumForm? Load(IntPtr document)
    {
        if (FPDF_GetFormType(document) == 0)
        {
            return null;
        }

        var info = (IntPtr)NativeMemory.AllocZeroed(InfoSize);
        foreach (var version in new[] { 2, 1 })
        {
            Marshal.WriteInt32(info, version);
            var form = FPDFDOC_InitFormFillEnvironment(document, info);
            if (form != IntPtr.Zero)
            {
                FPDF_SetFormFieldHighlightAlpha(form, 0);
                return new PdfiumForm(form, info);
            }
        }

        NativeMemory.Free((void*)info);
        return null;
    }

    public void PageLoaded(IntPtr page) => FORM_OnAfterLoadPage(page, _form);

    public void PageClosing(IntPtr page) => FORM_OnBeforeClosePage(page, _form);

    public void Draw(IntPtr bitmap, IntPtr page, int width, int height, int left = 0, int top = 0) =>
        FPDF_FFLDraw(_form, bitmap, page, left, top, width, height, 0, RenderAnnotations);

    /// <summary>Phải gọi trước khi đóng file.</summary>
    public unsafe void Close()
    {
        FPDFDOC_ExitFormFillEnvironment(_form);
        NativeMemory.Free((void*)_info);
    }
}
