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

    public static async Task<PdfPicture> LoadAsync(string path)
    {
        using var file = File.OpenRead(path);
        using var stream = file.AsRandomAccessStream();
        return await LoadAsync(stream);
    }

    public static async Task<PdfPicture> LoadAsync(IRandomAccessStream stream)
    {
        var decoder = await BitmapDecoder.CreateAsync(stream);
        var scale = Math.Min(1, (double)MaxSide / Math.Max(decoder.PixelWidth, decoder.PixelHeight));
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
        var isPhoto = decoder.DecoderInformation.CodecId == BitmapDecoder.JpegDecoderId && width * height > PhotoPixels;
        return isPhoto ? picture with { Jpeg = await EncodeAsync(pixels, width, height, jpeg: true, dpi) } : picture;
    }

    /// <summary>Đổi ảnh BMP của một trang ra PNG hoặc JPEG.</summary>
    public static async Task<byte[]> FromBmpAsync(byte[] bmp, bool jpeg, double dpi)
    {
        var (start, width, height) = (BitConverter.ToInt32(bmp, 10), BitConverter.ToInt32(bmp, 18), Math.Abs(BitConverter.ToInt32(bmp, 22)));
        return await EncodeAsync(bmp[start..], (uint)width, (uint)height, jpeg, dpi);
    }

    private static async Task<byte[]> EncodeAsync(byte[] pixels, uint width, uint height, bool jpeg, double dpi)
    {
        using var output = new InMemoryRandomAccessStream();
        var encoder = jpeg
            ? await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, output, new BitmapPropertySet { ["ImageQuality"] = new BitmapTypedValue(0.9f, global::Windows.Foundation.PropertyType.Single) })
            : await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, output);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, width, height, dpi, dpi, pixels);
        await encoder.FlushAsync();
        var result = new byte[output.Size];
        output.Seek(0);
        await output.ReadAsync(result.AsBuffer(), (uint)result.Length, InputStreamOptions.None);
        return result;
    }
}
#endif
