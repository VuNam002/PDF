using System.Buffers.Binary;
using System.IO.Compression;
using PdfTricc.Application.Common.Models;
using static PdfTricc.Infrastructure.Pdf.PdfiumNative;

namespace PdfTricc.Infrastructure.Pdf;

/// <summary>Đọc bố cục của trang và lấy hình ra, phục vụ chuyển sang Word. Không đụng tới trang đang mở để sửa.</summary>
internal sealed partial class PdfiumDocument
{
    private const int MaxLayoutShapes = 20_000; // bản vẽ có nhiều nét hơn thì cả trang thành một hình
    private const double WhiteLevel = 0.99;

    public Task<PdfPageLayout> ReadLayoutAsync(int pageIndex) => ReadAsync(() =>
    {
        var size = Pages[pageIndex];
        return WithCopy(pageIndex, page => ReadLayout(page, size)) ?? new PdfPageLayout(PdfPageTextKind.Empty, size, [], [], [], []);
    });

    public Task<PdfImageFile?> ReadImageAsync(int pageIndex, int image) => ReadAsync(() => WithCopy(pageIndex, page => ReadImage(page, Pages[pageIndex], image)));

    public Task<PdfImageFile?> DrawAreaAsync(int pageIndex, PdfRect area, bool withText, bool withImages, double dpi = 220) => ReadAsync(() =>
        WithCopy(pageIndex, page => DrawArea(page, Pages[pageIndex], area, withText, withImages, dpi)));

    // Mở riêng một bản của trang nên đổi gì trên đó cũng không ảnh hưởng tới file.
    private T? WithCopy<T>(int pageIndex, Func<IntPtr, T?> read) where T : class
    {
        var page = pageIndex < _order.Length ? FPDF_LoadPage(handle, _order[pageIndex]) : IntPtr.Zero;
        if (page == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            return read(page);
        }
        finally
        {
            FPDF_ClosePage(page);
        }
    }

    // ---- Bố cục ----

    private static PdfPageLayout ReadLayout(IntPtr page, PdfPageSize size)
    {
        var rows = PdfiumPageText.Rows(page);
        var lines = PdfiumPageText.Lines(page, size, rows);
        var toDisplay = PdfiumItems.DisplayMatrix(page, size);
        var (shapes, images, blocks) = (new List<PdfLayoutShape>(), new List<PdfLayoutImage>(), new List<PdfRect>());
        for (var i = 0; i < FPDFPage_CountObjects(page); i++)
        {
            var obj = FPDFPage_GetObject(page, i);
            switch (FPDFPageObj_GetType(obj))
            {
                case ObjectPath when shapes.Count < MaxLayoutShapes:
                    AddShapes(obj, toDisplay, shapes);
                    break;
                case ObjectImage when PdfiumItems.BoundsOf(obj, toDisplay) is { Width: > 1, Height: > 1 } bounds:
                    images.Add(new PdfLayoutImage(i, bounds));
                    break;
                case ObjectForm when PdfiumItems.BoundsOf(obj, toDisplay) is { Width: > 1, Height: > 1 } bounds:
                    blocks.Add(bounds);
                    break;
            }
        }

        var text = rows.Count > 0 ? PdfPageTextKind.Editable : PdfiumPageText.Read(page, size).Kind;
        return new PdfPageLayout(text, size, [.. rows.Zip(lines, (row, line) => ToLayout(row, line, toDisplay))], shapes, images, blocks);
    }

    private static PdfLayoutLine ToLayout(TextRow row, PdfTextLine line, Matrix toDisplay)
    {
        var (dx, dy) = row.First.Direction;
        var (ux, uy) = (dx * toDisplay.A + dy * toDisplay.C, dx * toDisplay.B + dy * toDisplay.D);
        var angle = (int)Math.Round(Math.Atan2(uy, ux) * 180 / Math.PI);
        var length = Math.Max(0.01, row.End - row.First.Start);
        var body = row.Runs.MaxBy(r => r.Text.Length)!;
        var runs = new List<PdfLayoutRun>();
        foreach (var run in row.Runs)
        {
            // Dòng nằm ngang thì vị trí dọc theo dòng chính là vị trí ngang trên trang.
            var from = line.X + (run.Start - row.First.Start) / length * line.Width;
            var to = line.X + (Math.Max(run.TextEnd, run.Start) - row.First.Start) / length * line.Width;
            var raise = run.Height > 0.85 * body.Height || Math.Abs(run.Across - body.Across) < 0.08 * body.Height ? 0 : run.Across > body.Across ? 1 : -1;
            if (runs.Count > 0 && runs[^1] is var last && last.Style == run.Style && last.Raise == raise && from - last.Right < run.Height)
            {
                runs[^1] = last with { Text = last.Text + run.Text, Width = Math.Max(last.Width, to - last.X) };
            }
            else
            {
                runs.Add(new PdfLayoutRun(run.Text, from, Math.Max(0, to - from), run.Style, raise));
            }
        }

        return new PdfLayoutLine(line, runs, angle);
    }

    private static void AddShapes(IntPtr path, Matrix toDisplay, List<PdfLayoutShape> shapes)
    {
        if (FPDFPath_GetDrawMode(path, out var fillMode, out var strokeMode) == 0 || (fillMode == 0 && strokeMode == 0))
        {
            return;
        }

        int? fill = null;
        int? stroke = null;
        if (fillMode != 0 && FPDFPageObj_GetFillColor(path, out var r, out var g, out var b, out var a) != 0 && a > 8 && !IsWhite(r, g, b))
        {
            fill = Blend(r, g, b, a);
        }

        if (strokeMode != 0 && FPDFPageObj_GetStrokeColor(path, out r, out g, out b, out a) != 0 && a > 8 && !IsWhite(r, g, b))
        {
            stroke = Blend(r, g, b, a);
        }

        if (fill is null && stroke is null)
        {
            return; // nền trắng trên giấy trắng
        }

        FPDFPageObj_GetStrokeWidth(path, out var width);
        FPDFPageObj_GetMatrix(path, out var matrix);
        var thickness = Math.Max(0.25, width * Math.Sqrt(Math.Abs((double)matrix.A * matrix.D - (double)matrix.B * matrix.C)));
        foreach (var points in PdfiumShapes.Outline(path, toDisplay))
        {
            var (left, top, right, bottom) = (points.Min(p => p.X), points.Min(p => p.Y), points.Max(p => p.X), points.Max(p => p.Y));
            var bounds = new PdfRect(left, top, right - left, bottom - top);
            var kind = fill is null && bounds is { Width: < 0.3 } or { Height: < 0.3 } ? PdfLayoutShapeKind.Line
                : IsBox(points, bounds) ? PdfLayoutShapeKind.Box
                : PdfLayoutShapeKind.Other;
            shapes.Add(new PdfLayoutShape(kind, bounds, fill, stroke, stroke is null ? 0 : thickness));
        }

        static bool IsWhite(uint r, uint g, uint b) => Math.Min(r, Math.Min(g, b)) >= WhiteLevel * 255;

        static int Blend(uint r, uint g, uint b, uint a)
        {
            int Part(uint value) => (int)(255 - (255 - value) * a / 255);
            return Part(r) << 16 | Part(g) << 8 | Part(b);
        }
    }

    // Phủ gần hết khung bao của nó thì là hình chữ nhật, kể cả bo góc. Hình tròn chỉ phủ 0,785.
    private static bool IsBox(PdfPoint[] points, PdfRect bounds)
    {
        var closed = Math.Abs(points[0].X - points[^1].X) < 0.5 && Math.Abs(points[0].Y - points[^1].Y) < 0.5;
        if (points.Length < 4 || (!closed && points.Length != 4))
        {
            return false;
        }

        var area = 0.0;
        for (var i = 0; i < points.Length; i++)
        {
            var (a, b) = (points[i], points[(i + 1) % points.Length]);
            area += a.X * b.Y - b.X * a.Y;
        }

        return bounds.Width < 0.3 || bounds.Height < 0.3 || Math.Abs(area) / 2 > 0.88 * bounds.Width * bounds.Height;
    }

    // ---- Hình ----

    private unsafe PdfImageFile? ReadImage(IntPtr page, PdfPageSize size, int index)
    {
        if (index >= FPDFPage_CountObjects(page) || FPDFPage_GetObject(page, index) is var obj && FPDFPageObj_GetType(obj) != ObjectImage)
        {
            return null;
        }

        FPDFPageObj_GetMatrix(obj, out var matrix);
        var (across, down) = (Math.Sqrt(matrix.A * matrix.A + matrix.B * matrix.B), Math.Sqrt(matrix.C * matrix.C + matrix.D * matrix.D));
        if (FPDFImageObj_GetImagePixelSize(obj, out var pixelsWide, out var pixelsHigh) == 0 || across < 0.1 || down < 0.1)
        {
            return null;
        }

        // PDFium vẽ ảnh theo cỡ đặt trên trang; phóng lên cho đủ số điểm ảnh gốc rồi mới vẽ.
        const double most = 300 / 72.0;
        var scale = (float)Math.Clamp(Math.Max(pixelsWide / across, pixelsHigh / down), 0.5, most);
        var turn = PdfiumItems.DisplayMatrix(page, size); // trang xoay thì ảnh cũng phải xoay theo
        var large = matrix.Then(new Matrix(Unit(turn.A), -Unit(turn.B), Unit(turn.C), -Unit(turn.D), 0, 0)).Then(new Matrix(scale, 0, 0, scale, 0, 0));
        FPDFPageObj_SetMatrix(obj, ref large);
        var bitmap = FPDFImageObj_GetRenderedBitmap(handle, page, obj);
        if (bitmap == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var picture = ToPng(bitmap, out var opaque);
            var upright = FPDFPage_GetRotation(page) == 0 && matrix is { A: > 0, D: > 0 } && Math.Abs(matrix.B) < 0.01 * matrix.A && Math.Abs(matrix.C) < 0.01 * matrix.D;
            return opaque && upright && Jpeg(obj) is { } jpeg && jpeg.Length < 4 * picture.Length ? new PdfImageFile(jpeg, true) : new PdfImageFile(picture, false);
        }
        finally
        {
            FPDFBitmap_Destroy(bitmap);
        }

        static float Unit(float value) => value > 0.5 ? 1 : value < -0.5 ? -1 : 0;
    }

    /// <summary>Bản nén JPEG gốc trong file, nếu Word đọc được: giữ nguyên chất lượng và không phình file.</summary>
    private static byte[]? Jpeg(IntPtr image)
    {
        if (FPDFImageObj_GetImageFilterCount(image) != 1)
        {
            return null;
        }

        var name = new byte[32];
        var length = FPDFImageObj_GetImageFilter(image, 0, name, (uint)name.Length);
        if (length != 10 || System.Text.Encoding.ASCII.GetString(name, 0, 9) != "DCTDecode")
        {
            return null;
        }

        var data = new byte[FPDFImageObj_GetImageDataRaw(image, null, 0)];
        FPDFImageObj_GetImageDataRaw(image, data, (uint)data.Length);
        return Components(data) is 1 or 3 ? data : null; // bốn màu in ấn thì Word hiện sai màu
    }

    private static int Components(byte[] jpeg)
    {
        for (var i = 2; i + 9 < jpeg.Length && jpeg[i] == 0xFF;)
        {
            var kind = jpeg[i + 1];
            if (kind is >= 0xC0 and <= 0xCF and not (0xC4 or 0xC8 or 0xCC))
            {
                return jpeg[i + 9];
            }

            i += 2 + BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(i + 2));
        }

        return 0;
    }

    private unsafe PdfImageFile? DrawArea(IntPtr page, PdfPageSize size, PdfRect area, bool withText, bool withImages, double dpi)
    {
        if (!withText || !withImages)
        {
            for (var i = FPDFPage_CountObjects(page) - 1; i >= 0; i--)
            {
                var obj = FPDFPage_GetObject(page, i);
                var kind = FPDFPageObj_GetType(obj);
                if ((kind == ObjectText && !withText || kind == ObjectImage && !withImages) && FPDFPage_RemoveObject(page, obj) != 0)
                {
                    FPDFPageObj_Destroy(obj);
                }
            }
        }

        var scale = Math.Min(dpi / 72, Math.Sqrt(MaxPixels / 2.0 / Math.Max(1, area.Width * area.Height)));
        var (width, height) = (Math.Max(1, (int)Math.Ceiling(area.Width * scale)), Math.Max(1, (int)Math.Ceiling(area.Height * scale)));
        var bitmap = FPDFBitmap_CreateEx(width, height, withText ? BitmapBgrx : BitmapBgra, IntPtr.Zero, 0);
        if (bitmap == IntPtr.Zero)
        {
            return null;
        }

        FPDFBitmap_FillRect(bitmap, 0, 0, width, height, withText ? 0xFFFFFFFF : 0x00FFFFFF); // nền trang trí để trong suốt, không che thứ khác
        FPDF_RenderPageBitmap(bitmap, page, -(int)(area.X * scale), -(int)(area.Y * scale), (int)(size.Width * scale), (int)(size.Height * scale), 0, 0);
        var picture = ToPng(bitmap, out _);
        FPDFBitmap_Destroy(bitmap);
        return new PdfImageFile(picture, false);
    }

    /// <summary>Nén thành PNG; ảnh không có chỗ trong suốt thì bỏ kênh trong suốt cho nhẹ.</summary>
    private static unsafe byte[] ToPng(IntPtr bitmap, out bool opaque)
    {
        var (width, height, stride, format) = (FPDFBitmap_GetWidth(bitmap), FPDFBitmap_GetHeight(bitmap), FPDFBitmap_GetStride(bitmap), FPDFBitmap_GetFormat(bitmap));
        var source = (byte*)FPDFBitmap_GetBuffer(bitmap);
        var step = format switch { 1 => 1, 2 => 3, _ => 4 }; // xám, BGR, còn lại là BGRx hoặc BGRA
        opaque = true;
        for (var y = 0; y < height && opaque && format is 4 or 5; y++)
        {
            for (var x = 0; x < width; x++)
            {
                if (source[(long)y * stride + x * 4 + 3] != 255)
                {
                    opaque = false;
                    break;
                }
            }
        }

        var channels = opaque ? 3 : 4;
        using var packed = new MemoryStream();
        using (var zlib = new ZLibStream(packed, CompressionLevel.Fastest, leaveOpen: true))
        {
            var (row, before, line) = (new byte[width * channels], new byte[width * channels], new byte[width * channels + 1]);
            line[0] = 2; // mỗi hàng chỉ ghi phần khác với hàng trên, nén nhỏ hơn hẳn
            for (var y = 0; y < height; y++)
            {
                var from = source + (long)y * stride;
                for (int x = 0, to = 0; x < width; x++, from += step, to += channels)
                {
                    (row[to], row[to + 1], row[to + 2]) = step == 1 ? (from[0], from[0], from[0]) : (from[2], from[1], from[0]);
                    if (channels == 4)
                    {
                        row[to + 3] = from[3];
                    }
                }

                for (var i = 0; i < row.Length; i++)
                {
                    line[i + 1] = (byte)(row[i] - before[i]);
                }

                zlib.Write(line);
                (row, before) = (before, row);
            }
        }

        using var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var head = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(head, width);
        BinaryPrimitives.WriteInt32BigEndian(head.AsSpan(4), height);
        (head[8], head[9]) = (8, (byte)(opaque ? 2 : 6));
        Chunk("IHDR"u8, head);
        Chunk("IDAT"u8, packed.GetBuffer().AsSpan(0, (int)packed.Length));
        Chunk("IEND"u8, []);
        return png.ToArray();

        void Chunk(ReadOnlySpan<byte> kind, ReadOnlySpan<byte> data)
        {
            Span<byte> number = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
            png.Write(number);
            png.Write(kind);
            png.Write(data);
            BinaryPrimitives.WriteUInt32BigEndian(number, Crc(data, Crc(kind, 0xFFFFFFFF)) ^ 0xFFFFFFFF);
            png.Write(number);
        }
    }

    private static readonly uint[] CrcTable = [.. Enumerable.Range(0, 256).Select(n =>
    {
        var value = (uint)n;
        for (var i = 0; i < 8; i++)
        {
            value = (value & 1) != 0 ? 0xEDB88320 ^ (value >> 1) : value >> 1;
        }

        return value;
    })];

    private static uint Crc(ReadOnlySpan<byte> data, uint crc)
    {
        foreach (var value in data)
        {
            crc = CrcTable[(crc ^ value) & 0xFF] ^ (crc >> 8);
        }

        return crc;
    }
}
