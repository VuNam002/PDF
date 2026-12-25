namespace PdfTricc;

public sealed class AppSettings
{
    public string LogPath { get; set; } = AppConstants.DefaultLogFolder;

    public int LogKeepDays { get; set; } = 30;

    /// <summary>Đường dẫn tương đối thì tính từ dữ liệu của người dùng: thư mục cài đặt có thể không ghi được, và bị xoá khi gỡ.</summary>
    public string LogFolder => Path.IsPathRooted(LogPath)
        ? LogPath
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tricc", AppConstants.AppName, LogPath);
}
