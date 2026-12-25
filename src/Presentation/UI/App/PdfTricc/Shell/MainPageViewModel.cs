namespace PdfTricc;

public sealed partial class MainPageViewModel : BaseViewModel
{
    private readonly IAppInfoService _appInfo;

    public MainPageViewModel(IAppNavigator appNavigator, IAppInfoService appInfo)
        : base(appNavigator)
    {
        _appInfo = appInfo;
        Title = AppConstants.AppName;
        StatusText = "Sẵn sàng";
    }

    public string Version => $"v{_appInfo.Version}";

    [RelayCommand]
    private void ToggleTheme()
    {
        var app = Microsoft.Maui.Controls.Application.Current;
        if (app is not null)
        {
            app.UserAppTheme = app.RequestedTheme == AppTheme.Dark ? AppTheme.Light : AppTheme.Dark;
        }
    }

    [ObservableProperty]
    private string _statusText = string.Empty;

    [RelayCommand]
    private void SetTheme(string theme)
    {
        if (Microsoft.Maui.Controls.Application.Current is null)
        {
            return;
        }

        Microsoft.Maui.Controls.Application.Current.UserAppTheme = theme switch
        {
            "Light" => AppTheme.Light,
            "Dark" => AppTheme.Dark,
            _ => AppTheme.Unspecified
        };
    }

    [RelayCommand]
    private Task OpenSettingsAsync() => AppNavigator.NavigateAsync(RouteNames.Settings);

    [RelayCommand]
    private void OpenLogFolder() => _appInfo.OpenLogFolder();

    [RelayCommand]
    private Task AboutAsync() =>
        AppNavigator.ShowAlertAsync(AppConstants.AppName, $"Phiên bản {_appInfo.Version}", "Đóng");

    [RelayCommand]
    private void Exit() => Microsoft.Maui.Controls.Application.Current?.Quit();
}
