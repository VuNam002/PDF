using PdfTricc.Application.Common.Models;
using PdfTricc.Infrastructure.Stamps;

namespace PdfTricc.Features.Editor.Services;

/// <summary>Hình của con dấu, dù là dấu chữ hay dấu ảnh.</summary>
internal static class StampPictures
{
    private const int ThumbPixels = 300; // hình nhỏ đọc ở cỡ nhỏ cho nhẹ bộ nhớ

    public static async Task<PdfPicture> DrawAsync(StampLibrary library, CustomStamp stamp, double scale, int? maxSide = null)
    {
        if (!stamp.IsPicture)
        {
            return await Task.Run(() => StampRenderer.Draw(stamp, DateTime.Now, scale));
        }

        using var stream = new MemoryStream(await Task.Run(() => library.ReadPicture(stamp)));
        return maxSide is { } side ? await ImageFiles.LoadAsync(stream.AsRandomAccessStream(), side) : await ImageFiles.LoadAsync(stream.AsRandomAccessStream());
    }

    public static async Task<ImageSource> ToImageAsync(PdfPicture picture)
    {
        var png = await ImageFiles.ToPngAsync(picture);
        return ImageSource.FromStream(() => new MemoryStream(png));
    }

    /// <summary>Ảnh đã có nền trong suốt sẵn thì không cần tách nữa, kẻo nhạt nét.</summary>
    public static bool IsCutOut(PdfPicture picture)
    {
        var clear = 0;
        for (var i = 3; i < picture.Pixels.Length; i += 4)
        {
            clear += picture.Pixels[i] < 128 ? 1 : 0;
        }

        return clear > picture.Width * picture.Height / 20;
    }

    /// <summary>Hình nhỏ trên nền giấy trắng; hiện dần khi vẽ xong. Không vẽ được thì để trống.</summary>
    public static View Thumbnail(StampLibrary library, CustomStamp stamp, double width, double height)
    {
        var image = new Image { Aspect = Aspect.AspectFit, WidthRequest = width, HeightRequest = height, InputTransparent = true };
        LoadAsync().FireAndForget();
        return image;

        async Task LoadAsync()
        {
            try
            {
                image.Source = await ToImageAsync(await DrawAsync(library, stamp, StampRenderer.PreviewScale, ThumbPixels));
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Không vẽ được con dấu");
            }
        }
    }
}
