using System.Runtime.InteropServices;

namespace PdfTricc.Infrastructure.Pdf;

/// <summary>Các hàm C của PDFium đang dùng (fpdfview.h, fpdf_signature.h). PDFium không an toàn đa luồng: chỉ gọi khi giữ <see cref="PdfiumEngine.Gate"/>.</summary>
internal static class PdfiumNative
{
    private const string Dll = "pdfium";

    public const uint ErrorPassword = 4;
    public const uint ErrorSecurity = 5;

    public const uint PermissionModify = 1 << 3;
    public const uint PermissionCopy = 1 << 4;

    public const int BitmapBgrx = 3;
    public const int RenderAnnotations = 0x01;

    [StructLayout(LayoutKind.Sequential)]
    public struct SizeF
    {
        public float Width;
        public float Height;
    }

    [DllImport(Dll)] public static extern void FPDF_InitLibrary();
    [DllImport(Dll)] public static extern uint FPDF_GetLastError();
    [DllImport(Dll)] public static extern IntPtr FPDF_LoadMemDocument64(IntPtr data, nuint size, [MarshalAs(UnmanagedType.LPUTF8Str)] string? password);
    [DllImport(Dll)] public static extern void FPDF_CloseDocument(IntPtr document);
    [DllImport(Dll)] public static extern uint FPDF_GetDocPermissions(IntPtr document);
    [DllImport(Dll)] public static extern int FPDF_GetSecurityHandlerRevision(IntPtr document); // -1 là không mã hoá
    [DllImport(Dll)] public static extern int FPDF_GetPageCount(IntPtr document);
    [DllImport(Dll)] public static extern int FPDF_GetPageSizeByIndexF(IntPtr document, int index, out SizeF size);
    [DllImport(Dll)] public static extern IntPtr FPDF_LoadPage(IntPtr document, int index);
    [DllImport(Dll)] public static extern void FPDF_ClosePage(IntPtr page);
    [DllImport(Dll)] public static extern IntPtr FPDFBitmap_CreateEx(int width, int height, int format, IntPtr firstScan, int stride);
    [DllImport(Dll)] public static extern void FPDFBitmap_Destroy(IntPtr bitmap);
    [DllImport(Dll)] public static extern int FPDFBitmap_FillRect(IntPtr bitmap, int left, int top, int width, int height, uint color);
    [DllImport(Dll)] public static extern void FPDF_RenderPageBitmap(IntPtr bitmap, IntPtr page, int startX, int startY, int sizeX, int sizeY, int rotate, int flags);
    [DllImport(Dll)] public static extern int FPDF_GetSignatureCount(IntPtr document);
    [DllImport(Dll)] public static extern IntPtr FPDF_GetSignatureObject(IntPtr document, int index);
    [DllImport(Dll)] public static extern uint FPDFSignatureObj_GetContents(IntPtr signature, IntPtr buffer, uint length);

    // Trang (fpdf_edit.h, fpdf_ppo.h, fpdf_flatten.h, fpdf_annot.h)
    public const int AnnotationWidget = 20;
    public const int FlattenForDisplay = 0;

    [DllImport(Dll)] public static extern int FPDFPage_GetRotation(IntPtr page);
    [DllImport(Dll)] public static extern void FPDFPage_SetRotation(IntPtr page, int quarterTurns);
    [DllImport(Dll)] public static extern void FPDFPage_Delete(IntPtr document, int index);
    [DllImport(Dll)] public static extern int FPDF_MovePages(IntPtr document, int[] pages, uint length, int destination);
    [DllImport(Dll)] public static extern int FPDF_ImportPagesByIndex(IntPtr destination, IntPtr source, int[] pages, uint length, int index);
    [DllImport(Dll)] public static extern int FPDFPage_Flatten(IntPtr page, int flags);
    [DllImport(Dll)] public static extern int FPDFPage_GetAnnotCount(IntPtr page);
    [DllImport(Dll)] public static extern IntPtr FPDFPage_GetAnnot(IntPtr page, int index);
    [DllImport(Dll)] public static extern int FPDFAnnot_GetSubtype(IntPtr annotation);
    [DllImport(Dll)] public static extern void FPDFPage_CloseAnnot(IntPtr annotation);

    // Đọc và sửa chữ (fpdf_text.h, fpdf_edit.h)
    public const int ObjectText = 1;
    public const int ObjectImage = 3;
    public const int FontTrueType = 2;
    public const int FontFixedPitch = 1;
    public const int FontSerif = 2;
    public const int FontItalic = 1 << 6;
    public const int RenderInvisible = 3;

    [StructLayout(LayoutKind.Sequential)]
    public record struct Matrix(float A, float B, float C, float D, float E, float F)
    {
        /// <summary>Áp phép biến đổi này trước rồi tới <paramref name="next"/>.</summary>
        public readonly Matrix Then(Matrix next) => new(
            A * next.A + B * next.C, A * next.B + B * next.D,
            C * next.A + D * next.C, C * next.B + D * next.D,
            E * next.A + F * next.C + next.E, E * next.B + F * next.D + next.F);

        public readonly Matrix Invert()
        {
            var det = (double)A * D - (double)B * C;
            return new((float)(D / det), (float)(-B / det), (float)(-C / det), (float)(A / det),
                (float)(((double)C * F - (double)D * E) / det), (float)(((double)B * E - (double)A * F) / det));
        }

        public readonly (double X, double Y) Map(double x, double y) => (A * x + C * y + E, B * x + D * y + F);
    }

    public const int ObjectForm = 5;
    public const int BitmapBgra = 4;
    public const uint PermissionPrint = 1 << 2;
    public const uint AllPermissions = 0xF3C;

    [DllImport(Dll)] public static extern IntPtr FPDFPage_New(IntPtr document, int index, double width, double height);
    [DllImport(Dll)] public static extern void FPDFPageObj_TransformClipPath(IntPtr obj, double a, double b, double c, double d, double e, double f);
    [DllImport(Dll)] public static extern IntPtr FPDFPageObj_NewImageObj(IntPtr document);
    [DllImport(Dll)] public static extern int FPDFImageObj_SetBitmap(IntPtr pages, int count, IntPtr image, IntPtr bitmap);
    [DllImport(Dll)] public static extern IntPtr FPDFPageObj_CreateNewRect(float x, float y, float width, float height);
    [DllImport(Dll)] public static extern int FPDFPath_SetDrawMode(IntPtr path, int fillMode, int stroke);
    [DllImport(Dll)] public static extern IntPtr FPDF_NewXObjectFromPage(IntPtr target, IntPtr source, int sourcePage);
    [DllImport(Dll)] public static extern IntPtr FPDF_NewFormObjectFromXObject(IntPtr xobject);
    [DllImport(Dll)] public static extern void FPDF_CloseXObject(IntPtr xobject);
    [DllImport(Dll)] public static extern IntPtr FPDF_CreateNewDocument();
    [DllImport(Dll)] public static extern int FPDF_PageToDevice(IntPtr page, int startX, int startY, int sizeX, int sizeY, int rotate, double pageX, double pageY, out int x, out int y);
    [DllImport(Dll)] public static extern int FPDF_DeviceToPage(IntPtr page, int startX, int startY, int sizeX, int sizeY, int rotate, int x, int y, out double pageX, out double pageY);
    [DllImport(Dll)] public static extern IntPtr FPDFText_LoadPage(IntPtr page);
    [DllImport(Dll)] public static extern void FPDFText_ClosePage(IntPtr textPage);
    [DllImport(Dll)] public static extern int FPDFText_CountChars(IntPtr textPage);
    [DllImport(Dll)] public static extern uint FPDFText_GetUnicode(IntPtr textPage, int index);
    [DllImport(Dll)] public static extern int FPDFText_IsGenerated(IntPtr textPage, int index);
    [DllImport(Dll)] public static extern int FPDFText_GetCharOrigin(IntPtr textPage, int index, out double x, out double y);
    [DllImport(Dll)] public static extern IntPtr FPDFText_GetTextObject(IntPtr textPage, int index);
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
    [DllImport(Dll)] public static extern int FPDFPageObj_GetStrokeColor(IntPtr obj, out uint r, out uint g, out uint b, out uint a);
    [DllImport(Dll)] public static extern int FPDFPageObj_SetStrokeColor(IntPtr obj, uint r, uint g, uint b, uint a);
    [DllImport(Dll)] public static extern int FPDFPageObj_GetStrokeWidth(IntPtr obj, out float width);
    [DllImport(Dll)] public static extern int FPDFPageObj_SetStrokeWidth(IntPtr obj, float width);
    [DllImport(Dll)] public static extern IntPtr FPDFPageObj_CreateTextObj(IntPtr document, IntPtr font, float size);
    [DllImport(Dll)] public static extern int FPDFTextObj_GetFontSize(IntPtr obj, out float size);
    [DllImport(Dll)] public static extern IntPtr FPDFTextObj_GetFont(IntPtr obj);
    [DllImport(Dll)] public static extern int FPDFTextObj_GetTextRenderMode(IntPtr obj);
    [DllImport(Dll)] public static extern int FPDFTextObj_SetTextRenderMode(IntPtr obj, int mode);
    [DllImport(Dll)] public static extern nuint FPDFFont_GetBaseFontName(IntPtr font, [Out] byte[]? buffer, nuint length);
    [DllImport(Dll)] public static extern int FPDFFont_GetIsEmbedded(IntPtr font);
    [DllImport(Dll)] public static extern int FPDFFont_GetFlags(IntPtr font);
    [DllImport(Dll)] public static extern int FPDFFont_GetGlyphWidth(IntPtr font, uint unicode, float size, out float width);
    [DllImport(Dll)] public static extern void FPDFFont_Close(IntPtr font);
    [DllImport(Dll)] public static extern int FPDFText_SetCharcodes(IntPtr obj, uint[] charcodes, nuint count);
    [DllImport(Dll)] public static extern int FPDFText_SetText(IntPtr obj, [MarshalAs(UnmanagedType.LPWStr)] string text);
    [DllImport(Dll)] public static extern IntPtr FPDFText_LoadFont(IntPtr document, byte[] data, uint size, int fontType, int cid);

    // Hình vẽ (fpdf_edit.h)
    public const int ObjectPath = 2;

    [DllImport(Dll)] public static extern IntPtr FPDFPageObj_CreateNewPath(float x, float y);
    [DllImport(Dll)] public static extern int FPDFPath_MoveTo(IntPtr path, float x, float y);
    [DllImport(Dll)] public static extern int FPDFPath_LineTo(IntPtr path, float x, float y);
    [DllImport(Dll)] public static extern int FPDFPath_BezierTo(IntPtr path, float x1, float y1, float x2, float y2, float x3, float y3);
    [DllImport(Dll)] public static extern int FPDFPath_Close(IntPtr path);
    [DllImport(Dll)] public static extern int FPDFPath_GetDrawMode(IntPtr path, out int fillMode, out int stroke);
    [DllImport(Dll)] public static extern int FPDFPath_CountSegments(IntPtr path);
    [DllImport(Dll)] public static extern IntPtr FPDFPath_GetPathSegment(IntPtr path, int index);
    [DllImport(Dll)] public static extern int FPDFPathSegment_GetPoint(IntPtr segment, out float x, out float y);
    [DllImport(Dll)] public static extern int FPDFPathSegment_GetType(IntPtr segment);
    [DllImport(Dll)] public static extern int FPDFPathSegment_GetClose(IntPtr segment);
    [DllImport(Dll)] public static extern int FPDFPageObj_SetLineCap(IntPtr obj, int cap);
    [DllImport(Dll)] public static extern int FPDFPageObj_SetLineJoin(IntPtr obj, int join);
    [DllImport(Dll)] public static extern void FPDFPageObj_SetBlendMode(IntPtr obj, [MarshalAs(UnmanagedType.LPStr)] string mode);

    // Đánh dấu nội dung do phần mềm thêm (fpdf_edit.h)
    [DllImport(Dll)] public static extern IntPtr FPDFPageObj_AddMark(IntPtr obj, [MarshalAs(UnmanagedType.LPStr)] string name);
    [DllImport(Dll)] public static extern int FPDFPageObj_CountMarks(IntPtr obj);
    [DllImport(Dll)] public static extern IntPtr FPDFPageObj_GetMark(IntPtr obj, uint index);
    [DllImport(Dll)] public static extern int FPDFPageObjMark_GetName(IntPtr mark, [Out] byte[] buffer, uint length, out uint needed);

    // Ảnh JPEG (fpdfview.h, fpdf_edit.h)
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate int ReadBlock(IntPtr param, uint position, IntPtr buffer, uint size);

    [StructLayout(LayoutKind.Sequential)]
    public struct FileSource
    {
        public uint Length;
        public IntPtr GetBlock;
        public IntPtr Param;
    }

    [DllImport(Dll)] public static extern int FPDFImageObj_GetImagePixelSize(IntPtr image, out uint width, out uint height);
    [DllImport(Dll)] public static extern IntPtr FPDFImageObj_GetRenderedBitmap(IntPtr document, IntPtr page, IntPtr image);
    [DllImport(Dll)] public static extern IntPtr FPDFImageObj_GetBitmap(IntPtr image); // điểm ảnh gốc, không tính lớp trong suốt
    [DllImport(Dll)] public static extern int FPDFFormObj_CountObjects(IntPtr form);
    [DllImport(Dll)] public static extern IntPtr FPDFFormObj_GetObject(IntPtr form, uint index);
    [DllImport(Dll)] public static extern uint FPDFImageObj_GetImageDataRaw(IntPtr image, [Out] byte[]? buffer, uint length);
    [DllImport(Dll)] public static extern int FPDFImageObj_GetImageFilterCount(IntPtr image);
    [DllImport(Dll)] public static extern uint FPDFImageObj_GetImageFilter(IntPtr image, int index, [Out] byte[] buffer, uint length);
    [DllImport(Dll)] public static extern IntPtr FPDFBitmap_GetBuffer(IntPtr bitmap);
    [DllImport(Dll)] public static extern int FPDFBitmap_GetWidth(IntPtr bitmap);
    [DllImport(Dll)] public static extern int FPDFBitmap_GetHeight(IntPtr bitmap);
    [DllImport(Dll)] public static extern int FPDFBitmap_GetStride(IntPtr bitmap);
    [DllImport(Dll)] public static extern int FPDFBitmap_GetFormat(IntPtr bitmap);
    [DllImport(Dll)] public static extern int FPDFImageObj_LoadJpegFileInline(IntPtr pages, int count, IntPtr image, ref FileSource file);

    // Ghi chú, liên kết (fpdf_annot.h) và thông tin file (fpdf_doc.h)
    public const int AnnotationText = 1;
    public const int AnnotationLink = 2;

    [StructLayout(LayoutKind.Sequential)]
    public record struct RectF(float Left, float Top, float Right, float Bottom);

    [DllImport(Dll)] public static extern IntPtr FPDFPage_CreateAnnot(IntPtr page, int subtype);
    [DllImport(Dll)] public static extern int FPDFPage_RemoveAnnot(IntPtr page, int index);
    [DllImport(Dll)] public static extern int FPDFAnnot_SetRect(IntPtr annotation, ref RectF rect);
    [DllImport(Dll)] public static extern int FPDFAnnot_GetRect(IntPtr annotation, out RectF rect);
    [DllImport(Dll)] public static extern int FPDFAnnot_SetFlags(IntPtr annotation, int flags);
    [DllImport(Dll)] public static extern int FPDFAnnot_SetColor(IntPtr annotation, int type, uint r, uint g, uint b, uint a);
    [DllImport(Dll)] public static extern int FPDFAnnot_SetBorder(IntPtr annotation, float horizontal, float vertical, float width);
    [DllImport(Dll)] public static extern int FPDFAnnot_SetURI(IntPtr annotation, [MarshalAs(UnmanagedType.LPStr)] string uri);
    [DllImport(Dll)] public static extern int FPDFAnnot_SetStringValue(IntPtr annotation, [MarshalAs(UnmanagedType.LPStr)] string key, [MarshalAs(UnmanagedType.LPWStr)] string value);
    [DllImport(Dll)] public static extern uint FPDFAnnot_GetStringValue(IntPtr annotation, [MarshalAs(UnmanagedType.LPStr)] string key, [Out] byte[]? buffer, uint length);
    [DllImport(Dll)] public static extern int FPDFAnnot_SetAP(IntPtr annotation, int mode, [MarshalAs(UnmanagedType.LPWStr)] string content);
    [DllImport(Dll)] public static extern uint FPDF_GetMetaText(IntPtr document, [MarshalAs(UnmanagedType.LPStr)] string tag, [Out] byte[]? buffer, uint length);

    // Mục lục (fpdf_doc.h) và file đính kèm (fpdf_attachment.h)
    public const uint ActionGoTo = 1;

    [DllImport(Dll)] public static extern IntPtr FPDFBookmark_GetFirstChild(IntPtr document, IntPtr bookmark);
    [DllImport(Dll)] public static extern IntPtr FPDFBookmark_GetNextSibling(IntPtr document, IntPtr bookmark);
    [DllImport(Dll)] public static extern uint FPDFBookmark_GetTitle(IntPtr bookmark, [Out] byte[]? buffer, uint length);
    [DllImport(Dll)] public static extern IntPtr FPDFBookmark_GetDest(IntPtr document, IntPtr bookmark);
    [DllImport(Dll)] public static extern IntPtr FPDFBookmark_GetAction(IntPtr bookmark);
    [DllImport(Dll)] public static extern uint FPDFAction_GetType(IntPtr action);
    [DllImport(Dll)] public static extern IntPtr FPDFAction_GetDest(IntPtr document, IntPtr action);
    [DllImport(Dll)] public static extern int FPDFDest_GetDestPageIndex(IntPtr document, IntPtr dest);
    [DllImport(Dll)] public static extern int FPDFDoc_GetAttachmentCount(IntPtr document);
    [DllImport(Dll)] public static extern IntPtr FPDFDoc_GetAttachment(IntPtr document, int index);
    [DllImport(Dll)] public static extern uint FPDFAttachment_GetName(IntPtr attachment, [Out] byte[]? buffer, uint length);
    [DllImport(Dll)] public static extern int FPDFAttachment_GetFile(IntPtr attachment, [Out] byte[]? buffer, uint length, out uint size);

    // Lưu file (fpdf_save.h)
    public const uint SaveNoIncremental = 2;
    public const uint SaveRemoveSecurity = 3; // ghi lại cả file, bỏ mật khẩu

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate int WriteBlock(IntPtr self, IntPtr data, uint size);

    [StructLayout(LayoutKind.Sequential)]
    public struct FileWrite
    {
        public int Version;
        public IntPtr WriteBlock;
    }

    [DllImport(Dll)] public static extern int FPDF_SaveAsCopy(IntPtr document, ref FileWrite writer, uint flags);

    // Ô biểu mẫu và khung chữ ký (fpdf_formfill.h)
    [DllImport(Dll)] public static extern int FPDF_GetFormType(IntPtr document);
    [DllImport(Dll)] public static extern IntPtr FPDFDOC_InitFormFillEnvironment(IntPtr document, IntPtr formInfo);
    [DllImport(Dll)] public static extern void FPDFDOC_ExitFormFillEnvironment(IntPtr form);
    [DllImport(Dll)] public static extern void FPDF_SetFormFieldHighlightAlpha(IntPtr form, byte alpha);
    [DllImport(Dll)] public static extern void FORM_OnAfterLoadPage(IntPtr page, IntPtr form);
    [DllImport(Dll)] public static extern void FORM_OnBeforeClosePage(IntPtr page, IntPtr form);
    [DllImport(Dll)] public static extern void FPDF_FFLDraw(IntPtr form, IntPtr bitmap, IntPtr page, int startX, int startY, int sizeX, int sizeY, int rotate, int flags);
}
