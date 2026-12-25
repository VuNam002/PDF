namespace PdfTricc.Features.Settings.Services;

public interface IAppInfoService
{
    string Version { get; }

    string LogFolder { get; }

    void OpenLogFolder();
}
