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

        Microsoft.Maui.Handlers.EditorHandler.Mapper.AppendToMapping("ShadBareTextarea", (handler, view) =>
        {
            if (view is not BareTextarea)
            {
                return;
            }

            // Chỉ bỏ VIỀN gốc của Windows; giữ nguyên nền do MAUI đặt (BackgroundColor),
            // tránh quirk ô Editor rỗng/đang focus bị tô màu accent (xanh) khi nền để trong suốt.
            var transparent = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);
            var zero = new Microsoft.UI.Xaml.Thickness(0);
            var textBox = handler.PlatformView;
            textBox.BorderThickness = zero;
            textBox.Resources["TextControlBorderThemeThickness"] = zero;
            textBox.Resources["TextControlBorderThemeThicknessFocused"] = zero;
            textBox.Resources["TextControlBorderBrush"] = transparent;
            textBox.Resources["TextControlBorderBrushPointerOver"] = transparent;
            textBox.Resources["TextControlBorderBrushFocused"] = transparent;
            textBox.Resources["TextControlElevationBorderBrush"] = transparent;
            textBox.Resources["TextControlElevationBorderFocusedBrush"] = transparent;
        });

        // MAUI vẽ viền Border xong mới dịch cả hình đi nửa độ dày nét, nên viền một điểm ảnh nhoè thành hai điểm nhạt màu.
        // Đặt nét đúng chỗ ngay từ lúc vẽ rồi bỏ bước dịch: mọi khung sắc nét như viền trong menu chuột phải của màn Word.
        // Khung không khai báo StrokeShape thì được tạo ở đây một hình riêng, bo góc 6. Đừng đưa hình này vào kiểu mặc định trong ShadcnTheme.xaml:
        // mọi khung sẽ dùng chung MỘT hình, khung không viền đặt độ dày về 0, khung có viền đặt lại, hai bên sửa qua sửa lại mãi nên treo app và đầy bộ nhớ.
        foreach (var key in new[] { nameof(Border.StrokeShape), nameof(Border.StrokeThickness) })
        {
            Microsoft.Maui.Handlers.BorderHandler.Mapper.PrependToMapping(key, (handler, view) =>
            {
                if (view is Border plain && !plain.IsSet(Border.StrokeShapeProperty))
                {
                    plain.StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 6 };
                }

                if (view is Border { StrokeShape: Microsoft.Maui.Controls.Shapes.Shape shape } border && shape.StrokeThickness != border.StrokeThickness)
                {
                    shape.StrokeThickness = border.StrokeThickness;
                }

                if (handler.PlatformView.Children.OfType<Microsoft.UI.Xaml.Shapes.Path>().FirstOrDefault() is { Tag: null } path)
                {
                    path.Tag = "shad-border";
                    path.RenderTransform = null;
                    path.RegisterPropertyChangedCallback(Microsoft.UI.Xaml.UIElement.RenderTransformProperty, (_, _) =>
                    {
                        if (path.RenderTransform is not null)
                        {
                            path.RenderTransform = null;
                        }
                    });
                }
            });
        }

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
