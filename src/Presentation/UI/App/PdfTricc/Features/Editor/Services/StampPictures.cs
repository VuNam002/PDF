using PdfTricc.Application.Common.Models;
using PdfTricc.Infrastructure.Stamps;

namespace PdfTricc.Features.Editor.Services;

/// <summary>Hình của con dấu, dù là dấu chữ hay dấu ảnh.</summary>
internal static class StampPictures
{
    public static async Task<PdfPicture> DrawAsync(StampLibrary library, CustomStamp stamp, double scale)
    {
        if (!stamp.IsPicture)
        {
            return await Task.Run(() => StampRenderer.Draw(stamp, DateTime.Now, scale));
        }

        using var stream = new MemoryStream(await Task.Run(() => library.ReadPicture(stamp)));
        return await ImageFiles.LoadAsync(stream.AsRandomAccessStream());
    }

    public static async Task<ImageSource> ToImageAsync(PdfPicture picture)
    {
        var png = await ImageFiles.ToPngAsync(picture);
        return ImageSource.FromStream(() => new MemoryStream(png));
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
                image.Source = await ToImageAsync(await DrawAsync(library, stamp, StampRenderer.PreviewScale));
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Không vẽ được con dấu");
            }
        }
    }
}
