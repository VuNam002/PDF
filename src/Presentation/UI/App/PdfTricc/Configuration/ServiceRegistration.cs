using PdfTricc.Application.Common.Interfaces;
using PdfTricc.Features.Conversion.Services;
using PdfTricc.Features.Editor.Services;
using PdfTricc.Features.Home.Services;
using PdfTricc.Infrastructure.Licensing;
using PdfTricc.Infrastructure.Stamps;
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
        builder.Services.AddSingleton<AppTabs>();
        builder.Services.AddSingleton<PdfTricc.Features.AiChat.Services.ExternalTools>();
        builder.Services.AddSingleton<PdfTricc.Features.AiChat.Services.ChatFiles>();
        builder.Services.AddSingleton(_ => new PdfTricc.Features.AiChat.Services.ChatStore(Path.Combine(FileSystem.AppDataDirectory, "tro-chuyen")));
        builder.Services.AddSingleton<AppNavigator>();
        builder.Services.AddSingleton<IAppNavigator>(sp => sp.GetRequiredService<AppNavigator>());
        builder.Services.AddTransient(_ => new RecoveryStore(Path.Combine(FileSystem.AppDataDirectory, "khoi-phuc")));
        builder.Services.AddSingleton(_ => new RecentFiles(Path.Combine(FileSystem.AppDataDirectory, "gan-day.json")));
        builder.Services.AddSingleton(_ => new StampLibrary(Path.Combine(FileSystem.AppDataDirectory, "con-dau")));
        builder.Services.AddSingleton<PdfOpener>();
        builder.Services.AddSingleton<PdfExporter>();
        builder.Services.AddSingleton<FileConverter>();
        builder.Services.AddSingleton<IAppInfoService, AppInfoService>();
        builder.Services.AddSingleton<ILicenseService>(sp => new LicenseService(
            sp.GetRequiredService<IDateTime>(), Path.Combine(FileSystem.AppDataDirectory, "ban-quyen.dat"), @"Software\Vu Ha Nam\PDF\License"));
        builder.Services.AddSingleton<LicenseDialog>();
        builder.Services.AddSingleton<SettingsDialog>();

        return builder;
    }

    public static MauiAppBuilder RegisterPages(this MauiAppBuilder builder)
    {
        builder.Services.AddSingleton<MainPage>();
        builder.Services.AddSingleton<MainPageViewModel>();

        builder.AddView<HomePage, HomePageViewModel>(RouteNames.Home, "Trang chủ", keepAlive: true);
        builder.AddView<ConvertPage, ConvertPageViewModel>(RouteNames.Convert, "Chuyển đổi", keepAlive: true); // đóng tab thì vẫn chuyển nốt
        builder.Services.AddTransient<EditorPageViewModel>(); // mỗi file một bộ, xem AppTabs
        builder.Services.AddTransient<WordPageViewModel>();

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
