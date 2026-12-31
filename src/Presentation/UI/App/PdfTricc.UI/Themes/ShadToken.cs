namespace PdfTricc.UI.Themes;

public enum ShadToken
{
    Background,
    Foreground,
    Card,
    Popover,
    Muted,
    MutedForeground,
    Border,
    Input,
    Primary,
    PrimaryHover,
    PrimaryForeground,
    Secondary,
    SecondaryHover,
    SecondaryForeground,
    Hover,
    Accent,
    AccentForeground,
    Destructive,
    DestructiveHover,
    DestructiveForeground,
    Ring,
    Sidebar,
    Chart1,
    Chart2,
    Chart3,
    Chart4,
    Chart5,
    GridLine,
    GridCell,
    GridStripe,
    GridHeader,
    GridTotal,
    GridText,
    GridSelected,
    TabStrip,
    TabText,
    TabTextActive
}

public static class ShadTheme
{
    public const string FontRegular = "OpenSansRegular";
    public const string FontSemibold = "OpenSansSemibold";
    public const string FontIcon = LucideIcons.FontFamily;

    /// <summary>
    /// Độ dày mọi đường viền, vạch ngăn: đúng một điểm ảnh của màn hình, như viền trong menu chuột phải của màn Word.
    /// Ghi 1 thì ở mức phóng 150% Windows vẽ thành hai điểm ảnh, nhìn dày và nhoè.
    /// </summary>
    public static readonly double Hairline = OnePixel();

    /// <summary>Độ bo góc của mọi ô chọn, ô nhập có viền; bằng ô phông chữ trong menu chuột phải của màn Word.</summary>
    public const double FieldRadius = 5;

    private static double OnePixel()
    {
#if WINDOWS
        var scale = GetDpiForSystem() / 96d;
        return scale > 1 ? Math.Floor(scale) / scale : 1;
#else
        return 1;
#endif
    }

#if WINDOWS
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetDpiForSystem")]
    private static extern uint GetDpiForSystem();
#endif

    public static bool IsDark => Application.Current?.RequestedTheme == AppTheme.Dark;

    public static Color Light(ShadToken token) => token switch
    {
        ShadToken.Background => ShadcnColors.Background,
        ShadToken.Foreground => ShadcnColors.Foreground,
        ShadToken.Card => ShadcnColors.Card,
        ShadToken.Popover => ShadcnColors.Card,
        ShadToken.Muted => ShadcnColors.Muted,
        ShadToken.MutedForeground => ShadcnColors.MutedForeground,
        ShadToken.Border => ShadcnColors.Border,
        ShadToken.Input => ShadcnColors.Input,
        ShadToken.Primary => ShadcnColors.Primary,
        ShadToken.PrimaryHover => ShadcnColors.PrimaryHover,
        ShadToken.PrimaryForeground => ShadcnColors.PrimaryForeground,
        ShadToken.Secondary => ShadcnColors.Secondary,
        ShadToken.SecondaryHover => ShadcnColors.SecondaryHover,
        ShadToken.SecondaryForeground => ShadcnColors.SecondaryForeground,
        ShadToken.Hover => ShadcnColors.Hover,
        ShadToken.Accent => ShadcnColors.Accent,
        ShadToken.AccentForeground => ShadcnColors.AccentForeground,
        ShadToken.Destructive => ShadcnColors.Destructive,
        ShadToken.DestructiveHover => ShadcnColors.DestructiveHover,
        ShadToken.DestructiveForeground => ShadcnColors.DestructiveForeground,
        ShadToken.Ring => ShadcnColors.Ring,
        ShadToken.Sidebar => ShadcnColors.Sidebar,
        ShadToken.Chart1 => ShadcnColors.Chart1,
        ShadToken.Chart2 => ShadcnColors.Chart2,
        ShadToken.Chart3 => ShadcnColors.Chart3,
        ShadToken.Chart4 => ShadcnColors.Chart4,
        ShadToken.Chart5 => ShadcnColors.Chart5,
        ShadToken.GridLine => ShadcnColors.GridLine,
        ShadToken.GridCell => ShadcnColors.GridCell,
        ShadToken.GridStripe => ShadcnColors.GridStripe,
        ShadToken.GridHeader => ShadcnColors.GridHeader,
        ShadToken.GridTotal => ShadcnColors.GridTotal,
        ShadToken.GridText => ShadcnColors.GridText,
        ShadToken.GridSelected => ShadcnColors.GridSelected,
        ShadToken.TabStrip => ShadcnColors.TabStrip,
        ShadToken.TabText => ShadcnColors.TabText,
        ShadToken.TabTextActive => ShadcnColors.TabTextActive,
        _ => ShadcnColors.Foreground
    };

    public static Color Dark(ShadToken token) => token switch
    {
        ShadToken.Background => ShadcnColors.DarkBackground,
        ShadToken.Foreground => ShadcnColors.DarkForeground,
        ShadToken.Card => ShadcnColors.DarkCard,
        ShadToken.Popover => ShadcnColors.DarkCard,
        ShadToken.Muted => ShadcnColors.DarkMuted,
        ShadToken.MutedForeground => ShadcnColors.DarkMutedForeground,
        ShadToken.Border => ShadcnColors.DarkBorder,
        ShadToken.Input => ShadcnColors.DarkInput,
        ShadToken.Primary => ShadcnColors.DarkPrimary,
        ShadToken.PrimaryHover => ShadcnColors.DarkPrimaryHover,
        ShadToken.PrimaryForeground => ShadcnColors.DarkPrimaryForeground,
        ShadToken.Secondary => ShadcnColors.DarkSecondary,
        ShadToken.SecondaryHover => ShadcnColors.DarkSecondaryHover,
        ShadToken.SecondaryForeground => ShadcnColors.DarkSecondaryForeground,
        ShadToken.Hover => ShadcnColors.DarkHover,
        ShadToken.Accent => ShadcnColors.DarkAccent,
        ShadToken.AccentForeground => ShadcnColors.DarkAccentForeground,
        ShadToken.Destructive => ShadcnColors.DarkDestructive,
        ShadToken.DestructiveHover => ShadcnColors.DarkDestructiveHover,
        ShadToken.DestructiveForeground => ShadcnColors.DarkDestructiveForeground,
        ShadToken.Ring => ShadcnColors.DarkRing,
        ShadToken.Sidebar => ShadcnColors.DarkSidebar,
        ShadToken.Chart1 => ShadcnColors.DarkChart1,
        ShadToken.Chart2 => ShadcnColors.DarkChart2,
        ShadToken.Chart3 => ShadcnColors.DarkChart3,
        ShadToken.Chart4 => ShadcnColors.DarkChart4,
        ShadToken.Chart5 => ShadcnColors.DarkChart5,
        ShadToken.GridLine => ShadcnColors.DarkGridLine,
        ShadToken.GridCell => ShadcnColors.DarkGridCell,
        ShadToken.GridStripe => ShadcnColors.DarkGridStripe,
        ShadToken.GridHeader => ShadcnColors.DarkGridHeader,
        ShadToken.GridTotal => ShadcnColors.DarkGridTotal,
        ShadToken.GridText => ShadcnColors.DarkGridText,
        ShadToken.GridSelected => ShadcnColors.DarkGridSelected,
        ShadToken.TabStrip => ShadcnColors.DarkTabStrip,
        ShadToken.TabText => ShadcnColors.DarkTabText,
        ShadToken.TabTextActive => ShadcnColors.DarkTabTextActive,
        _ => ShadcnColors.DarkForeground
    };

    public static Color Current(ShadToken token) => IsDark ? Dark(token) : Light(token);

    public static void SetToken(this BindableObject target, BindableProperty property, ShadToken token) =>
        target.SetAppThemeColor(property, Light(token), Dark(token));

    public static void SetTokenBrush(this BindableObject target, BindableProperty property, ShadToken token) =>
        target.SetAppTheme<Brush>(property, new SolidColorBrush(Light(token)), new SolidColorBrush(Dark(token)));

    public static void SetTransparent(this BindableObject target, BindableProperty property)
    {
        target.RemoveBinding(property);
        target.SetValue(property, Colors.Transparent);
    }

    public static void SetTransparentBrush(this BindableObject target, BindableProperty property)
    {
        target.RemoveBinding(property);
        target.SetValue(property, new SolidColorBrush(Colors.Transparent));
    }
}
