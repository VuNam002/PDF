namespace PdfTricc.Features.Settings.Pages;

/// <summary>Trang Cài đặt: đổi giao diện sáng/tối, xem phiên bản và mở thư mục nhật ký.</summary>
public sealed partial class SettingsPageViewModel : BaseViewModel
{
    public const string ThemeKey = "app.theme";
    public const string Light = "Sáng";
    public const string Dark = "Tối";
    public const string System = "Theo hệ thống";

    private readonly IAppInfoService _appInfo;

    public SettingsPageViewModel(IAppNavigator appNavigator, IAppInfoService appInfo)
        : base(appNavigator)
    {
        _appInfo = appInfo;
        Title = "Cài đặt";
        _selectedTheme = FromKey(Preferences.Default.Get(ThemeKey, "System"));
    }

    public string Version => _appInfo.Version;

    [ObservableProperty]
    private string _selectedTheme;

    partial void OnSelectedThemeChanged(string value)
    {
        var key = value == Light ? "Light" : value == Dark ? "Dark" : "System";
        Preferences.Default.Set(ThemeKey, key);
        Apply(key);
    }

    /// <summary>Áp dụng giao diện đã lưu khi mở ứng dụng.</summary>
    public static void ApplySaved() => Apply(Preferences.Default.Get(ThemeKey, "System"));

    private static void Apply(string key)
    {
        if (Microsoft.Maui.Controls.Application.Current is { } app)
        {
            app.UserAppTheme = key switch { "Light" => AppTheme.Light, "Dark" => AppTheme.Dark, _ => AppTheme.Unspecified };
        }
    }

    private static string FromKey(string key) => key switch { "Light" => Light, "Dark" => Dark, _ => System };

    [RelayCommand]
    private void SelectTheme(string theme) => SelectedTheme = theme;

    [RelayCommand]
    private void OpenLogFolder() => _appInfo.OpenLogFolder();
}
