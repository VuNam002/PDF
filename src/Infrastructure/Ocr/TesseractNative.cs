using System.Runtime.InteropServices;

namespace PdfTricc.Infrastructure.Ocr;

/// <summary>Các hàm C của Tesseract 5 (capi.h).</summary>
internal static class TesseractNative
{
    private const string Dll = "tesseract55";

    public const int NeuralNetOnly = 1;
    public const int SegmentAuto = 3;
    public const int SegmentBlock = 6;
    public const int SegmentSparse = 11;
    public const int LevelLine = 2;
    public const int LevelWord = 3;

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern IntPtr TessBaseAPICreate();
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void TessBaseAPIDelete(IntPtr api);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern int TessBaseAPIInit5(IntPtr api, byte[] data, int size, [MarshalAs(UnmanagedType.LPStr)] string language, int mode,
        IntPtr configs, int configCount, IntPtr names, IntPtr values, nuint valueCount, int onlyNonDebug);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void TessBaseAPISetPageSegMode(IntPtr api, int mode);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void TessBaseAPISetImage(IntPtr api, byte[] pixels, int width, int height, int bytesPerPixel, int stride);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void TessBaseAPISetSourceResolution(IntPtr api, int dpi);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int TessBaseAPIRecognize(IntPtr api, IntPtr monitor);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void TessBaseAPIClear(IntPtr api);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern IntPtr TessBaseAPIGetIterator(IntPtr api);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void TessResultIteratorDelete(IntPtr iterator);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern IntPtr TessResultIteratorGetPageIterator(IntPtr iterator);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int TessResultIteratorNext(IntPtr iterator, int level);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern IntPtr TessResultIteratorGetUTF8Text(IntPtr iterator, int level);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern float TessResultIteratorConfidence(IntPtr iterator, int level);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int TessPageIteratorIsAtBeginningOf(IntPtr iterator, int level);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int TessPageIteratorBoundingBox(IntPtr iterator, int level, out int left, out int top, out int right, out int bottom);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern int TessPageIteratorBaseline(IntPtr iterator, int level, out int x1, out int y1, out int x2, out int y2);
    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] public static extern void TessDeleteText(IntPtr text);
}
