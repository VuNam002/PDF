using System.Runtime.InteropServices;
using System.Text;
using PdfTricc.Application.Common.Models;
using static PdfTricc.Infrastructure.Pdf.PdfiumNative;

namespace PdfTricc.Infrastructure.Pdf;

public sealed class PdfiumEngine : IPdfEngine
{
    /// <summary>PDFium không an toàn đa luồng, kể cả giữa hai file khác nhau: mọi lời gọi đều phải qua khoá này.</summary>
    internal static readonly SemaphoreSlim Gate = new(1, 1);

    private static bool _initialized;

    public IReadOnlyList<string> FontFamilies => SystemFont.Families;

    public async Task<PdfOpenResult> OpenBackupAsync(string backup, string originalPath, string? password = null)
    {
        var result = await OpenAsync(backup, password, originalPath);
        (result.Document as PdfiumDocument)?.MarkUnsaved();
        return result;
    }

    public Task<PdfSaveStatus> WriteAsync(string path, byte[] content) => Task.Run(() => PdfiumWriter.Save(path, output => output.Write(content)));

    public Task<IPdfDocument> CreateAsync(string path) => CreateAsync(path, blank => FPDF_ClosePage(FPDFPage_New(blank, 0, 595.276, 841.89))); // A4

    public Task<IPdfDocument> CreateAsync(string path, IReadOnlyList<PdfPicture> pictures) => CreateAsync(path, blank =>
    {
        for (var i = 0; i < pictures.Count; i++)
        {
            PdfiumItems.AddPicturePage(blank, i, pictures[i]);
        }
    });

    private static Task<IPdfDocument> CreateAsync(string path, Action<IntPtr> fill) => Task.Run(async () =>
    {
        await Gate.WaitAsync();
        try
        {
            Initialize();
            var blank = FPDF_CreateNewDocument();
            try
            {
                fill(blank);
                using var content = new MemoryStream();
                PdfiumWriter.WriteDocument(blank, content);
                return Open(path, content.ToArray(), null).Document ?? throw new IOException("PDFium không tạo được file mới.");
            }
            finally
            {
                FPDF_CloseDocument(blank);
            }
        }
        finally
        {
            Gate.Release();
        }
    });

    public Task<PdfOpenResult> OpenAsync(string path, string? password = null) => OpenAsync(path, password, path);

    private static Task<PdfOpenResult> OpenAsync(string path, string? password, string shownPath) => Task.Run(async () =>
    {
        byte[] data;
        try
        {
            data = await ReadAsync(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OutOfMemoryException or ArgumentException or NotSupportedException)
        {
            return new PdfOpenResult(PdfOpenStatus.Unreadable);
        }

        await Gate.WaitAsync();
        try
        {
            return Open(shownPath, data, password);
        }
        finally
        {
            Gate.Release();
        }
    });

    // Cho phép chương trình khác đang mở file: chỉ đọc một lần rồi thả ra.
    private static async Task<byte[]> ReadAsync(string path)
    {
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 20, useAsync: true);
        if (file.Length > Array.MaxLength)
        {
            throw new IOException("File quá lớn.");
        }

        var data = GC.AllocateUninitializedArray<byte>((int)file.Length);
        await file.ReadExactlyAsync(data);
        return data;
    }

    private static void Initialize()
    {
        if (!_initialized)
        {
            FPDF_InitLibrary();
            _initialized = true;
        }
    }

    private static PdfOpenResult Open(string path, byte[] data, string? password)
    {
        Initialize();

        // PDFium đọc thẳng từ vùng nhớ này trong suốt thời gian file mở nên phải ghim lại.
        var pin = GCHandle.Alloc(data, GCHandleType.Pinned);
        var handle = FPDF_LoadMemDocument64(pin.AddrOfPinnedObject(), (nuint)data.Length, password);
        if (handle == IntPtr.Zero && FPDF_GetLastError() == ErrorPassword && password?.Normalize(NormalizationForm.FormKC) is { } normal && normal != password)
        {
            // Bộ gõ có thể tách dấu khỏi chữ; mật khẩu trong file luôn ở dạng chuẩn hoá.
            password = normal;
            handle = FPDF_LoadMemDocument64(pin.AddrOfPinnedObject(), (nuint)data.Length, password);
        }

        if (handle == IntPtr.Zero)
        {
            var error = FPDF_GetLastError();
            pin.Free();
            return new PdfOpenResult(error switch
            {
                ErrorPassword => PdfOpenStatus.PasswordRequired,
                ErrorSecurity => PdfOpenStatus.UnsupportedSecurity,
                _ => PdfOpenStatus.Corrupted,
            });
        }

        var pages = ReadPages(handle);

        if (pages.Length == 0)
        {
            FPDF_CloseDocument(handle);
            pin.Free();
            return new PdfOpenResult(PdfOpenStatus.Corrupted);
        }

        var permissions = FPDF_GetDocPermissions(handle);
        return new PdfOpenResult(PdfOpenStatus.Success, new PdfiumDocument(handle, pin, path, pages, password)
        {
            CanEdit = (permissions & PermissionModify) != 0,
            CanCopy = (permissions & PermissionCopy) != 0,
            CanPrint = (permissions & PermissionPrint) != 0,
            IsSigned = HasSignature(handle),
            IsProtected = FPDF_GetSecurityHandlerRevision(handle) >= 0,
            CanChangeProtection = (permissions & AllPermissions) == AllPermissions, // không mã hoá, hoặc mở bằng mật khẩu có đủ quyền
        });
    }

    internal static PdfPageSize[] ReadPages(IntPtr document)
    {
        var pages = new PdfPageSize[Math.Max(0, FPDF_GetPageCount(document))];
        for (var i = 0; i < pages.Length; i++)
        {
            // Một trang hỏng không làm hỏng cả file: coi như trang A4 trống.
            pages[i] = FPDF_GetPageSizeByIndexF(document, i, out var size) != 0 && size is { Width: > 0, Height: > 0 }
                ? new PdfPageSize(size.Width, size.Height)
                : new PdfPageSize(595, 842);
        }

        return pages;
    }

    // Ô chữ ký còn trống cũng được PDFium đếm; chỉ tính là đã ký khi có dữ liệu chữ ký.
    private static bool HasSignature(IntPtr document)
    {
        for (var i = 0; i < FPDF_GetSignatureCount(document); i++)
        {
            var signature = FPDF_GetSignatureObject(document, i);
            if (signature != IntPtr.Zero && FPDFSignatureObj_GetContents(signature, IntPtr.Zero, 0) > 0)
            {
                return true;
            }
        }

        return false;
    }
}
