using System.Globalization;

namespace PdfTricc.Application.Common.Models;

// Các số này được ghi ra đĩa: chỉ thêm vào cuối, không đổi thứ tự.
public enum StampShape
{
    Circle,
    Rectangle,
    ArrowRight,
    ArrowLeft,
    NotchRight,
    NotchLeft,

    /// <summary>Khung bo góc của các dấu có sẵn.</summary>
    Rounded,
}

public enum StampContent
{
    None,
    Text,

    /// <summary>Ngày giờ lúc đóng dấu.</summary>
    Date,
}

/// <param name="Value">Chữ, hoặc kiểu ngày giờ như dd/MM/yyyy.</param>
public sealed record StampLine(StampContent Content, string Value);

/// <summary>Một con dấu: khung kèm tối đa ba dòng, hoặc một hình ảnh. Đóng lên trang là một hình, không có giá trị như chữ ký số.</summary>
public sealed record CustomStamp
{
    public const int MaxLines = 3;

    public string Id { get; init; } = Guid.NewGuid().ToString("N");

    public string Name { get; init; } = string.Empty;

    public string Category { get; init; } = string.Empty;

    /// <summary>Dấu là một hình ảnh, để riêng trong kho; các mục bên dưới không dùng.</summary>
    public bool IsPicture { get; init; }

    public StampShape Shape { get; init; }

    /// <summary>Màu 0xRRGGBB.</summary>
    public int Color { get; init; }

    public string Family { get; init; } = "Segoe UI";

    public bool Italic { get; init; }

    /// <summary>Cỡ chữ (điểm); null là tự chọn cho vừa khung.</summary>
    public double? Size { get; init; }

    public IReadOnlyList<StampLine> Lines { get; init; } = [];

    /// <summary>Chữ của từng dòng có nội dung.</summary>
    public IReadOnlyList<string> Texts(DateTime now) => [.. Lines.Take(MaxLines).Select(l => Text(l, now)).Where(t => t.Length > 0)];

    private static string Text(StampLine line, DateTime now) => line.Content switch
    {
        StampContent.Text => (line.Value ?? string.Empty).Trim(),
        StampContent.Date => now.ToString(line.Value, CultureInfo.InvariantCulture), // dấu / và : giữ đúng như kiểu đã chọn
        _ => string.Empty,
    };

    /// <summary>Các dấu có sẵn.</summary>
    public static IReadOnlyList<CustomStamp> Presets { get; } =
    [
        Preset("ĐÃ DUYỆT", Green), Preset("BẢN CHÍNH THỨC", Green), Preset("ĐƯỢC PHÁT HÀNH", Green),
        Preset("BẢN NHÁP", Blue), Preset("GIỮ NGUYÊN", Blue), Preset("THỬ NGHIỆM", Blue),
        Preset("CHƯA DUYỆT", Orange), Preset("HẾT HIỆU LỰC", Orange), Preset("KHÔNG PHÁT HÀNH", Orange),
        Preset("BẢO MẬT", Orange), Preset("ĐÃ BÁN", Orange), Preset("LƯU HÀNH NỘI BỘ", Orange),
    ];

    public const int Green = 0x1DC48D;
    public const int Blue = 0x2A8CEE;
    public const int Orange = 0xFF6B2C;
    public const int Red = 0xB80000;

    private static CustomStamp Preset(string text, int color) => new()
    {
        Id = text, Name = text, Shape = StampShape.Rounded, Color = color, Family = "Arial", Italic = true, Lines = [new(StampContent.Text, text)],
    };
}
