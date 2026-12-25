namespace PdfTricc.UI.Controls;

public static class ShadcnBuilderExtensions
{
    public static MauiAppBuilder UseShadcn(this MauiAppBuilder builder)
    {
#if WINDOWS
        Microsoft.Maui.Handlers.EntryHandler.Mapper.AppendToMapping("ShadBareEntry", (handler, view) =>
        {
            if (view is not BareEntry)
            {
                return;
            }

            var transparent = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);
            var zero = new Microsoft.UI.Xaml.Thickness(0);
            var textBox = handler.PlatformView;
            textBox.BorderThickness = zero;
            textBox.Background = transparent;
            textBox.Resources["TextControlBorderThemeThickness"] = zero;
            textBox.Resources["TextControlBorderThemeThicknessFocused"] = zero;
            textBox.Resources["TextControlBackground"] = transparent;
            textBox.Resources["TextControlBackgroundPointerOver"] = transparent;
            textBox.Resources["TextControlBackgroundFocused"] = transparent;
            textBox.Resources["TextControlBorderBrush"] = transparent;
            textBox.Resources["TextControlBorderBrushPointerOver"] = transparent;
            textBox.Resources["TextControlBorderBrushFocused"] = transparent;
            textBox.Resources["TextControlElevationBorderBrush"] = transparent;
            textBox.Resources["TextControlElevationBorderFocusedBrush"] = transparent;
        });

        // Công tắc: ẩn chữ On/Off gốc của Windows (nhãn Bật/Tắt do ShadSwitch vẽ); giữ nguyên màu mặc định của công tắc.
        Microsoft.Maui.Handlers.SwitchHandler.Mapper.AppendToMapping("ShadSwitchNoLabel", (handler, _) =>
        {
            handler.PlatformView.OnContent = null;
            handler.PlatformView.OffContent = null;
            handler.PlatformView.MinWidth = 0;
        });
#endif
        return builder;
    }
}
