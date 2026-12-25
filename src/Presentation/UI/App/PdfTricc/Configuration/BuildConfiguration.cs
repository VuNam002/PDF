namespace PdfTricc;

public static class BuildConfiguration
{
    public static MauiAppBuilder BuildConfig(this MauiAppBuilder builder)
    {
        var path = Path.Combine(AppContext.BaseDirectory, AppConstants.AppSettingsFileName);
        builder.Configuration.AddJsonFile(path, optional: true, reloadOnChange: false);

        var settings = builder.Configuration.GetSection(AppConstants.AppSettingsSection).Get<AppSettings>() ?? new AppSettings();
        builder.Services.AddSingleton(settings);

        return builder;
    }
}
