using PdfTricc.Application.Common.Models;
using PdfTricc.Features.Editor.Services;
using PdfTricc.Features.Editor.Views;
using PdfTricc.Infrastructure.Stamps;

namespace PdfTricc.Features.Editor.Pages;

/// <summary>Con dấu tự tạo và dấu có sẵn: chọn dấu rồi bấm vào trang để đóng. Dấu là một hình nên kéo, đổi cỡ, xoá, hoàn tác như hình chèn.</summary>
public sealed partial class EditorPageViewModel
{
    private const double PictureSide = 130; // khoảng 4,5 cm; ảnh chụp thường ghi cỡ rất lớn

    private PdfPicture? _stamp; // dấu đang cầm, chờ bấm vào trang

    public StampLibrary Stamps => stamps;

    public Task CreateStampAsync() => WithStampsAsync(async () =>
    {
        if (await StampDialog.ShowAsync(stamps, engine.FontFamilies) is { } made)
        {
            await HoldStampAsync(made.Stamp, made.Picture);
        }
    });

    public Task ManageStampsAsync() => WithStampsAsync(() => StampManagerDialog.ShowAsync(stamps, engine.FontFamilies));

    public Task UseStampAsync(CustomStamp stamp) => WithStampsAsync(async () => await HoldStampAsync(stamp, await StampPictures.DrawAsync(stamps, stamp, StampRenderer.PrintScale)));

    private async Task WithStampsAsync(Func<Task> work)
    {
        if (!IsBusy && CanEdit && await CommitTextAsync())
        {
            await RunBusyAsync(work, "Không dùng được con dấu");
        }
    }

    private async Task HoldStampAsync(CustomStamp stamp, PdfPicture picture)
    {
        if (stamp.IsPicture && !await AgreeSignatureNoticeAsync())
        {
            return;
        }

        Selection = null;
        Snippet = null;
        _stamp = stamp.IsPicture ? ToStampSize(picture) : picture;
        Tool = EditorTool.Stamp;
    }

    private static PdfPicture ToStampSize(PdfPicture picture)
    {
        var scale = Math.Min(1, PictureSide / Math.Max(picture.Bounds.Width, picture.Bounds.Height));
        return picture with { Bounds = new PdfRect(0, 0, picture.Bounds.Width * scale, picture.Bounds.Height * scale) };
    }

    /// <summary>Đóng dấu đang cầm, tâm dấu ở chỗ vừa bấm.</summary>
    public Task PlaceStampAsync(int page) => _stamp is not { } picture || IsBusy ? Task.CompletedTask : RunBusyAsync(() => PlacePictureAsync(picture, page), "Không đóng được dấu");
}
