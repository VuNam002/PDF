namespace PdfTricc;

public static class LogConfiguration
{
    public static MauiAppBuilder RegisterLog(this MauiAppBuilder builder)
    {
        var settings = builder.Configuration.GetSection(AppConstants.AppSettingsSection).Get<AppSettings>() ?? new AppSettings();
        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .WriteTo.File(
                Path.Combine(settings.LogFolder, "log-.txt"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: settings.LogKeepDays)
            .CreateLogger();

        builder.Logging.AddSerilog(dispose: true);

        return builder;
    }
}
