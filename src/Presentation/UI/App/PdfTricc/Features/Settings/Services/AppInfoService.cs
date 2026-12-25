using System.Diagnostics;

namespace PdfTricc.Features.Settings.Services;

public sealed class AppInfoService(AppSettings settings) : IAppInfoService
{
    public string Version => AppInfo.Current.VersionString;

    public string LogFolder => settings.LogFolder;

    public void OpenLogFolder()
    {
        Directory.CreateDirectory(LogFolder);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{LogFolder}\"") { UseShellExecute = true });
    }
}
