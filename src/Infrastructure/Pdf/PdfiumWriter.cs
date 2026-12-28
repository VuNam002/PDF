using System.Runtime.InteropServices;
using PdfTricc.Application.Common.Models;
using static PdfTricc.Infrastructure.Pdf.PdfiumNative;

namespace PdfTricc.Infrastructure.Pdf;

/// <summary>Ghi file an toàn: ghi xong ra file tạm cùng thư mục rồi mới thay file đích, nên lưu hỏng giữa chừng không làm mất file cũ.</summary>
internal static class PdfiumWriter
{
    private const int SharingViolation = unchecked((int)0x80070020);
    private const int LockViolation = unchecked((int)0x80070021);
    private const int DiskFull = unchecked((int)0x80070070);
    private const int HandleDiskFull = unchecked((int)0x80070027);

    public static PdfSaveStatus Save(string path, Action<Stream> write)
    {
        string? temp = null;
        try
        {
            path = Path.GetFullPath(path);
            temp = Path.Combine(Path.GetDirectoryName(path)!, $"~{Guid.NewGuid():N}.tmp");
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 20))
            {
                write(file);
                file.Flush(flushToDisk: true);
            }

            File.Move(temp, path, overwrite: true);
            return PdfSaveStatus.Success;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            if (temp is not null)
            {
                TryDelete(temp);
            }

            return ex.HResult switch
            {
                SharingViolation or LockViolation => PdfSaveStatus.FileInUse,
                DiskFull or HandleDiskFull => PdfSaveStatus.DiskFull,
                // Windows báo "không có quyền" cả khi file đích đang mở ở chương trình khác: phải thử mở để phân biệt.
                _ when IsInUse(path) => PdfSaveStatus.FileInUse,
                _ => ex is UnauthorizedAccessException ? PdfSaveStatus.AccessDenied : PdfSaveStatus.Failed,
            };
        }
    }

    /// <summary>
    /// Ghi nội dung hiện tại của file với đúng các trang trong <paramref name="order"/>, giữ nguyên mật khẩu và quyền của file gốc.
    /// Thứ tự trang đã đổi thì sắp xếp trên một bản sao trong bộ nhớ, để file đang mở vẫn hoàn tác được.
    /// </summary>
    public static void WriteDocument(IntPtr document, int[] order, string? password, Stream output)
    {
        if (IsNaturalOrder(document, order))
        {
            WriteDocument(document, output);
            return;
        }

        using var buffer = new MemoryStream();
        WriteDocument(document, buffer);
        WriteReordered(buffer, order, password, output);
    }

    /// <summary>Như <see cref="WriteDocument(IntPtr, int[], string?, Stream)"/> nhưng bỏ mật khẩu và quyền của file gốc.</summary>
    public static byte[] WriteUnprotected(IntPtr document, int[] order)
    {
        using var buffer = new MemoryStream();
        WriteDocument(document, buffer, SaveRemoveSecurity);
        if (IsNaturalOrder(document, order))
        {
            return buffer.ToArray();
        }

        using var ordered = new MemoryStream();
        WriteReordered(buffer, order, null, ordered);
        return ordered.ToArray();
    }

    /// <summary>Các trang vẫn đúng như trong PDFium, không phải sắp xếp lại khi ghi.</summary>
    public static bool IsNaturalOrder(IntPtr document, int[] order) =>
        order.Length == FPDF_GetPageCount(document) && order.Select((page, i) => page == i).All(same => same);

    /// <summary>Ghi file nằm trong <paramref name="buffer"/> với đúng các trang trong <paramref name="order"/>.</summary>
    public static unsafe void WriteReordered(MemoryStream buffer, int[] order, string? password, Stream output)
    {
        fixed (byte* data = buffer.GetBuffer())
        {
            var copy = FPDF_LoadMemDocument64((IntPtr)data, (nuint)buffer.Length, password);
            if (copy == IntPtr.Zero)
            {
                throw new IOException("PDFium không mở lại được bản sao để sắp xếp trang.");
            }

            try
            {
                if (FPDF_MovePages(copy, order, (uint)order.Length, 0) == 0)
                {
                    throw new IOException("PDFium không sắp xếp được trang.");
                }

                for (var i = FPDF_GetPageCount(copy) - 1; i >= order.Length; i--)
                {
                    FPDFPage_Delete(copy, i);
                }

                WriteDocument(copy, output);
            }
            finally
            {
                FPDF_CloseDocument(copy);
            }
        }
    }

    internal static void WriteDocument(IntPtr document, Stream output, uint flags = SaveNoIncremental)
    {
        Exception? error = null;
        WriteBlock block = (_, data, size) =>
        {
            try
            {
                unsafe
                {
                    output.Write(new ReadOnlySpan<byte>((void*)data, checked((int)size)));
                }

                return 1;
            }
            catch (Exception ex)
            {
                error = ex; // không được để lỗi .NET lọt qua mã C
                return 0;
            }
        };

        var writer = new FileWrite { Version = 1, WriteBlock = Marshal.GetFunctionPointerForDelegate(block) };
        var ok = FPDF_SaveAsCopy(document, ref writer, flags);
        GC.KeepAlive(block);
        if (error is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(error);
        }

        if (ok == 0)
        {
            throw new IOException("PDFium không ghi được file.");
        }
    }

    private static bool IsInUse(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
            return false;
        }
        catch (IOException ex)
        {
            return ex.HResult is SharingViolation or LockViolation;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Còn sót file tạm thì cũng không ảnh hưởng dữ liệu của người dùng.
        }
    }
}
