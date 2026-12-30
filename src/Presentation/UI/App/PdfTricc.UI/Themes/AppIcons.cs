namespace PdfTricc.UI.Themes;

/// <summary>Biểu tượng vẽ riêng (không nằm trong font Lucide), dùng chung toàn app. Gán vào <c>Icon</c> của mục thanh bên hoặc gọi <c>Shad.IconView</c>.</summary>
public static class AppIcons
{
    // Hình nhiều màu theo phong cách Microsoft 365, nằm ở Resources/Images của app, vẽ bằng tools/make_icons.py.
    public const string Pdf = "file_pdf.png";
    public const string Word = "file_word.png";
    public const string Excel = "file_excel.png";
    public const string PowerPoint = "file_powerpoint.png";
    public const string Image = "file_image.png";
    public const string Text = "file_text.png";
    public const string Merge = "file_merge.png";
    public const string Split = "file_split.png";
    public const string Scan = "file_scan.png";

    /// <summary>Là hình màu chứ không phải ký tự trong font biểu tượng.</summary>
    public static bool IsPicture(string? icon) => icon?.EndsWith(".png", StringComparison.Ordinal) == true;

    /// <summary>Bản cỡ 28 của cùng hình: nút của Windows luôn hiện hình đúng cỡ gốc, không co theo nút.</summary>
    public static string ForButton(string icon) => icon.Replace("file_", "button_", StringComparison.Ordinal);
}
