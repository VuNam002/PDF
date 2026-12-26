namespace PdfTricc.Features.Settings.Services;

/// <summary>Giao diện sáng, tối hoặc theo Windows; nhớ cho lần mở sau.</summary>
internal static class ThemeSetting
{
    private const string Key = "app.theme";

    public static AppTheme Current
    {
        get => Preferences.Default.Get(Key, "System") switch { "Light" => AppTheme.Light, "Dark" => AppTheme.Dark, _ => AppTheme.Unspecified };
        set
        {
            Preferences.Default.Set(Key, value switch { AppTheme.Light => "Light", AppTheme.Dark => "Dark", _ => "System" });
            Apply();
        }
    }

    /// <summary>Áp dụng giao diện đã lưu.</summary>
    public static void Apply()
    {
        if (Microsoft.Maui.Controls.Application.Current is { } app)
        {
            app.UserAppTheme = Current;
        }
    }
}
