using static PdfTricc.Infrastructure.Pdf.PdfiumNative;

namespace PdfTricc.Infrastructure.Pdf;

/// <summary>
/// Vẽ trang ra điểm ảnh. PDFium vẽ mọi nét mảnh dày ít nhất một điểm ảnh, nên dòng chấm ở mục lục dính thành vạch đen khi trang hiện nhỏ.
/// Vì vậy hình cỡ xem thường được vẽ gấp đôi rồi thu lại. Trang và dòng đang gõ phải vẽ cùng một cách, nếu không sẽ thấy vết ghép.
/// </summary>
internal static class PdfiumRaster
{
    private const long MaxSmoothPixels = 3_000_000; // lớn hơn thì nét chấm đã đủ rời nhau, và vẽ gấp đôi tốn bộ nhớ

    /// <summary>Vẽ các hàng từ <paramref name="top"/> của trang cỡ <paramref name="width"/> × <paramref name="height"/> vào <paramref name="target"/>.</summary>
    /// <param name="extra">Vẽ thêm lên trên, nhận hình và cỡ trang đang vẽ (ô biểu mẫu).</param>
    /// <returns>false là hết bộ nhớ, không vẽ được.</returns>
    public static unsafe bool Draw(IntPtr page, int width, int height, int top, int rows, byte* target, Action<IntPtr, int, int>? extra = null)
    {
        if ((long)width * height > MaxSmoothPixels)
        {
            return DrawPlain(page, width, height, top, rows, target, extra);
        }

        var large = new byte[(long)width * 2 * rows * 2 * 4];
        fixed (byte* source = large)
        {
            if (!DrawPlain(page, width * 2, height * 2, top * 2, rows * 2, source, extra))
            {
                return false;
            }

            var stride = width * 2 * 4;
            for (var y = 0; y < rows; y++)
            {
                var a = source + ((long)y * 2 * stride);
                var b = a + stride;
                var to = target + ((long)y * width * 4);
                for (var x = 0; x < width; x++, a += 8, b += 8, to += 4)
                {
                    to[0] = (byte)((a[0] + a[4] + b[0] + b[4] + 2) >> 2);
                    to[1] = (byte)((a[1] + a[5] + b[1] + b[5] + 2) >> 2);
                    to[2] = (byte)((a[2] + a[6] + b[2] + b[6] + 2) >> 2);
                    to[3] = 255;
                }
            }
        }

        return true;
    }

    private static unsafe bool DrawPlain(IntPtr page, int width, int height, int top, int rows, byte* target, Action<IntPtr, int, int>? extra)
    {
        var bitmap = FPDFBitmap_CreateEx(width, rows, BitmapBgrx, (IntPtr)target, width * 4);
        if (bitmap == IntPtr.Zero)
        {
            return false;
        }

        FPDFBitmap_FillRect(bitmap, 0, 0, width, rows, 0xFFFFFFFF);
        FPDF_RenderPageBitmap(bitmap, page, 0, -top, width, height, 0, RenderAnnotations);
        extra?.Invoke(bitmap, width, height);
        FPDFBitmap_Destroy(bitmap);
        return true;
    }
}
