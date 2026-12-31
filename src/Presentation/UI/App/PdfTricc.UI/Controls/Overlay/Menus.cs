using System.Collections.ObjectModel;
using System.Windows.Input;
using PdfTricc.UI.Themes;

namespace PdfTricc.UI.Controls;

public enum MenuEntryKind
{
    Item,
    Label,
    Separator,
    Checkbox,
    Header
}

public class MenuEntry : BindableObject
{
    public static readonly BindableProperty TextProperty =
        BindableProperty.Create(nameof(Text), typeof(string), typeof(MenuEntry), string.Empty);

    public static readonly BindableProperty ShortcutProperty =
        BindableProperty.Create(nameof(Shortcut), typeof(string), typeof(MenuEntry), string.Empty);

    public static readonly BindableProperty IconProperty =
        BindableProperty.Create(nameof(Icon), typeof(string), typeof(MenuEntry), string.Empty);

    public static readonly BindableProperty KindProperty =
        BindableProperty.Create(nameof(Kind), typeof(MenuEntryKind), typeof(MenuEntry), MenuEntryKind.Item);

    public static readonly BindableProperty IsDestructiveProperty =
        BindableProperty.Create(nameof(IsDestructive), typeof(bool), typeof(MenuEntry), false);

    public static readonly BindableProperty IsCheckedProperty =
        BindableProperty.Create(nameof(IsChecked), typeof(bool), typeof(MenuEntry), false, BindingMode.TwoWay);

    public static readonly BindableProperty IsEnabledProperty =
        BindableProperty.Create(nameof(IsEnabled), typeof(bool), typeof(MenuEntry), true);

    public static readonly BindableProperty CommandProperty =
        BindableProperty.Create(nameof(Command), typeof(ICommand), typeof(MenuEntry), null);

    public static readonly BindableProperty CommandParameterProperty =
        BindableProperty.Create(nameof(CommandParameter), typeof(object), typeof(MenuEntry), null);

    public static readonly BindableProperty DescriptionProperty =
        BindableProperty.Create(nameof(Description), typeof(string), typeof(MenuEntry), string.Empty);

    public static readonly BindableProperty ImageProperty =
        BindableProperty.Create(nameof(Image), typeof(string), typeof(MenuEntry), string.Empty);

    public static readonly BindableProperty ImageDarkProperty =
        BindableProperty.Create(nameof(ImageDark), typeof(string), typeof(MenuEntry), string.Empty);

    public event EventHandler? Clicked;

    /// <summary>Hình tự vẽ đứng ở chỗ biểu tượng, khi font biểu tượng không có hình cần dùng.</summary>
    public View? Picture { get; set; }

    /// <summary>Ảnh avatar dùng ở giao diện tối; để trống thì dùng <see cref="Image"/> cho cả hai.</summary>
    public string ImageDark
    {
        get => (string)GetValue(ImageDarkProperty);
        set => SetValue(ImageDarkProperty, value);
    }

    /// <summary>Tên tệp ảnh cho avatar của Kind=Header; để trống thì dùng chữ cái từ Icon.</summary>
    public string Image
    {
        get => (string)GetValue(ImageProperty);
        set => SetValue(ImageProperty, value);
    }

    /// <summary>Dòng phụ (dùng cho Kind=Header): avatar chữ cái từ Icon, tên ở Text, mô tả ở đây.</summary>
    public string Description
    {
        get => (string)GetValue(DescriptionProperty);
        set => SetValue(DescriptionProperty, value);
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public string Shortcut
    {
        get => (string)GetValue(ShortcutProperty);
        set => SetValue(ShortcutProperty, value);
    }

    public string Icon
    {
        get => (string)GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public MenuEntryKind Kind
    {
        get => (MenuEntryKind)GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    public bool IsDestructive
    {
        get => (bool)GetValue(IsDestructiveProperty);
        set => SetValue(IsDestructiveProperty, value);
    }

    public bool IsChecked
    {
        get => (bool)GetValue(IsCheckedProperty);
        set => SetValue(IsCheckedProperty, value);
    }

    public bool IsEnabled
    {
        get => (bool)GetValue(IsEnabledProperty);
        set => SetValue(IsEnabledProperty, value);
    }

    public ICommand? Command
    {
        get => (ICommand?)GetValue(CommandProperty);
        set => SetValue(CommandProperty, value);
    }

    public object? CommandParameter
    {
        get => GetValue(CommandParameterProperty);
        set => SetValue(CommandParameterProperty, value);
    }

    internal void Invoke()
    {
        if (Kind == MenuEntryKind.Checkbox)
        {
            IsChecked = !IsChecked;
        }

        Clicked?.Invoke(this, EventArgs.Empty);
        if (Command?.CanExecute(CommandParameter) == true)
        {
            Command.Execute(CommandParameter);
        }
    }
}

public static class ShadMenu
{
    public static OverlayHandle? Show(IEnumerable<MenuEntry> entries, OverlayOptions options, double width = 224, double maxHeight = double.PositiveInfinity)
    {
        OverlayHandle? handle = null;
        var stack = new VerticalStackLayout { Spacing = 0 };
        foreach (var entry in entries)
        {
            stack.Children.Add(BuildEntry(entry, () => handle?.Close()));
        }

        View content = double.IsPositiveInfinity(maxHeight) ? stack : new ScrollView { Content = stack, MaximumHeightRequest = maxHeight };
        var panel = Shad.Surface(content, ShadToken.Popover, 6, new Thickness(4));
        panel.WidthRequest = width;
        handle = ShadOverlay.Show(panel, options);
        return handle;
    }

    /// <summary>Menu chuột phải: một khung liền, thanh công cụ ở trên, các lệnh ở dưới, ngăn nhau bằng một vạch mảnh.</summary>
    /// <param name="at">Chỗ bấm, tính trong <paramref name="element"/>.</param>
    /// <param name="bar">Nội dung thanh công cụ; null là chỉ có các lệnh.</param>
    /// <param name="width">Bề rộng khung, phải đủ chứa <paramref name="bar"/>.</param>
    public static OverlayHandle? ShowContext(VisualElement element, Point at, View? bar, IEnumerable<MenuEntry> entries, double width)
    {
        // Tính trước GetHost: lần đầu tiên nó bọc lại cả trang, lúc đó chưa ai có chỗ và menu sẽ mở lệch.
        var origin = ShadOverlay.CurrentPage() is { } page ? ShadOverlay.GetPosition(element, page) : Point.Zero;
        if (ShadOverlay.GetHost() is null)
        {
            return null;
        }

        OverlayHandle? handle = null;
        var stack = new VerticalStackLayout { Spacing = 0 };
        if (bar is not null)
        {
            bar.Margin = new Thickness(4, 4, 4, 2);
            stack.Children.Add(bar);
            stack.Children.Add(BuildEntry(new MenuEntry { Kind = MenuEntryKind.Separator }, () => { }));
        }

        foreach (var entry in entries)
        {
            stack.Children.Add(BuildEntry(entry, () => handle?.Close()));
        }

        var panel = Shad.Surface(stack, ShadToken.Popover, 8, new Thickness(4));
        panel.WidthRequest = width;
        var below = bar is null ? 0 : 14; // chừa dòng đang bấm để còn thấy chữ đổi kiểu
        return handle = ShadOverlay.Show(panel, new OverlayOptions { Placement = OverlayPlacement.Point, Position = new Point(origin.X + at.X, origin.Y + at.Y + below) });
    }

    private static View BuildEntry(MenuEntry entry, Action close)
    {
        switch (entry.Kind)
        {
            case MenuEntryKind.Separator:
                return new Separator { Margin = new Thickness(-4, 4) };
            case MenuEntryKind.Header:
                var head = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star) }, ColumnSpacing = 10, Padding = new Thickness(8, 6) };
                var avatar = new Avatar { Size = 34, Fallback = entry.Icon };
                if (!string.IsNullOrEmpty(entry.Image))
                {
                    var dark = string.IsNullOrEmpty(entry.ImageDark) ? entry.Image : entry.ImageDark;
                    avatar.SetAppTheme(Avatar.SourceProperty, ImageSource.FromFile(entry.Image), ImageSource.FromFile(dark));
                }

                head.Add(avatar, 0);
                var texts = new HorizontalStackLayout { VerticalOptions = LayoutOptions.Center, Spacing = 8 };
                texts.Children.Add(Shad.Text(entry.Text, 14, true));
                texts.Children.Add(Shad.Text(entry.Description, 12, false, ShadToken.MutedForeground));
                head.Add(texts, 1);
                return head;
            case MenuEntryKind.Label:
                var label = Shad.Text(entry.Text, 13, true);
                label.Padding = new Thickness(8, 6);
                return label;
        }

        var grid = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(new GridLength(20)), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
            ColumnSpacing = 8
        };
        var icon = entry.Kind == MenuEntryKind.Checkbox
            ? (entry.IsChecked ? ShadIcons.Check : string.Empty)
            : entry.Icon;
        var color = entry.IsDestructive ? ShadToken.Destructive : ShadToken.Foreground;
        grid.Add(entry.Picture ?? Shad.Icon(icon, 12, color), 0);
        grid.Add(Shad.Text(entry.Text, 14, false, color), 1);
        if (!string.IsNullOrEmpty(entry.Shortcut))
        {
            grid.Add(Shad.Text(entry.Shortcut, 12, false, ShadToken.MutedForeground), 2);
        }

        var row = Shad.HoverRow(grid, () =>
        {
            if (!entry.IsEnabled)
            {
                return;
            }

            close();
            entry.Invoke();
        });
        row.Opacity = entry.IsEnabled ? 1 : 0.5;
        return row;
    }
}

[ContentProperty(nameof(Content))]
public class DropdownMenu : TriggerControl
{
    public static readonly BindableProperty MenuWidthProperty =
        BindableProperty.Create(nameof(MenuWidth), typeof(double), typeof(DropdownMenu), 224d);

    public static readonly BindableProperty AlignEndProperty =
        BindableProperty.Create(nameof(AlignEnd), typeof(bool), typeof(DropdownMenu), false);

    public static readonly BindableProperty PlacementProperty =
        BindableProperty.Create(nameof(Placement), typeof(OverlayPlacement), typeof(DropdownMenu), OverlayPlacement.Bottom);

    private OverlayHandle? _handle;

    /// <summary>Hướng mở menu so với nút bấm (Bottom hoặc Top).</summary>
    public OverlayPlacement Placement
    {
        get => (OverlayPlacement)GetValue(PlacementProperty);
        set => SetValue(PlacementProperty, value);
    }

    public ObservableCollection<MenuEntry> Items { get; } = [];

    public double MenuWidth
    {
        get => (double)GetValue(MenuWidthProperty);
        set => SetValue(MenuWidthProperty, value);
    }

    public bool AlignEnd
    {
        get => (bool)GetValue(AlignEndProperty);
        set => SetValue(AlignEndProperty, value);
    }

    public void Open()
    {
        if (_handle?.IsOpen == true)
        {
            return;
        }

        foreach (var item in Items)
        {
            SetInheritedBindingContext(item, BindingContext);
        }

        _handle = ShadMenu.Show(Items, new OverlayOptions { Anchor = this, Placement = Placement, AlignEnd = AlignEnd, Offset = Placement is OverlayPlacement.Right or OverlayPlacement.Left ? 6 : 4 }, MenuWidth);
    }

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        foreach (var item in Items)
        {
            SetInheritedBindingContext(item, BindingContext);
        }
    }

    protected override void Attach(View trigger) => Shad.OnTap(trigger, Open);
}

public class ShadContextMenu : ContentView
{
    public ShadContextMenu()
    {
        var tap = new TapGestureRecognizer { Buttons = ButtonsMask.Secondary };
        tap.Tapped += (_, e) =>
        {
            var host = ShadOverlay.GetHost();
            if (host is null)
            {
                return;
            }

            foreach (var item in Items)
            {
                SetInheritedBindingContext(item, BindingContext);
            }

            var point = e.GetPosition(host) ?? ShadOverlay.GetPosition(this, host);
            ShadMenu.Show(Items, new OverlayOptions { Placement = OverlayPlacement.Point, Position = point });
        };
        GestureRecognizers.Add(tap);
    }

    public ObservableCollection<MenuEntry> Items { get; } = [];
}

public class MenubarMenu : DropdownMenu
{
    public static readonly BindableProperty TitleProperty =
        BindableProperty.Create(nameof(Title), typeof(string), typeof(MenubarMenu), string.Empty,
            propertyChanged: (b, _, n) => ((MenubarMenu)b)._button.Text = (string)n);

    private readonly ShadButton _button = new() { Variant = ButtonVariant.Ghost, Size = ButtonSize.Sm, BorderWidth = 0 };

    public MenubarMenu()
    {
        Content = _button;
    }

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }
}

public class ShadMenubar : Border
{
    private readonly HorizontalStackLayout _stack = new() { Spacing = 2 };

    public ShadMenubar()
    {
        Content = _stack;
        Padding = new Thickness(4);
        StrokeThickness = ShadTheme.Hairline;
        StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 6 };
        HorizontalOptions = LayoutOptions.Start;
        this.SetToken(BackgroundColorProperty, ShadToken.Background);
        this.SetTokenBrush(StrokeProperty, ShadToken.Border);
        Menus.CollectionChanged += (_, _) =>
        {
            _stack.Children.Clear();
            foreach (var menu in Menus)
            {
                _stack.Children.Add(menu);
            }
        };
    }

    public ObservableCollection<MenubarMenu> Menus { get; } = [];
}

[ContentProperty(nameof(Body))]
public class NavigationMenuItem : ContentView
{
    public static readonly BindableProperty TitleProperty =
        BindableProperty.Create(nameof(Title), typeof(string), typeof(NavigationMenuItem), string.Empty,
            propertyChanged: (b, _, n) => ((NavigationMenuItem)b)._button.Text = (string)n);

    public static readonly BindableProperty BodyProperty =
        BindableProperty.Create(nameof(Body), typeof(View), typeof(NavigationMenuItem), null);

    public static readonly BindableProperty CommandProperty =
        BindableProperty.Create(nameof(Command), typeof(ICommand), typeof(NavigationMenuItem), null);

    public static readonly BindableProperty BodyWidthProperty =
        BindableProperty.Create(nameof(BodyWidth), typeof(double), typeof(NavigationMenuItem), 400d);

    private readonly ShadButton _button = new() { Variant = ButtonVariant.Ghost };
    private OverlayHandle? _handle;

    public NavigationMenuItem()
    {
        Content = _button;
        _button.Clicked += (_, _) => Toggle();
    }

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public View? Body
    {
        get => (View?)GetValue(BodyProperty);
        set => SetValue(BodyProperty, value);
    }

    public ICommand? Command
    {
        get => (ICommand?)GetValue(CommandProperty);
        set => SetValue(CommandProperty, value);
    }

    public double BodyWidth
    {
        get => (double)GetValue(BodyWidthProperty);
        set => SetValue(BodyWidthProperty, value);
    }

    private void Toggle()
    {
        if (Body is null)
        {
            Command?.Execute(null);
            return;
        }

        if (_handle?.IsOpen == true)
        {
            _handle.Close();
            return;
        }

        Body.BindingContext = BindingContext;
        var panel = Shad.Surface(Body, ShadToken.Popover, 8, new Thickness(16));
        panel.WidthRequest = BodyWidth;
        _handle = ShadOverlay.Show(panel, new OverlayOptions { Anchor = this, Placement = OverlayPlacement.Bottom, Offset = 6 });
        if (_handle is not null)
        {
            _handle.Closed += (_, _) => panel.Content = null; // Body dùng lại ở lần mở sau, còn nằm trong khung cũ là văng ứng dụng
        }
    }
}

public class NavigationMenu : HorizontalStackLayout
{
    public NavigationMenu()
    {
        Spacing = 4;
    }
}
