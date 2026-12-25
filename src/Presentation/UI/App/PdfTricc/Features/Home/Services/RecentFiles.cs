using System.Text.Json;

namespace PdfTricc.Features.Home.Services;

public sealed record RecentFile(string Path, DateTime Opened);

/// <summary>Các file PDF mở hoặc lưu gần đây, mới nhất đứng đầu. Chỉ nhớ đường dẫn, và chỉ trên máy này.</summary>
public sealed class RecentFiles(string file)
{
    private const int Limit = 50;

    private List<RecentFile>? _items;

    public event EventHandler? Changed;

    public IReadOnlyList<RecentFile> Items => _items ??= Load();

    public void Add(string path) =>
        Save([new RecentFile(path, DateTime.Now), .. Items.Where(i => !Same(i.Path, path))]);

    /// <summary>Chỉ bỏ khỏi danh sách, file trên đĩa vẫn còn.</summary>
    public void Remove(IReadOnlyCollection<string> paths) =>
        Save([.. Items.Where(i => !paths.Any(p => Same(i.Path, p)))]);

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private List<RecentFile> Load()
    {
        try
        {
            return File.Exists(file) ? [.. (JsonSerializer.Deserialize<List<RecentFile>>(File.ReadAllText(file)) ?? []).Where(i => i?.Path is not null)] : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Log.Warning(ex, "Không đọc được danh sách file gần đây");
            return [];
        }
    }

    private void Save(List<RecentFile> items)
    {
        _items = [.. items.Take(Limit)];
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
            File.WriteAllText(file, JsonSerializer.Serialize(_items));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warning(ex, "Không ghi được danh sách file gần đây"); // chỉ mất tiện, không đáng báo lỗi
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }
}
