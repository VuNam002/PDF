#if WINDOWS
namespace PdfTricc.Features.Editor.Services;

internal static class FolderDialog
{
    /// <summary>Thư mục người dùng chọn, null nếu huỷ.</summary>
    public static async Task<string?> ShowAsync()
    {
        var picker = new global::Windows.Storage.Pickers.FolderPicker();
        picker.FileTypeFilter.Add("*");
        if (Microsoft.Maui.Controls.Application.Current?.Windows.FirstOrDefault()?.Handler?.PlatformView is Microsoft.UI.Xaml.Window window)
        {
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(window));
        }

        return (await picker.PickSingleFolderAsync())?.Path;
    }
}
#endif
