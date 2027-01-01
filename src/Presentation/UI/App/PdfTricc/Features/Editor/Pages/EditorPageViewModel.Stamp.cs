using PdfTricc.Application.Common.Models;
using PdfTricc.Features.Editor.Services;
using PdfTricc.Features.Editor.Views;
using PdfTricc.UI.Controls;

namespace PdfTricc.Features.Editor.Pages;

/// <summary>Đặt chữ ký, con dấu từ ảnh trên máy: chọn ảnh, tách nền, rồi bấm vào trang. Đặt xong là một hình, kéo, đổi cỡ, hoàn tác như hình chèn.</summary>
public sealed partial class EditorPageViewModel
{
    private const double StampSide = 130; // khoảng 4,5 cm; ảnh chụp thường ghi cỡ rất lớn
    private const int StampLevel = 40;

    private PdfPicture? _stamp; // đang cầm, chờ bấm vào trang

    public async Task ImportStampAsync()
    {
        if (IsBusy || !CanEdit || !await CommitTextAsync() || await PickPictureFileAsync("Chọn ảnh chữ ký hoặc con dấu") is not { } file)
        {
            return;
        }

        await RunBusyAsync(async () =>
        {
            if (!await AgreeSignatureNoticeAsync())
            {
                return;
            }

            // Bỏ bản nén JPEG: nó còn nguyên nền giấy.
            var original = await ImageFiles.LoadAsync(file.FullPath) with { Jpeg = null };
            var keep = new ShadCheckbox { Text = "Lưu lại để dùng lần sau", IsChecked = true };
            if (await SignatureDialog.ShowAsync(original, "Đặt vào trang", await Task.Run(() => IsCutOut(original)) ? 0 : StampLevel, keep) is not { } picture)
            {
                return;
            }

            picture = ToStampSize(picture);
            HoldStamp(picture);
            if (keep.IsChecked)
            {
                await SavedStamps.SaveAsync(picture);
            }
        }, "Không dùng được ảnh này");
    }

    public async Task UseStampAsync(string file)
    {
        if (!IsBusy && CanEdit && await CommitTextAsync())
        {
            await RunBusyAsync(async () =>
            {
                if (await AgreeSignatureNoticeAsync())
                {
                    HoldStamp(await ImageFiles.LoadAsync(file));
                }
            }, "Không dùng được chữ ký, dấu này");
        }
    }

    public async Task DeleteStampAsync(string file)
    {
        if (!IsBusy && await AppNavigator.ConfirmAsync("Xoá chữ ký, dấu đã lưu?", "Các trang đã đặt chữ ký, dấu này không bị ảnh hưởng.", "Xoá"))
        {
            await RunBusyAsync(() => Task.Run(() => SavedStamps.Delete(file)), "Không xoá được");
        }
    }

    /// <summary>Đặt chữ ký, dấu đang cầm, tâm ở chỗ vừa bấm.</summary>
    public Task PlaceStampAsync(int page) => _stamp is not { } picture || IsBusy ? Task.CompletedTask : RunBusyAsync(async () =>
    {
        await PlacePictureAsync(picture, page);
        if (Tool != EditorTool.Stamp)
        {
            _stamp = null;
        }
    }, "Không đặt được chữ ký, dấu");

    private void HoldStamp(PdfPicture picture)
    {
        Selection = null;
        Snippet = null;
        _stamp = picture;
        Tool = EditorTool.Stamp;
    }

    private static PdfPicture ToStampSize(PdfPicture picture)
    {
        var scale = Math.Min(1, StampSide / Math.Max(picture.Bounds.Width, picture.Bounds.Height));
        return picture with { Bounds = new PdfRect(0, 0, picture.Bounds.Width * scale, picture.Bounds.Height * scale) };
    }

    /// <summary>Ảnh đã có nền trong suốt sẵn thì không cần tách nữa, kẻo nhạt nét.</summary>
    private static bool IsCutOut(PdfPicture picture)
    {
        var clear = 0;
        for (var i = 3; i < picture.Pixels.Length; i += 4)
        {
            clear += picture.Pixels[i] < 128 ? 1 : 0;
        }

        return clear > picture.Width * picture.Height / 20;
    }
}
