#if WINDOWS
using Microsoft.UI.Windowing;

namespace PdfTricc.Features.Editor.Services;

/// <summary>Cho cửa sổ chiếm cả màn hình rồi trả về như cũ.</summary>
internal static class FullScreen
{
    private static AppWindow? Window =>
        (Microsoft.Maui.Controls.Application.Current?.Windows.FirstOrDefault()?.Handler?.PlatformView as Microsoft.UI.Xaml.Window)?.AppWindow;

    public static bool IsOn => Window?.Presenter.Kind == AppWindowPresenterKind.FullScreen;

    public static void Set(bool on)
    {
        if (on != IsOn)
        {
            Window?.SetPresenter(on ? AppWindowPresenterKind.FullScreen : AppWindowPresenterKind.Default);
        }
    }

    public static void Toggle() => Set(!IsOn);
}
#endif
