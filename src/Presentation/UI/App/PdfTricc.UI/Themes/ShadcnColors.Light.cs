namespace PdfTricc.UI.Themes;

/// <summary>
/// Bảng màu giao diện SÁNG và các màu nhấn dùng chung cả hai chế độ.
/// Bản tối của cùng màu nằm ở <c>ShadcnColors.Dark.cs</c> (tên có tiền tố <c>Dark</c>).
/// Thêm màu mới: khai báo ở đây, khai báo bản <c>Dark…</c> ở tệp kia, rồi thêm token trong <see cref="ShadToken"/>.
/// </summary>
public static partial class ShadcnColors
{
    public static readonly Color Background = Color.FromArgb("#F8F8F8");
    public static readonly Color Foreground = Color.FromArgb("#222222");
    public static readonly Color Card = Color.FromArgb("#FFFFFF");
    public static readonly Color Muted = Color.FromArgb("#F3F3F3");
    public static readonly Color MutedForeground = Color.FromArgb("#6B6B6B");
    public static readonly Color Border = Color.FromArgb("#E1E1E1");
    public static readonly Color Input = Color.FromArgb("#CACACA");
    public static readonly Color Primary = Color.FromArgb("#0265DC");
    public static readonly Color PrimaryHover = Color.FromArgb("#0054B6");
    public static readonly Color PrimaryForeground = Color.FromArgb("#FFFFFF");
    public static readonly Color Secondary = Color.FromArgb("#E6E6E6");
    public static readonly Color SecondaryHover = Color.FromArgb("#D5D5D5");
    public static readonly Color SecondaryForeground = Color.FromArgb("#222222");
    /// <summary>Nền khi rê chuột qua; <c>Accent</c> là nền của thứ đang chọn.</summary>
    public static readonly Color Hover = Color.FromArgb("#EDEDED");
    public static readonly Color Accent = Color.FromArgb("#DCEEFF");
    public static readonly Color AccentForeground = Color.FromArgb("#003E8A");
    public static readonly Color Destructive = Color.FromArgb("#D7373F");
    public static readonly Color DestructiveHover = Color.FromArgb("#BB121A");
    public static readonly Color DestructiveForeground = Color.FromArgb("#FAFAFA");
    public static readonly Color Ring = Color.FromArgb("#378EF0");
    public static readonly Color Sidebar = Color.FromArgb("#F3F3F3");
    public static readonly Color Chart1 = Color.FromArgb("#E76E50");
    public static readonly Color Chart2 = Color.FromArgb("#2A9D90");
    public static readonly Color Chart3 = Color.FromArgb("#274754");
    public static readonly Color Chart4 = Color.FromArgb("#E8C468");
    public static readonly Color Chart5 = Color.FromArgb("#F4A462");

    // ----- Bảng dữ liệu kiểu Excel (sáng) -----
    public static readonly Color GridLine = Color.FromArgb("#D4D4D4");
    public static readonly Color GridCell = Color.FromArgb("#FFFFFF");
    public static readonly Color GridStripe = Color.FromArgb("#F5F8FD");
    public static readonly Color GridHeader = Color.FromArgb("#D9E2F3");
    public static readonly Color GridTotal = Color.FromArgb("#E2EFDA");
    public static readonly Color GridText = Color.FromArgb("#1F1F1F");
    public static readonly Color GridSelected = Color.FromArgb("#BDD7EE");

    // ----- Thanh tab dưới bảng (sáng) -----
    public static readonly Color TabStrip = Color.FromArgb("#F3F3F3");
    public static readonly Color TabText = Color.FromArgb("#6B6B6B");
    public static readonly Color TabTextActive = Color.FromArgb("#222222");

    // ----- Màu nhấn cho icon, dùng chung cả sáng và tối -----
    public static readonly Color AccentAmber = Color.FromArgb("#F59E0B");
    public static readonly Color AccentPurple = Color.FromArgb("#A855F7");
    public static readonly Color AccentEmerald = Color.FromArgb("#10B981");
    public static readonly Color AccentSky = Color.FromArgb("#0EA5E9");
    public static readonly Color AccentIndigo = Color.FromArgb("#6366F1");
    public static readonly Color AccentRed = Color.FromArgb("#EF4444");

    /// <summary>Đỏ cam của logo TRICC-JSC (giao diện sáng) và bản sáng hơn cho giao diện tối.</summary>
    public static readonly Color Brand = Color.FromArgb("#EA4024");
    public static readonly Color DarkBrand = Color.FromArgb("#FF6B52");
}
