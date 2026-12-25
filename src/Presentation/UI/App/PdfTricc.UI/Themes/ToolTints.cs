namespace PdfTricc.UI.Themes;

/// <summary>
/// Màu riêng của từng biểu tượng công cụ, để nhận ra nhanh bằng mắt.
/// Biểu tượng không có ở đây (đậm, nghiêng, căn lề, thu phóng…) dùng màu chữ.
/// </summary>
public static class ToolTints
{
    private static readonly (Color Light, Color Dark) Red = Pair("#D7373F", "#F67C80");
    private static readonly (Color Light, Color Dark) Orange = Pair("#CB6F10", "#F5A04A");
    private static readonly (Color Light, Color Dark) Green = Pair("#12805C", "#45C290");
    private static readonly (Color Light, Color Dark) Teal = Pair("#0A7F87", "#45C4C9");
    private static readonly (Color Light, Color Dark) Blue = Pair("#0265DC", "#5AA9FA");
    private static readonly (Color Light, Color Dark) Purple = Pair("#7A42BF", "#B994F5");
    private static readonly (Color Light, Color Dark) Magenta = Pair("#C22579", "#F27BB8");

    private static readonly Dictionary<string, (Color Light, Color Dark)> Tints = new()
    {
        // File
        [LucideIcons.FolderOpen] = Orange,
        [LucideIcons.Save] = Blue,
        [LucideIcons.SaveAll] = Blue,
        [LucideIcons.FileImage] = Green,
        [LucideIcons.FileText] = Blue,
        [LucideIcons.FileSpreadsheet] = Green,
        [LucideIcons.FileType] = Teal,

        // Sửa
        [LucideIcons.ClipboardPaste] = Orange,
        [LucideIcons.SquarePen] = Magenta,
        [LucideIcons.Type] = Magenta,
        [LucideIcons.Stamp] = Purple,
        [LucideIcons.Eraser] = Red,
        [LucideIcons.Highlighter] = Orange,

        // Chèn
        [LucideIcons.Image] = Green,
        [LucideIcons.Table] = Blue,
        [LucideIcons.Square] = Red,
        [LucideIcons.Circle] = Red,
        [LucideIcons.Minus] = Red,
        [LucideIcons.MoveUpRight] = Red,
        [LucideIcons.Pencil] = Purple,
        [LucideIcons.MessageSquarePlus] = Orange,
        [LucideIcons.Link] = Blue,
        [LucideIcons.CalendarDays] = Red,
        [LucideIcons.Omega] = Teal,

        // Bố trí
        [LucideIcons.Hash] = Blue,
        [LucideIcons.PanelTop] = Purple,
        [LucideIcons.Droplets] = Teal,
        [LucideIcons.Frame] = Orange,

        // Trang
        [LucideIcons.FilePlus] = Green,
        [LucideIcons.FilePlus2] = Purple,
        [LucideIcons.RotateCcw] = Green,
        [LucideIcons.RotateCw] = Green,
        [LucideIcons.CopyPlus] = Green,
        [LucideIcons.Trash2] = Red,
        [LucideIcons.FileOutput] = Blue,
        [LucideIcons.SquareSplitVertical] = Orange,
    };

    public static void Apply(BindableObject target, BindableProperty property, string glyph)
    {
        if (Tints.TryGetValue(glyph, out var tint))
        {
            target.SetAppThemeColor(property, tint.Light, tint.Dark);
        }
        else
        {
            target.SetToken(property, ShadToken.Foreground);
        }
    }

    private static (Color Light, Color Dark) Pair(string light, string dark) => (Color.FromArgb(light), Color.FromArgb(dark));
}
