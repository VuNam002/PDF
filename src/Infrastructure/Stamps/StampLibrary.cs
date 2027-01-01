using System.Text.Json;
using PdfTricc.Application.Common.Models;

namespace PdfTricc.Infrastructure.Stamps;

/// <summary>Các con dấu người dùng đã lưu, xếp theo nhóm, chỉ ở máy này. Dấu là hình thì hình nằm ở file PNG cùng thư mục. Chỉ gọi từ một luồng.</summary>
public sealed class StampLibrary(string folder)
{
    public const string DefaultCategory = "Dấu của tôi";

    private readonly string _file = Path.Combine(folder, "con-dau.json");
    private Content? _content;

    // Tên các mục được ghi ra JSON.
    public sealed record Content(IReadOnlyList<string> Categories, IReadOnlyList<CustomStamp> Stamps);

    private Content Data => _content ??= Load();

    public IReadOnlyList<string> Categories => Data.Categories;

    public IReadOnlyList<CustomStamp> Stamps => Data.Stamps;

    /// <summary>Thêm dấu mới, hoặc thay dấu có cùng <see cref="CustomStamp.Id"/>. Nhóm chưa có thì được tạo.</summary>
    /// <param name="png">Hình của dấu; null là giữ hình đang có.</param>
    public void Save(CustomStamp stamp, byte[]? png = null)
    {
        var category = stamp.Category.Trim() is { Length: > 0 } name ? name : DefaultCategory;
        category = Categories.FirstOrDefault(c => Same(c, category)) ?? category;
        stamp = stamp with { Category = category };
        if (png is not null)
        {
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(PictureFile(stamp.Id), png);
        }

        var stamps = Stamps.ToList();
        var at = stamps.FindIndex(s => s.Id == stamp.Id);
        if (at < 0)
        {
            stamps.Add(stamp);
        }
        else
        {
            stamps[at] = stamp;
        }

        Write(new Content(Categories.Contains(category) ? Categories : [.. Categories, category], stamps));
    }

    public byte[] ReadPicture(CustomStamp stamp) => File.ReadAllBytes(PictureFile(stamp.Id));

    public void Delete(IReadOnlyCollection<string> ids) => Write(Data with { Stamps = [.. Stamps.Where(s => !ids.Contains(s.Id))] });

    /// <returns>false nếu tên trống hoặc đã có.</returns>
    public bool AddCategory(string name)
    {
        name = name.Trim();
        if (name.Length == 0 || Categories.Any(c => Same(c, name)))
        {
            return false;
        }

        Write(Data with { Categories = [.. Categories, name] });
        return true;
    }

    /// <returns>false nếu tên trống hoặc trùng nhóm khác.</returns>
    public bool RenameCategory(string from, string to)
    {
        to = to.Trim();
        if (to.Length == 0 || Categories.Any(c => c != from && Same(c, to)))
        {
            return false;
        }

        Write(new Content([.. Categories.Select(c => c == from ? to : c)], [.. Stamps.Select(s => s.Category == from ? s with { Category = to } : s)]));
        return true;
    }

    /// <summary>Xoá nhóm cùng các dấu trong đó.</summary>
    public void DeleteCategory(string name) => Write(new Content([.. Categories.Where(c => c != name)], [.. Stamps.Where(s => s.Category != name)]));

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.CurrentCultureIgnoreCase);

    private string PictureFile(string id) => Path.Combine(folder, id + ".png");

    private Content Load()
    {
        var empty = new Content([], []);
        if (!File.Exists(_file))
        {
            return empty;
        }

        try
        {
            var read = JsonSerializer.Deserialize<Content>(File.ReadAllText(_file));
            var stamps = (read?.Stamps ?? []).Where(s => s is { Id: not null, Category: not null, Lines: not null } && Guid.TryParse(s.Id, out _) && (!s.IsPicture || File.Exists(PictureFile(s.Id)))).ToList();
            return new Content([.. (read?.Categories ?? []).Concat(stamps.Select(s => s.Category)).Distinct()], stamps);
        }
        catch (JsonException)
        {
            File.Move(_file, _file + ".hong", overwrite: true); // giữ lại để còn cứu được, đừng ghi đè lên
            return empty;
        }
    }

    // Ghi xong bản mới rồi mới thay bản cũ: mất điện giữa chừng cũng không mất dấu. Hình không còn dấu nào dùng thì xoá sau cùng.
    private void Write(Content content)
    {
        var before = Stamps;
        Directory.CreateDirectory(folder);
        var draft = _file + ".tmp";
        File.WriteAllText(draft, JsonSerializer.Serialize(content));
        File.Move(draft, _file, overwrite: true);
        _content = content;
        foreach (var gone in before.Where(b => b.IsPicture && content.Stamps.All(s => s.Id != b.Id || !s.IsPicture)))
        {
            try
            {
                File.Delete(PictureFile(gone.Id));
            }
            catch (IOException)
            {
                // Hình thừa không hại gì.
            }
        }
    }
}
