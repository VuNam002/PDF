using PdfTricc.Application.Common.Models;

namespace PdfTricc.Features.Editor.Services;

/// <summary>Chữ ký, con dấu người dùng đã chọn lưu lại: mỗi cái một file PNG, chỉ ở máy này.</summary>
internal static class SavedStamps
{
    private static string Folder => Path.Combine(FileSystem.AppDataDirectory, "chu-ky-dau");

    /// <summary>Mới lưu đứng đầu. Tên file là giờ lưu nên xếp theo tên là đủ.</summary>
    public static IReadOnlyList<string> Files => Directory.Exists(Folder) ? [.. Directory.GetFiles(Folder, "*.png").OrderDescending()] : [];

    public static async Task SaveAsync(PdfPicture picture)
    {
        var png = await ImageFiles.ToPngAsync(picture);
        Directory.CreateDirectory(Folder);
        await File.WriteAllBytesAsync(Path.Combine(Folder, $"{DateTime.Now:yyyyMMdd-HHmmss-fff}.png"), png);
    }

    public static void Delete(string file) => File.Delete(file);
}
