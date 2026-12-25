using PdfTricc.Features.Editor.Services;
using PdfTricc.Features.Home.Services;
using PdfTricc.UI.Controls;

namespace PdfTricc;

public static class ServiceRegistration
{
    public static MauiAppBuilder RegisterServices(this MauiAppBuilder builder)
    {
        builder.Services
            .AddApplicationServices()
            .AddInfrastructureServices(builder.Configuration);

        builder.Services.AddSingleton<IToastService, ToastService>();
        builder.Services.AddSingleton<NavigationRoutes>();
        builder.Services.AddSingleton<AppNavigator>();
        builder.Services.AddSingleton<IAppNavigator>(sp => sp.GetRequiredService<AppNavigator>());
        builder.Services.AddSingleton(_ => new RecoveryStore(Path.Combine(FileSystem.AppDataDirectory, "khoi-phuc")));
        builder.Services.AddSingleton(_ => new RecentFiles(Path.Combine(FileSystem.AppDataDirectory, "gan-day.json")));
        builder.Services.AddSingleton<PdfOpener>();
        builder.Services.AddSingleton<PdfExporter>();
        builder.Services.AddSingleton<IAppInfoService, AppInfoService>();

        return builder;
    }

    public static MauiAppBuilder RegisterPages(this MauiAppBuilder builder)
    {
        builder.Services.AddSingleton<MainPage>();
        builder.Services.AddSingleton<MainPageViewModel>();

        builder.AddView<HomePage, HomePageViewModel>(RouteNames.Home, "Trang chủ", keepAlive: true);
        builder.AddView<EditorPage, EditorPageViewModel>(RouteNames.Editor, "Chỉnh sửa PDF", keepAlive: true);
        builder.AddView<SettingsPage, SettingsPageViewModel>(RouteNames.Settings, "Cài đặt");

        return builder;
    }

    private static void AddView<TView, TViewModel>(this MauiAppBuilder builder, string route, string title, bool keepAlive = false)
        where TView : View
        where TViewModel : class
    {
        // keepAlive: giữ nguyên một trang/ViewModel suốt phiên để chuyển màn hình không mất dữ liệu đã nhập.
        if (keepAlive)
        {
            builder.Services.AddSingleton<TViewModel>();
            builder.Services.AddSingleton<TView>();
        }
        else
        {
            builder.Services.AddTransient<TViewModel>();
            builder.Services.AddTransient<TView>();
        }

        builder.Services.AddSingleton<RouteRegistration>(new RouteRegistration(route, title, typeof(TView)));
    }
}

public sealed record RouteRegistration(string Route, string Title, Type ViewType);
