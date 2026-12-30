namespace PdfTricc.Features.AiChat.Services;

/// <summary>Gom các file mà một công cụ của trợ lý AI vừa tạo ra, để hiện thành thẻ trong khung chat.</summary>
public static class ChatOutputs
{
    private static readonly AsyncLocal<List<string>?> Current = new();

    /// <summary>Bắt đầu gom cho công cụ sắp chạy; các file được thêm dần vào danh sách trả về.</summary>
    public static List<string> Collect() => Current.Value = [];

    /// <summary>Công cụ gọi sau khi ghi xong một file.</summary>
    public static void Add(string path) => Current.Value?.Add(path);

    /// <summary>Mọi file trong một thư mục vừa tạo riêng cho lần xuất này.</summary>
    public static void AddFolder(string folder)
    {
        foreach (var path in Directory.GetFiles(folder).Order(StringComparer.OrdinalIgnoreCase))
        {
            Add(path);
        }
    }
}
