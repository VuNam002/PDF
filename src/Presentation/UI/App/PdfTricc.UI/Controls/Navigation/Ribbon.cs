using PdfTricc.UI.Themes;

namespace PdfTricc.UI.Controls;

/// <summary>Nút trên dải công cụ kiểu Word: nút lớn có biểu tượng ở trên và chữ ở dưới, nút nhỏ có biểu tượng bên trái.</summary>
public class RibbonButton : ShadButton
{
    public static readonly BindableProperty IconProperty =
        BindableProperty.Create(nameof(Icon), typeof(string), typeof(RibbonButton), string.Empty, propertyChanged: (b, _, _) => ((RibbonButton)b).Apply());

    public static readonly BindableProperty IsLargeProperty =
        BindableProperty.Create(nameof(IsLarge), typeof(bool), typeof(RibbonButton), false, propertyChanged: (b, _, _) => ((RibbonButton)b).ApplyShape());

    public static readonly BindableProperty IsActiveProperty =
        BindableProperty.Create(nameof(IsActive), typeof(bool), typeof(RibbonButton), false, propertyChanged: (b, _, _) => ((RibbonButton)b).ApplyColors());

    public static readonly BindableProperty IconSizeProperty =
        BindableProperty.Create(nameof(IconSize), typeof(double), typeof(RibbonButton), 0d, propertyChanged: (b, _, _) => ((RibbonButton)b).Apply());

    private readonly FontImageSource _image = new() { FontFamily = ShadTheme.FontIcon };

    public RibbonButton()
    {
        FontFamily = ShadTheme.FontRegular;
        FontSize = 12;
        CornerRadius = 6;
        MinimumWidthRequest = 28;
        MinimumHeightRequest = 24;
        VerticalOptions = LayoutOptions.Center;
        Variant = ButtonVariant.Ghost;
        ApplyShape();
    }

    public string Icon
    {
        get => (string)GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    /// <summary>Cỡ biểu tượng; 0 là theo loại nút.</summary>
    public double IconSize
    {
        get => (double)GetValue(IconSizeProperty);
        set => SetValue(IconSizeProperty, value);
    }

    public bool IsLarge
    {
        get => (bool)GetValue(IsLargeProperty);
        set => SetValue(IsLargeProperty, value);
    }

    /// <summary>Công cụ đang dùng: nền xanh nhạt, biểu tượng xanh.</summary>
    public bool IsActive
    {
        get => (bool)GetValue(IsActiveProperty);
        set => SetValue(IsActiveProperty, value);
    }

    public static readonly BindableProperty HasMenuProperty =
        BindableProperty.Create(nameof(HasMenu), typeof(bool), typeof(RibbonButton), false, propertyChanged: (b, _, _) => ((RibbonButton)b).ShowArrow());

    private const string MenuArrow = "▾";

    /// <summary>Bấm vào thì xổ xuống một danh sách: luôn có ▾, kể cả khi nút chỉ còn biểu tượng.</summary>
    public bool HasMenu
    {
        get => (bool)GetValue(HasMenuProperty);
        set => SetValue(HasMenuProperty, value);
    }

    private bool IsIconOnly => string.IsNullOrEmpty(Text) || Text == MenuArrow;

    protected override void OnPropertyChanged(string? propertyName = null)
    {
        base.OnPropertyChanged(propertyName);
        if (propertyName == nameof(Text))
        {
            ShowArrow();
        }
    }

    private void ShowArrow()
    {
        if (!HasMenu)
        {
            return;
        }

        if (string.IsNullOrEmpty(Text))
        {
            Text = MenuArrow;
        }
        else if (!Text.EndsWith(MenuArrow, StringComparison.Ordinal))
        {
            Text += " " + MenuArrow;
        }

        if (!IsLarge)
        {
            ContentLayout = new ButtonContentLayout(ButtonContentLayout.ImagePosition.Left, IsIconOnly ? 0 : 6);
            if (IsIconOnly && !IsSet(WidthRequestProperty))
            {
                Padding = new Thickness(3, 0); // mũi tên thêm vào mà nhóm không rộng ra bao nhiêu
            }
        }
    }

    private string? _label; // tên lệnh khi nút chỉ còn biểu tượng

    internal bool HasLabel => (_label is not null || !IsIconOnly) && !string.IsNullOrEmpty(Icon);

    /// <summary>Chỉ hiện biểu tượng, khi thanh công cụ hết chỗ.</summary>
    internal void Compact(bool on)
    {
        if (on && _label is null && HasLabel)
        {
            _label = Text;
            SemanticProperties.SetDescription(this, _label.TrimEnd(' ', MenuArrow[0]));
            Text = string.Empty;
        }
        else if (!on && _label is not null)
        {
            Text = _label;
            _label = null;
        }
    }

    internal void Tighten(bool on)
    {
        if (MinimumWidthRequest < 20)
        {
            return; // mũi tên nhỏ cạnh nút khác, không hẹp thêm được
        }

        if (IsLarge)
        {
            Padding = new Thickness(on ? 4 : 8, 4);
        }
        else if (IsIconOnly)
        {
            Padding = new Thickness(HasMenu ? on ? 2 : 3 : on ? 4 : 6, 0);
            MinimumWidthRequest = on ? 24 : 28;
        }
    }

    /// <summary>false là nền của nút đang dùng do <see cref="RibbonRail"/> vẽ.</summary>
    internal bool HasOwnMark { get; set; } = true;

    private void Apply()
    {
        var picture = AppIcons.IsPicture(Icon);
        _image.Glyph = picture ? string.Empty : Icon;
        _image.Size = IconSize > 0 ? IconSize : IsLarge ? 26 : 16;
        ApplyColors();
        ImageSource = picture ? ImageSource.FromFile(AppIcons.ForButton(Icon)) : _image;
    }

    // Tách khỏi Apply để đổi biểu tượng lúc đang chạy không làm mất cỡ đã đặt riêng cho nút.
    private void ApplyShape()
    {
        Apply();
        ContentLayout = IsLarge ? new ButtonContentLayout(ButtonContentLayout.ImagePosition.Top, 6) : new ButtonContentLayout(ButtonContentLayout.ImagePosition.Left, 6);
        Padding = IsLarge ? new Thickness(8, 4) : new Thickness(6, 0);
        HeightRequest = IsLarge ? 74 : 24;
        HorizontalOptions = IsLarge ? LayoutOptions.Center : LayoutOptions.Start;
    }

    protected override void ApplyColors()
    {
        base.ApplyColors();
        if (IsActive)
        {
            if (HasOwnMark)
            {
                this.SetToken(BackgroundColorProperty, ShadToken.Accent);
            }
            else
            {
                this.SetTransparent(BackgroundColorProperty);
            }

            _image.SetToken(FontImageSource.ColorProperty, ShadToken.Primary);
        }
        else
        {
            ToolTints.Apply(_image, FontImageSource.ColorProperty, Icon);
        }
    }
}

/// <summary>Một nhóm lệnh trên dải công cụ: tên nhóm ở dưới, vạch ngăn bên phải.</summary>
[ContentProperty(nameof(Body))]
public class RibbonGroup : Grid
{
    private readonly Label _title = new() { FontSize = 11, HorizontalOptions = LayoutOptions.Center };
    private const double Gap = 2; // bớt giữa các nút khi hết chỗ

    private View? _body;
    private string _fullTitle = string.Empty;

    /// <summary>Tên ngắn, dùng khi nhóm thu hẹp; để trống thì vẫn dùng <see cref="Title"/>.</summary>
    public string ShortTitle { get; set; } = string.Empty;

    internal IEnumerable<RibbonButton> Buttons => Inside<RibbonButton>(_body);

    internal void Compact(bool on, bool large)
    {
        foreach (var button in Buttons.Where(b => b.IsLarge == large))
        {
            button.Compact(on);
        }

        if (!large)
        {
            _title.Text = on && ShortTitle.Length > 0 ? ShortTitle : _fullTitle;
        }
    }

    internal void Tighten(bool on)
    {
        Margin = new Thickness(on ? 3 : 8, 0, 0, 0);
        ColumnSpacing = on ? 3 : 8;
        foreach (var row in Inside<HorizontalStackLayout>(_body))
        {
            row.Spacing += on ? -Gap : Gap;
        }

        foreach (var button in Buttons)
        {
            button.Tighten(on);
        }

        // Ô nhỏ như ô cỡ chữ (dưới 80) giữ nguyên, thu nữa thì không đọc được số.
        foreach (var select in Inside<SearchSelect>(_body).Where(s => s.WidthRequest >= 90))
        {
            select.WidthRequest += on ? -50 : 50;
        }

        foreach (var toggle in Inside<Toggle>(_body))
        {
            toggle.WidthRequest += on ? -6 : 6;
        }
    }

    private static IEnumerable<T> Inside<T>(IView? view) =>
        [.. view is T found ? new[] { found } : [], .. view is Layout layout ? layout.Children.SelectMany(Inside<T>) : []];

    public RibbonGroup()
    {
        RowDefinitions = [new(new GridLength(76)), new(new GridLength(18))];
        ColumnDefinitions = [new(GridLength.Auto), new(new GridLength(ShadTheme.Hairline))];
        ColumnSpacing = 8;
        Margin = new Thickness(8, 0, 0, 0);
        _title.SetToken(Label.TextColorProperty, ShadToken.MutedForeground);
        var line = new BoxView { WidthRequest = ShadTheme.Hairline, Margin = new Thickness(0, 2, 0, 4) };
        line.SetToken(BoxView.ColorProperty, ShadToken.Border);
        this.Add(_title, 0, 1);
        this.Add(line, 1, 0);
        this.SetRowSpan(line, 2);
    }

    public string Title
    {
        get => _fullTitle;
        set => _title.Text = _fullTitle = value;
    }

    /// <summary>Mũi tên nhỏ ở góc dưới bên phải, mở hộp thoại đầy đủ của nhóm như Word.</summary>
    public void AddLauncher(string tip, Action run)
    {
        var button = new RibbonButton
        {
            Icon = LucideIcons.SquareArrowOutDownRight, IconSize = 10, MinimumWidthRequest = 16, MinimumHeightRequest = 16, WidthRequest = 16, HeightRequest = 16, Padding = 0,
            HorizontalOptions = LayoutOptions.End,
        };
        ToolTipProperties.SetText(button, tip);
        button.Clicked += (_, _) => run();
        this.Add(button, 0, 1);
    }

    public View? Body
    {
        get => _body;
        set
        {
            if (_body is not null)
            {
                Children.Remove(_body);
            }

            _body = value;
            if (value is not null)
            {
                value.VerticalOptions = LayoutOptions.Center;
                this.Add(value, 0, 0);
            }
        }
    }
}

/// <summary>Các thẻ của dải công cụ: bấm tên thẻ nào thì hiện các nhóm của thẻ đó.</summary>
public class RibbonTabs : HorizontalStackLayout
{
    private readonly List<(ShadButton Button, BoxView Line, View Panel)> _tabs = [];
    private readonly Dictionary<View, Layout> _waiting = []; // thẻ chưa bấm tới lần nào và chỗ của nó

    /// <summary>Người dùng vừa bấm vào tên một thẻ.</summary>
    public event EventHandler? Picked;

    public void AddTab(string title, View panel)
    {
        // Dựng hết nút của mọi thẻ làm mở file chậm hẳn, nên thẻ nào bấm tới mới gắn vào.
        if (panel.Parent is Layout place)
        {
            place.Children.Remove(panel);
            panel.IsVisible = false;
            _waiting[panel] = place;
        }

        var button = new TabButton
        {
            Text = title,
            Variant = ButtonVariant.Ghost,
            FontFamily = ShadTheme.FontRegular,
            FontSize = 13,
            Padding = new Thickness(12, 0),
            HeightRequest = 28,
            MinimumHeightRequest = 28,
        };
        var line = new BoxView { HeightRequest = 3, CornerRadius = 1.5, Margin = new Thickness(12, 0), ScaleX = 0 };
        line.SetToken(BoxView.ColorProperty, ShadToken.Primary);
        _tabs.Add((button, line, panel));
        button.Clicked += (_, _) =>
        {
            Select(panel);
            Picked?.Invoke(this, EventArgs.Empty);
        };
        Children.Add(new VerticalStackLayout { Children = { button, line } });
    }

    public void Select(View panel)
    {
        if (_waiting.Remove(panel, out var place))
        {
            place.Children.Add(panel);
        }

        foreach (var (button, line, view) in _tabs)
        {
            var on = view == panel;
            if (on && !view.IsVisible)
            {
                view.IsVisible = true;
                Motion.Enter(view, fromX: 10);
            }
            else
            {
                view.IsVisible = on;
            }

            Motion.Stretch(line, on);
            button.FontFamily = on ? ShadTheme.FontSemibold : ShadTheme.FontRegular;
        }
    }

    /// <summary>Tên thẻ không đổi nền khi rê chuột; thẻ đang mở đã có vạch xanh bên dưới.</summary>
    private sealed class TabButton : ShadButton
    {
        protected override void ApplyColors()
        {
            base.ApplyColors();
            this.SetTransparent(BackgroundColorProperty);
        }
    }
}
