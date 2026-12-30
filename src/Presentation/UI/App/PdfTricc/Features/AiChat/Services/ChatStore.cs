using System.Text.Encodings.Web;
using System.Text.Json;
using PdfTricc.Application.Common.Ai;
using PdfTricc.Features.AiChat.Pages;

namespace PdfTricc.Features.AiChat.Services;

/// <summary>Một dòng trong hội thoại đã lưu.</summary>
public sealed class SavedTurn
{
    public ChatTurnKind Kind { get; set; }

    public string Text { get; set; } = string.Empty;

    public List<ChatFile> Files { get; set; } = [];

    public List<string> Outputs { get; set; } = [];
}

/// <summary>Một hội thoại đã lưu, gắn với file PDF đang mở lúc trò chuyện.</summary>
public sealed class SavedChat
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string? File { get; set; }

    public DateTime Updated { get; set; }

    public List<SavedTurn> Turns { get; set; } = [];

    /// <summary>Câu hỏi đầu tiên, dùng làm tên trong danh sách.</summary>
    public string Title() => Turns.Find(turn => turn.Kind == ChatTurnKind.User)?.Text.ReplaceLineEndings(" ") ?? "(chưa có câu hỏi)";
}

/// <summary>Các hội thoại với trợ lý AI, mỗi hội thoại một file JSON, chỉ lưu trên máy này.</summary>
public sealed class ChatStore(string folder)
{
    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public void Save(SavedChat chat)
    {
        try
        {
            Directory.CreateDirectory(folder);
            var path = PathOf(chat.Id);
            File.WriteAllText(path + ".tam", JsonSerializer.Serialize(chat, Json));
            File.Move(path + ".tam", path, overwrite: true); // tắt máy giữa chừng thì bản trước còn nguyên
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Warning(error, "Không lưu được hội thoại với trợ lý AI");
        }
    }

    public void Delete(string id)
    {
        try
        {
            File.Delete(PathOf(id));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Log.Warning(error, "Không xoá được hội thoại với trợ lý AI");
        }
    }

    /// <summary>Mọi hội thoại đã lưu, mới nhất đứng đầu.</summary>
    public Task<List<SavedChat>> ListAsync() => Task.Run(() =>
        !Directory.Exists(folder) ? [] : Directory.GetFiles(folder, "*.json").Select(Read).OfType<SavedChat>()
            .Where(chat => chat.Turns.Count > 0).OrderByDescending(chat => chat.Updated).ToList());

    /// <summary>Hội thoại gần nhất về file này.</summary>
    public async Task<SavedChat?> LatestAsync(string file) =>
        (await ListAsync()).Find(chat => string.Equals(chat.File, file, StringComparison.OrdinalIgnoreCase));

    private string PathOf(string id) => Path.Combine(folder, id + ".json");

    private static SavedChat? Read(string path)
    {
        try
        {
            var chat = JsonSerializer.Deserialize<SavedChat>(File.ReadAllText(path));
            if (chat is not null)
            {
                chat.Id = Path.GetFileNameWithoutExtension(path); // tên file mới là mã thật
            }

            return chat;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            Log.Warning(error, "Không đọc được một hội thoại đã lưu");
            return null;
        }
    }
}
