using PdfTricc.UI.Controls;

namespace PdfTricc;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        ConfigureInputBorders();
        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
            .UseShadcn()
            .ConfigureFonts(fonts =>
            {
                fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
                fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
                fonts.AddFont("lucide.ttf", "Lucide");
            })
            .BuildConfig()
            .RegisterLog()
            .RegisterServices()
            .RegisterPages();

#if DEBUG
        builder.Logging.AddDebug();
#endif

        return builder.Build();
    }

    /// <summary>
    /// Ô nhập liệu (Entry/Editor) trên Windows lấy màu viền và nền từ theme WinUI, không đổi theo chế độ tối của app
    /// nên viền gần như trùng nền. Gán lại màu theo giao diện hiện tại cho từng ô, và cập nhật khi đổi giao diện.
    /// </summary>
    private static void ConfigureInputBorders()
    {
#if WINDOWS
        Microsoft.Maui.Handlers.EntryHandler.Mapper.AppendToMapping("ShadInputBorder", (handler, view) =>
        {
            // BareEntry nằm trong khung có sẵn nền và viền; tô thêm ở đây thì màu viền tràn ra cả nền ô.
            if (view is not PdfTricc.UI.Controls.BareEntry)
            {
                ApplyInputColors(handler.PlatformView);
                ThinBorder(handler.PlatformView);
            }
        });
        Microsoft.Maui.Handlers.EditorHandler.Mapper.AppendToMapping("ShadInputBorder", (handler, view) =>
        {
            ApplyInputColors(handler.PlatformView);
            if (view is not PdfTricc.UI.Controls.BareTextarea)
            {
                ThinBorder(handler.PlatformView);
            }
        });
#endif
    }

#if WINDOWS
    // Viền ô nhập mỏng bằng các viền khác, kể cả lúc đang gõ (Windows vốn kẻ đậm cạnh dưới).
    private static void ThinBorder(Microsoft.UI.Xaml.Controls.TextBox box)
    {
        var thin = new Microsoft.UI.Xaml.Thickness(PdfTricc.UI.Themes.ShadTheme.Hairline);
        box.Resources["TextControlBorderThemeThickness"] = thin;
        box.Resources["TextControlBorderThemeThicknessFocused"] = thin;
        box.BorderThickness = thin;
    }

    private static void ApplyInputColors(Microsoft.UI.Xaml.Controls.TextBox box)
    {
        Apply(box);
        if (box.Tag is "shad-input")
        {
            return;
        }

        box.Tag = "shad-input";
        void OnChanged(object? s, AppThemeChangedEventArgs e) => box.DispatcherQueue.TryEnqueue(() => Apply(box));
        if (Microsoft.Maui.Controls.Application.Current is { } app)
        {
            app.RequestedThemeChanged += OnChanged;
            box.Unloaded += (_, _) => app.RequestedThemeChanged -= OnChanged;
            box.Loaded += (_, _) =>
            {
                app.RequestedThemeChanged -= OnChanged;
                app.RequestedThemeChanged += OnChanged;
                Apply(box);
            };
        }

    }

    private static void Apply(Microsoft.UI.Xaml.Controls.TextBox box)
    {
        try
        {
            var dark = PdfTricc.UI.Themes.ShadTheme.IsDark;
            var border = dark ? "#484C54" : "#CCD2DA";
            var hover = dark ? "#7C7C7C" : "#8E8E8E";
            var focus = dark ? "#378EF0" : "#0265DC";
            var back = dark ? "#1D1D1D" : "#FFFFFF";

            foreach (var key in new[] { "TextControlBorderBrush", "TextControlElevationBorderBrush" })
            {
                SetBrush(box, key, border);
            }

            SetBrush(box, "TextControlBorderBrushPointerOver", hover);
            SetBrush(box, "TextControlBorderBrushFocused", focus);
            SetBrush(box, "TextControlElevationBorderFocusedBrush", focus);
            foreach (var key in new[] { "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused" })
            {
                SetBrush(box, key, back);
            }

            SetBrush(box, "ShadBorderBrush", border);
            box.BorderBrush = (Microsoft.UI.Xaml.Media.Brush)box.Resources["ShadBorderBrush"];
        }
        catch (System.Runtime.InteropServices.COMException ex)
        {
            // Giao diện của ô nhập chỉ là trang trí: không để lỗi WinUI làm sập ứng dụng.
            System.Diagnostics.Debug.WriteLine($"Không áp được màu ô nhập: {ex.Message}");
        }
    }

    // Lần đầu thêm brush riêng cho từng khoá; các lần sau chỉ đổi màu của brush đã có.
    // Gán lại một khoá đã dùng trong ResourceDictionary khi ô đã hiển thị sẽ ném COMException 0x800F0902.
    private static void SetBrush(Microsoft.UI.Xaml.Controls.TextBox box, string key, string hex)
    {
        var color = Microsoft.UI.ColorHelper.FromArgb(255, Convert.ToByte(hex[1..3], 16), Convert.ToByte(hex[3..5], 16), Convert.ToByte(hex[5..7], 16));
        if (box.Resources.TryGetValue(key, out var existing) && existing is Microsoft.UI.Xaml.Media.SolidColorBrush brush)
        {
            brush.Color = color;
            return;
        }

        box.Resources[key] = new Microsoft.UI.Xaml.Media.SolidColorBrush(color);
    }
#endif
}
