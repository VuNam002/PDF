using System.Runtime.InteropServices;
using System.Security.Cryptography;
using PdfTricc.Application.Common.Interfaces;
using PdfTricc.Application.Common.Models;
using static PdfTricc.Infrastructure.Pdf.PdfiumNative;

namespace PdfTricc.Infrastructure.Pdf;

/// <summary>Ảnh JPEG thay cho một ảnh trong file.</summary>
internal sealed record SmallImage(byte[] Jpeg, int Width, int Height, bool IsGray);

/// <summary>
/// Thu nhỏ và nén lại ảnh. PDFium không cho biết ảnh trên trang là đối tượng số mấy, nên ghép hai bên bằng mã băm của dữ liệu ảnh.
/// Ảnh không nằm trên trang nào (hoa văn, hình của ghi chú) thì không biết cỡ hiển thị nên để nguyên.
/// </summary>
internal sealed class PdfImageShrinker(PdfCompression level, IJpegEncoder encoder)
{
    private const int MaxDepth = 8;

    private readonly (double Dpi, double Quality) _target = level switch
    {
        PdfCompression.Print => (220, 0.85),
        PdfCompression.Balanced => (150, 0.75),
        _ => (96, 0.6),
    };

    private sealed class Usage
    {
        public int Page { get; init; }
        public required int[] Path { get; init; } // số thứ tự trong trang, rồi trong từng khối lồng nhau
        public double Width { get; set; } // cỡ hiển thị lớn nhất, điểm
        public double Height { get; set; }
    }

    public static string Key(ReadOnlySpan<byte> raw) => Convert.ToHexString(SHA256.HashData(raw));

    /// <param name="candidates">Các ảnh được phép nén lại: mã băm và có đang là JPEG không.</param>
    public async Task<Dictionary<string, SmallImage>> RunAsync(byte[] plain, IReadOnlyDictionary<string, bool> candidates, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        var result = new Dictionary<string, SmallImage>();
        if (candidates.Count == 0)
        {
            return result;
        }

        var pin = GCHandle.Alloc(plain, GCHandleType.Pinned);
        var document = IntPtr.Zero;
        var running = new List<Task>();
        using var slots = new SemaphoreSlim(Math.Clamp(Environment.ProcessorCount - 1, 1, 6)); // mỗi ảnh đang chờ chiếm vài chục MB
        try
        {
            document = await Locked(() => FPDF_LoadMemDocument64(pin.AddrOfPinnedObject(), (nuint)plain.Length, null));
            if (document == IntPtr.Zero)
            {
                throw new IOException("PDFium không mở lại được bản sao để nén.");
            }

            var usages = new Dictionary<string, Usage>();
            var count = await Locked(() => FPDF_GetPageCount(document));
            for (var i = 0; i < count; i++)
            {
                var number = i;
                await Locked(() => OnPage(document, number, page => Collect(page, number, candidates, usages)));
                progress?.Report(0.3 * (i + 1) / count);
            }

            var done = 0;
            foreach (var (key, usage) in usages.OrderBy(u => u.Value.Page))
            {
                await slots.WaitAsync(cancellationToken);
                var pixels = default(Pixels);
                try
                {
                    pixels = await Locked(() => OnPage(document, usage.Page, page => Read(Find(page, usage.Path))));
                }
                catch
                {
                    slots.Release();
                    throw;
                }

                running.Add(Task.Run(() =>
                {
                    try
                    {
                        if (pixels is not null && !cancellationToken.IsCancellationRequested && Shrink(pixels, usage, candidates[key]) is { } image)
                        {
                            lock (result)
                            {
                                result[key] = image;
                            }
                        }

                        progress?.Report(0.3 + 0.6 * Interlocked.Increment(ref done) / usages.Count);
                    }
                    finally
                    {
                        slots.Release();
                    }
                }, CancellationToken.None));
            }

            await Task.WhenAll(running);
            return result;
        }
        finally
        {
            await Task.WhenAll(running).ContinueWith(_ => { }, TaskScheduler.Default); // còn việc đang giữ slots thì chưa được bỏ
            await PdfiumEngine.Gate.WaitAsync(CancellationToken.None);
            try
            {
                if (document != IntPtr.Zero)
                {
                    FPDF_CloseDocument(document);
                }
            }
            finally
            {
                PdfiumEngine.Gate.Release();
                pin.Free();
            }
        }

        // Chỉ giữ khoá từng trang một, để màn hình vẫn vẽ được trong lúc nén.
        async Task<T> Locked<T>(Func<T> action)
        {
            await PdfiumEngine.Gate.WaitAsync(cancellationToken);
            try
            {
                return action();
            }
            finally
            {
                PdfiumEngine.Gate.Release();
            }
        }
    }

    private static T? OnPage<T>(IntPtr document, int number, Func<IntPtr, T> action)
    {
        var page = FPDF_LoadPage(document, number);
        if (page == IntPtr.Zero)
        {
            return default;
        }

        try
        {
            return action(page);
        }
        finally
        {
            FPDF_ClosePage(page);
        }
    }

    private static int Collect(IntPtr page, int number, IReadOnlyDictionary<string, bool> candidates, Dictionary<string, Usage> usages)
    {
        for (var i = 0; i < FPDFPage_CountObjects(page); i++)
        {
            Visit(FPDFPage_GetObject(page, i), [i], new Matrix(1, 0, 0, 1, 0, 0));
        }

        return usages.Count;

        void Visit(IntPtr obj, int[] path, Matrix outer)
        {
            var kind = FPDFPageObj_GetType(obj);
            if (kind is not (ObjectImage or ObjectForm) || FPDFPageObj_GetMatrix(obj, out var own) == 0)
            {
                return;
            }

            var matrix = new Matrix(
                own.A * outer.A + own.B * outer.C, own.A * outer.B + own.B * outer.D,
                own.C * outer.A + own.D * outer.C, own.C * outer.B + own.D * outer.D, 0, 0); // không cần vị trí
            if (kind == ObjectForm)
            {
                for (var i = 0; path.Length < MaxDepth && i < FPDFFormObj_CountObjects(obj); i++)
                {
                    Visit(FPDFFormObj_GetObject(obj, (uint)i), [.. path, i], matrix);
                }

                return;
            }

            var raw = new byte[FPDFImageObj_GetImageDataRaw(obj, null, 0)];
            FPDFImageObj_GetImageDataRaw(obj, raw, (uint)raw.Length);
            var key = Key(raw);
            if (!candidates.ContainsKey(key))
            {
                return;
            }

            if (!usages.TryGetValue(key, out var usage))
            {
                usages[key] = usage = new Usage { Page = number, Path = path };
            }

            usage.Width = Math.Max(usage.Width, Math.Sqrt(matrix.A * matrix.A + matrix.B * matrix.B));
            usage.Height = Math.Max(usage.Height, Math.Sqrt(matrix.C * matrix.C + matrix.D * matrix.D));
        }
    }

    private static IntPtr Find(IntPtr page, int[] path)
    {
        var obj = FPDFPage_GetObject(page, path[0]);
        foreach (var index in path.Skip(1))
        {
            obj = FPDFFormObj_GetObject(obj, (uint)index);
        }

        return obj;
    }

    private sealed record Pixels(byte[] Data, int Width, int Height, bool IsGray, int RawLength);

    private static unsafe Pixels? Read(IntPtr image)
    {
        var bitmap = FPDFImageObj_GetBitmap(image);
        if (bitmap == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var (width, height, stride, format) = (FPDFBitmap_GetWidth(bitmap), FPDFBitmap_GetHeight(bitmap), FPDFBitmap_GetStride(bitmap), FPDFBitmap_GetFormat(bitmap));
            var source = (byte*)FPDFBitmap_GetBuffer(bitmap);
            if (source is null || format is not (1 or 2 or 3)) // xám, BGR, BGRx
            {
                return null;
            }

            var isGray = format == 1;
            var row = isGray ? width : width * 4;
            var data = new byte[checked(row * height)];
            for (var y = 0; y < height; y++)
            {
                var from = source + (long)y * stride;
                if (format == 2)
                {
                    for (int x = 0, to = y * row; x < width; x++, from += 3, to += 4)
                    {
                        (data[to], data[to + 1], data[to + 2], data[to + 3]) = (from[0], from[1], from[2], 255);
                    }
                }
                else
                {
                    new ReadOnlySpan<byte>(from, row).CopyTo(data.AsSpan(y * row));
                }
            }

            return new Pixels(data, width, height, isGray, (int)FPDFImageObj_GetImageDataRaw(image, null, 0));
        }
        finally
        {
            FPDFBitmap_Destroy(bitmap);
        }
    }

    private SmallImage? Shrink(Pixels image, Usage usage, bool isJpeg)
    {
        if (usage.Width <= 0 || usage.Height <= 0)
        {
            return null;
        }

        var dpi = Math.Min(image.Width / usage.Width, image.Height / usage.Height) * 72;
        var scale = dpi > _target.Dpi * 1.2 ? _target.Dpi / dpi : 1; // hơn chút ít thì thu lại chỉ làm mờ
        var (width, height) = (Math.Max(1, (int)Math.Round(image.Width * scale)), Math.Max(1, (int)Math.Round(image.Height * scale)));
        var pixels = scale < 1 ? Resize(image, width, height) : image.Data;
        var jpeg = encoder.Encode(pixels, width, height, image.IsGray, _target.Quality);
        // Ảnh chưa nén kiểu JPEG mà nén JPEG không lợi hẳn thì là hình vẽ, chụp màn hình: để nguyên cho khỏi nhoè nét.
        var limit = isJpeg ? 0.85 * image.RawLength : 0.5 * scale * scale * image.RawLength;
        return jpeg.Length < limit ? new SmallImage(jpeg, width, height, image.IsGray) : null;
    }

    /// <summary>Mỗi điểm mới là trung bình vùng điểm cũ nó phủ lên, nên nét mảnh và chữ scan không bị đứt.</summary>
    private static byte[] Resize(Pixels image, int width, int height)
    {
        var channels = image.IsGray ? 1 : 4;
        var source = image.Data;
        var stride = image.Width * channels;
        var (stepX, stepY) = ((double)image.Width / width, (double)image.Height / height);
        var result = new byte[width * height * channels];
        var columns = new float[width * channels];
        var line = new float[width * channels];
        var loaded = -1;
        for (var y = 0; y < height; y++)
        {
            Array.Clear(columns);
            var (top, bottom) = (y * stepY, Math.Min(image.Height, (y + 1) * stepY));
            var total = 0f;
            for (var row = (int)top; row < bottom && row < image.Height; row++)
            {
                var weight = (float)(Math.Min(bottom, row + 1) - Math.Max(top, row));
                if (weight <= 0)
                {
                    continue;
                }

                if (loaded != row) // hàng nằm vắt qua hai hàng mới thì chỉ tính một lần
                {
                    ShrinkRow(row);
                    loaded = row;
                }

                total += weight;
                for (var i = 0; i < columns.Length; i++)
                {
                    columns[i] += weight * line[i];
                }
            }

            for (var i = 0; i < columns.Length; i++)
            {
                result[y * columns.Length + i] = (byte)Math.Clamp(columns[i] / total + 0.5f, 0, 255);
            }
        }

        return result;

        void ShrinkRow(int row)
        {
            for (var x = 0; x < width; x++)
            {
                var (left, right) = (x * stepX, Math.Min(image.Width, (x + 1) * stepX));
                for (var c = 0; c < channels; c++)
                {
                    var (sum, covered) = (0.0, 0.0);
                    for (var column = (int)left; column < right; column++)
                    {
                        var weight = Math.Min(right, column + 1) - Math.Max(left, column);
                        sum += weight * source[row * stride + column * channels + c];
                        covered += weight;
                    }

                    line[x * channels + c] = (float)(sum / covered);
                }
            }
        }
    }
}
