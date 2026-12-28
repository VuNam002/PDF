#if WINDOWS
using System.Runtime.InteropServices.WindowsRuntime;
using PdfTricc.Application.Common.Interfaces;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace PdfTricc.Features.Editor.Services;

/// <summary>Nén JPEG bằng bộ mã hoá có sẵn của Windows.</summary>
public sealed class JpegEncoder : IJpegEncoder
{
    public byte[] Encode(byte[] pixels, int width, int height, bool isGray, double quality) =>
        EncodeAsync(pixels, (uint)width, (uint)height, isGray, quality).GetAwaiter().GetResult(); // luôn được gọi ở luồng nền

    private static async Task<byte[]> EncodeAsync(byte[] pixels, uint width, uint height, bool isGray, double quality)
    {
        using var output = new InMemoryRandomAccessStream();
        var options = new BitmapPropertySet { ["ImageQuality"] = new BitmapTypedValue((float)quality, PropertyType.Single) };
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, output, options).AsTask().ConfigureAwait(false);
        encoder.SetPixelData(isGray ? BitmapPixelFormat.Gray8 : BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, width, height, 96, 96, pixels);
        await encoder.FlushAsync().AsTask().ConfigureAwait(false);
        var result = new byte[output.Size];
        output.Seek(0);
        await output.ReadAsync(result.AsBuffer(), (uint)result.Length, InputStreamOptions.None).AsTask().ConfigureAwait(false);
        return result;
    }
}
#endif
