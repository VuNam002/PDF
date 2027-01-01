#if WINDOWS
using System.Runtime.InteropServices.WindowsRuntime;
using PdfTricc.Application.Common.Models;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace PdfTricc.Features.Editor.Services;

/// <summary>Đọc ảnh để chèn vào trang, và ghi trang ra ảnh.</summary>
internal static class ImageFiles
{
    private const int MaxSide = 2400; // đủ nét khi in cả trang A4, mà file không phình to
    private const int PhotoPixels = 100_000;
    private const int LargePixels = 1_000_000;

    /// <param name="maxSide">Ảnh lớn hơn thì thu lại; cỡ trên giấy vẫn giữ nguyên.</param>
    public static async Task<PdfPicture> LoadAsync(string path, int maxSide = MaxSide)
    {
        using var file = File.OpenRead(path);
        using var stream = file.AsRandomAccessStream();
        return await LoadAsync(stream, maxSide);
    }

    public static async Task<PdfPicture> LoadAsync(IRandomAccessStream stream, int maxSide = MaxSide)
    {
        var decoder = await BitmapDecoder.CreateAsync(stream);
        return await LoadAsync(decoder, decoder.DecoderInformation.CodecId == BitmapDecoder.JpegDecoderId, maxSide);
    }

    /// <summary>Mỗi ảnh trong file thành một trang PDF (TIFF từ máy scan có nhiều trang). <see cref="PdfPicture.Bounds"/> là cỡ trang.</summary>
    public static async Task<IReadOnlyList<PdfPicture>> LoadPagesAsync(string path)
    {
        using var file = File.OpenRead(path);
        using var stream = file.AsRandomAccessStream();
        var decoder = await BitmapDecoder.CreateAsync(stream);
        var isJpeg = decoder.DecoderInformation.CodecId == BitmapDecoder.JpegDecoderId;
        var many = decoder.DecoderInformation.CodecId == BitmapDecoder.TiffDecoderId; // ảnh GIF động thì chỉ lấy hình đầu
        var pages = new List<PdfPicture>();
        for (var i = 0u; i < (many ? decoder.FrameCount : 1); i++)
        {
            var frame = await decoder.GetFrameAsync(i);
            var picture = OnPaper(await LoadAsync(frame, isJpeg));

            // Ảnh lớn thì giữ bản nén thôi, kẻo vài chục trang là đầy bộ nhớ.
            if (picture.Jpeg is null && picture.Width * picture.Height > LargePixels)
            {
                OnWhite(picture.Pixels);
                picture = picture with { Jpeg = await EncodeAsync(picture.Pixels, (uint)picture.Width, (uint)picture.Height, jpeg: true, 96) };
            }

            pages.Add(picture.Jpeg is null ? picture : picture with { Pixels = [] });
        }

        return pages;
    }

    /// <summary>Ảnh scan ghi đúng độ nét thì giữ cỡ thật; ảnh chụp thì cho vừa khổ A4, đứng hoặc nằm theo ảnh.</summary>
    private static PdfPicture OnPaper(PdfPicture picture)
    {
        var bounds = picture.Bounds;
        var longest = Math.Max(bounds.Width, bounds.Height);
        if (longest is >= 200 and <= 1200 && Math.Max(picture.Width, picture.Height) / longest * 72 >= 100)
        {
            return picture;
        }

        const double a4Short = 595.276, a4Long = 841.89;
        var scale = bounds.Width > bounds.Height ? Math.Min(a4Long / bounds.Width, a4Short / bounds.Height) : Math.Min(a4Short / bounds.Width, a4Long / bounds.Height);
        return picture with { Bounds = new PdfRect(0, 0, bounds.Width * scale, bounds.Height * scale) };
    }

    // JPEG không có trong suốt: phần trong suốt phải thành màu giấy chứ không phải màu đen.
    private static void OnWhite(byte[] pixels)
    {
        for (var i = 0; i < pixels.Length; i += 4)
        {
            var alpha = pixels[i + 3];
            for (var c = 0; c < 3 && alpha < 255; c++)
            {
                pixels[i + c] = (byte)((pixels[i + c] * alpha + 255 * (255 - alpha)) / 255);
            }
        }
    }

    private static async Task<PdfPicture> LoadAsync(IBitmapFrame decoder, bool isJpeg, int maxSide = MaxSide)
    {
        var scale = Math.Min(1, (double)maxSide / Math.Max(decoder.PixelWidth, decoder.PixelHeight));
        var (width, height) = ((uint)Math.Max(1, decoder.PixelWidth * scale), (uint)Math.Max(1, decoder.PixelHeight * scale));
        var data = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight,
            new BitmapTransform { ScaledWidth = width, ScaledHeight = height, InterpolationMode = BitmapInterpolationMode.Fant },
            ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb);
        if (decoder.OrientedPixelWidth != decoder.PixelWidth)
        {
            (width, height) = (height, width); // ảnh chụp đứng bằng điện thoại
        }

        var pixels = data.DetachPixelData();
        var dpi = decoder.DpiX is > 30 and < 1200 ? decoder.DpiX : 96;
        var bounds = new PdfRect(0, 0, width / scale * 72 / dpi, height / scale * 72 / dpi);
        var picture = new PdfPicture((int)width, (int)height, pixels, bounds);
        var isPhoto = isJpeg && width * height > PhotoPixels;
        return isPhoto ? picture with { Jpeg = await EncodeAsync(pixels, width, height, jpeg: true, dpi) } : picture;
    }

    /// <summary>JPEG nhỏ gọn để gửi cho trợ lý AI; to hơn nữa thì các hãng cũng tự thu lại.</summary>
    public static async Task<byte[]> ToSmallJpegAsync(IRandomAccessStream stream)
    {
        const double side = 1568;
        var decoder = await BitmapDecoder.CreateAsync(stream);
        var scale = Math.Min(1, side / Math.Max(decoder.PixelWidth, decoder.PixelHeight));
        var (width, height) = ((uint)Math.Max(1, decoder.PixelWidth * scale), (uint)Math.Max(1, decoder.PixelHeight * scale));
        var data = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight,
            new BitmapTransform { ScaledWidth = width, ScaledHeight = height, InterpolationMode = BitmapInterpolationMode.Fant },
            ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb);
        var pixels = data.DetachPixelData();
        OnWhite(pixels);
        return decoder.OrientedPixelWidth != decoder.PixelWidth ? await EncodeAsync(pixels, height, width, jpeg: true, 96) : await EncodeAsync(pixels, width, height, jpeg: true, 96);
    }

    /// <summary>Số điểm ảnh ngang, dọc của một ảnh PNG, JPEG…</summary>
    public static async Task<(double Width, double Height)> SizeAsync(byte[] image)
    {
        using var stream = new MemoryStream(image).AsRandomAccessStream();
        var decoder = await BitmapDecoder.CreateAsync(stream);
        return (decoder.OrientedPixelWidth, decoder.OrientedPixelHeight);
    }

    /// <summary>PNG giữ nguyên phần trong suốt và cỡ thật của hình.</summary>
    public static Task<byte[]> ToPngAsync(PdfPicture picture) =>
        EncodeAsync(picture.Pixels, (uint)picture.Width, (uint)picture.Height, jpeg: false, picture.Width * 72 / picture.Bounds.Width, BitmapAlphaMode.Straight);

    /// <summary>Đổi ảnh BMP của một trang ra PNG hoặc JPEG.</summary>
    public static async Task<byte[]> FromBmpAsync(byte[] bmp, bool jpeg, double dpi)
    {
        var (start, width, height) = (BitConverter.ToInt32(bmp, 10), BitConverter.ToInt32(bmp, 18), Math.Abs(BitConverter.ToInt32(bmp, 22)));
        return await EncodeAsync(bmp[start..], (uint)width, (uint)height, jpeg, dpi);
    }

    private static async Task<byte[]> EncodeAsync(byte[] pixels, uint width, uint height, bool jpeg, double dpi, BitmapAlphaMode alpha = BitmapAlphaMode.Ignore)
    {
        using var output = new InMemoryRandomAccessStream();
        var encoder = jpeg
            ? await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, output, new BitmapPropertySet { ["ImageQuality"] = new BitmapTypedValue(0.9f, global::Windows.Foundation.PropertyType.Single) })
            : await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, output);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, alpha, width, height, dpi, dpi, pixels);
        await encoder.FlushAsync();
        var result = new byte[output.Size];
        output.Seek(0);
        await output.ReadAsync(result.AsBuffer(), (uint)result.Length, InputStreamOptions.None);
        return result;
    }
}
#endif
