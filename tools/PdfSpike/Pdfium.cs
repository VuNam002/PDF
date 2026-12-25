using System.Runtime.InteropServices;

namespace PdfTricc.Spike;

/// <summary>Các hàm PDFium cần cho bước thử (C API, xem fpdfview.h, fpdf_edit.h, fpdf_text.h, fpdf_save.h).</summary>
internal static class Pdfium
{
    private const string Dll = "pdfium";

    public const int ObjectText = 1;
    public const int FontTrueType = 2;

    [StructLayout(LayoutKind.Sequential)]
    public struct Matrix { public float A, B, C, D, E, F; }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate int WriteBlock(IntPtr self, IntPtr data, uint size);

    [StructLayout(LayoutKind.Sequential)]
    public struct FileWrite { public int Version; public WriteBlock Write; }

    [DllImport(Dll)] public static extern void FPDF_InitLibrary();
    [DllImport(Dll)] public static extern void FPDF_DestroyLibrary();
    [DllImport(Dll)] public static extern uint FPDF_GetLastError();
    [DllImport(Dll)] public static extern IntPtr FPDF_LoadDocument([MarshalAs(UnmanagedType.LPUTF8Str)] string path, [MarshalAs(UnmanagedType.LPUTF8Str)] string? password);
    [DllImport(Dll)] public static extern void FPDF_CloseDocument(IntPtr doc);
    [DllImport(Dll)] public static extern int FPDF_GetPageCount(IntPtr doc);
    [DllImport(Dll)] public static extern IntPtr FPDF_LoadPage(IntPtr doc, int index);
    [DllImport(Dll)] public static extern void FPDF_ClosePage(IntPtr page);
    [DllImport(Dll)] public static extern int FPDF_SaveAsCopy(IntPtr doc, ref FileWrite writer, uint flags);

    [DllImport(Dll)] public static extern IntPtr FPDFText_LoadPage(IntPtr page);
    [DllImport(Dll)] public static extern void FPDFText_ClosePage(IntPtr textPage);
    [DllImport(Dll)] public static extern int FPDFPage_CountObjects(IntPtr page);
    [DllImport(Dll)] public static extern IntPtr FPDFPage_GetObject(IntPtr page, int index);
    [DllImport(Dll)] public static extern int FPDFPage_InsertObjectAtIndex(IntPtr page, IntPtr obj, nuint index);
    [DllImport(Dll)] public static extern int FPDFPage_RemoveObject(IntPtr page, IntPtr obj);
    [DllImport(Dll)] public static extern int FPDFPage_GenerateContent(IntPtr page);

    [DllImport(Dll)] public static extern int FPDFPageObj_GetType(IntPtr obj);
    [DllImport(Dll)] public static extern void FPDFPageObj_Destroy(IntPtr obj);
    [DllImport(Dll)] public static extern int FPDFPageObj_GetMatrix(IntPtr obj, out Matrix matrix);
    [DllImport(Dll)] public static extern int FPDFPageObj_SetMatrix(IntPtr obj, ref Matrix matrix);
    [DllImport(Dll)] public static extern int FPDFPageObj_GetBounds(IntPtr obj, out float left, out float bottom, out float right, out float top);
    [DllImport(Dll)] public static extern int FPDFPageObj_GetFillColor(IntPtr obj, out uint r, out uint g, out uint b, out uint a);
    [DllImport(Dll)] public static extern int FPDFPageObj_SetFillColor(IntPtr obj, uint r, uint g, uint b, uint a);
    [DllImport(Dll)] public static extern IntPtr FPDFPageObj_CreateTextObj(IntPtr doc, IntPtr font, float size);

    [DllImport(Dll)] public static extern uint FPDFTextObj_GetText(IntPtr obj, IntPtr textPage, [Out] byte[]? buffer, uint length);
    [DllImport(Dll)] public static extern int FPDFTextObj_GetFontSize(IntPtr obj, out float size);
    [DllImport(Dll)] public static extern IntPtr FPDFTextObj_GetFont(IntPtr obj);
    [DllImport(Dll)] public static extern nuint FPDFFont_GetBaseFontName(IntPtr font, [Out] byte[]? buffer, nuint length);
    [DllImport(Dll)] public static extern int FPDFText_SetText(IntPtr obj, [MarshalAs(UnmanagedType.LPWStr)] string text);
    [DllImport(Dll)] public static extern IntPtr FPDFText_LoadFont(IntPtr doc, byte[] data, uint size, int fontType, int cid);
    [DllImport(Dll)] public static extern void FPDFFont_Close(IntPtr font);

    public static string TextOf(IntPtr obj, IntPtr textPage)
    {
        var bytes = FPDFTextObj_GetText(obj, textPage, null, 0);
        if (bytes <= 2) return string.Empty;
        var buffer = new byte[bytes];
        FPDFTextObj_GetText(obj, textPage, buffer, bytes);
        return System.Text.Encoding.Unicode.GetString(buffer, 0, (int)bytes - 2);
    }

    public static string FontNameOf(IntPtr font)
    {
        var length = FPDFFont_GetBaseFontName(font, null, 0);
        if (length <= 1) return string.Empty;
        var buffer = new byte[length];
        FPDFFont_GetBaseFontName(font, buffer, length);
        return System.Text.Encoding.UTF8.GetString(buffer, 0, (int)length - 1);
    }
}
