using System.ComponentModel;
using Microsoft.Maui.Controls.Shapes;
using PdfTricc.UI.Controls;
using PdfTricc.UI.Themes;

namespace PdfTricc;

/// <summary>
/// Hàng tab ở mép trên cửa sổ và nút + mở trang chủ. Tab đang xem liền một mảng với dải công cụ bên dưới, các tab khác ngăn nhau bằng vạch mảnh.
/// Nhiều tab thì tab hẹp lại, hẹp hết mức mới phải cuộn.
/// </summary>
internal sealed class TabStrip : Grid
{
    public const double RowHeight = 40;

    private const double Widest = 220;
    private const double Narrowest = 96;
    private const double Roomy = 130; // hẹp hơn thì chỉ tab đang xem có nút đóng, chừa chỗ cho tên
    private const double TabHeight = 34;
    private const double Curve = 8; // bo góc trên, và chỗ loe ra ở chân tab đang xem
    private const double AddSize = 30;
    private const double Reserved = 150 + 48; // ba nút của cửa sổ, và một khoảng trống để kéo cửa sổ

    private readonly AppTabs _tabs;
    private readonly List<TabItem> _items = [];
    private readonly HorizontalStackLayout _row = new() { Padding = new Thickness(Curve, 0) };
    private readonly ScrollView _scroll;

    public TabStrip(AppTabs tabs)
    {
        _tabs = tabs;
        HeightRequest = RowHeight;
        ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Star)];
        this.SetToken(BackgroundColorProperty, ShadToken.Secondary);
        _scroll = new ScrollView
        {
            Orientation = ScrollOrientation.Horizontal,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Never,
            VerticalScrollBarVisibility = ScrollBarVisibility.Never,
            Content = _row,
        };
        var add = new RibbonButton { Icon = LucideIcons.Plus, IconSize = 16, WidthRequest = AddSize, HeightRequest = AddSize, CornerRadius = 15, Margin = new Thickness(0, 4, 0, 0), Padding = 0, HorizontalOptions = LayoutOptions.Center };
        ToolTipProperties.SetText(add, "Tab mới: mở trang chủ để chọn thêm file");
        SemanticProperties.SetDescription(add, "Tab mới");
        HideFocusRing(add);
        add.Clicked += (_, _) => tabs.OpenPageAsync(RouteNames.Home).FireAndForget();
        this.Add(_scroll, 0);
        this.Add(add, 1);
        SizeChanged += (_, _) => Arrange();
        _row.SizeChanged += (_, _) => Dispatcher.Dispatch(RevealActive); // tab vừa thêm phải dàn xong mới cuộn tới được
        tabs.Changed += (_, _) => Update();
        Update();
    }

    /// <summary>Bề ngang đã dùng tính từ mép trái; phần còn lại để kéo cửa sổ.</summary>
    public double Used { get; private set; }

    public event EventHandler? UsedChanged;

    private void Update()
    {
        foreach (var gone in _items.Where(i => !_tabs.Items.Contains(i.Tab)).ToList())
        {
            gone.Detach();
            _items.Remove(gone);
            _row.Children.Remove(gone);
        }

        for (var i = 0; i < _tabs.Items.Count; i++)
        {
            if (i >= _items.Count || _items[i].Tab != _tabs.Items[i])
            {
                var item = new TabItem(_tabs.Items[i], _tabs);
                item.HoverChanged += (_, _) => DrawLines();
                _items.Insert(i, item);
                _row.Children.Insert(i, item);
            }
        }

        foreach (var item in _items)
        {
            item.CanClose = _items.Count > 1 || item.Tab.Route != RouteNames.Home; // đóng nốt trang chủ thì cũng lại hiện trang chủ
        }

        Arrange();
        DrawLines();
        Dispatcher.Dispatch(RevealActive);
    }

    // Vạch ngăn chỉ nằm giữa hai tab cùng chìm; cạnh tab đang xem hoặc đang rê chuột thì nền của tab đó đã đủ tách.
    private void DrawLines()
    {
        for (var i = 0; i < _items.Count; i++)
        {
            _items[i].HasLine = i + 1 < _items.Count && !_items[i].IsRaised && !_items[i + 1].IsRaised;
        }
    }

    private void RevealActive()
    {
        var at = _items.FindIndex(i => i.Tab.IsActive);
        if (at < 0 || _row.Width <= _scroll.Width)
        {
            return;
        }

        var each = _items[at].WidthRequest;
        var left = at * each; // tính cả hai chỗ loe
        var to = Math.Clamp(_scroll.ScrollX, left + each + 2 * Curve - _scroll.Width, left);
        _scroll.ScrollToAsync(to, 0, false).FireAndForget();
    }

    private void Arrange()
    {
        if (Width <= 0 || _items.Count == 0)
        {
            return;
        }

        var room = Math.Max(Narrowest, Width - 2 * Curve - AddSize - Reserved);
        var each = Math.Clamp(Math.Floor(room / _items.Count), Narrowest, Widest);
        foreach (var item in _items)
        {
            item.WidthRequest = each;
            item.IsNarrow = each < Roomy;
        }

        var row = Math.Min(room, _items.Count * each) + 2 * Curve;
        _scroll.WidthRequest = row;
        Used = row + AddSize;
        UsedChanged?.Invoke(this, EventArgs.Empty);
    }

    // Màn của tab vừa rời bị ẩn thì Windows đưa tiêu điểm về nút đầu cửa sổ, tức một nút ở hàng này; đừng khoanh đen nó.
    private static void HideFocusRing(Button button)
    {
#if WINDOWS
        button.HandlerChanged += (_, _) =>
        {
            if (button.Handler?.PlatformView is Microsoft.UI.Xaml.UIElement element)
            {
                element.UseSystemFocusVisuals = false;
            }
        };
#endif
    }

    private sealed class TabItem : Grid
    {
        private readonly HitButton _back = new() { Variant = ButtonVariant.Ghost, CornerRadius = 0, Padding = 0, HeightRequest = TabHeight, MinimumHeightRequest = TabHeight };
        private readonly Grid _active = new() { InputTransparent = true, IsVisible = false };
        private readonly Border _hover = new() { InputTransparent = true, StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 7 }, Margin = new Thickness(3, 1, 3, 5), Opacity = 0 };
        private readonly BoxView _line = new() { InputTransparent = true, WidthRequest = 1, HeightRequest = 16, Margin = new Thickness(0, 0, 0, 4), HorizontalOptions = LayoutOptions.End, VerticalOptions = LayoutOptions.Center };
        private readonly Label _title = new() { FontSize = 12.5, VerticalOptions = LayoutOptions.Center, LineBreakMode = LineBreakMode.TailTruncation, MaxLines = 1, InputTransparent = true };
        private readonly Label _dot = new() { Text = "●", FontSize = 9, VerticalOptions = LayoutOptions.Center, TextColor = ShadcnColors.AccentAmber, InputTransparent = true };
        private readonly RibbonButton _close = new() { Icon = LucideIcons.X, IconSize = 13, WidthRequest = 22, HeightRequest = 22, MinimumWidthRequest = 22, MinimumHeightRequest = 22, Margin = new Thickness(0, 2, 0, 0), Padding = 0, HorizontalOptions = LayoutOptions.Center };

        private bool _canClose = true;
        private bool _isNarrow;
        private bool _isHovered;

        public TabItem(AppTab tab, AppTabs tabs)
        {
            Tab = tab;
            VerticalOptions = LayoutOptions.End;
            HeightRequest = TabHeight;
            BuildActive();
            _hover.SetToken(BackgroundColorProperty, ShadToken.SecondaryHover);
            _line.SetToken(BoxView.ColorProperty, ShadToken.MutedForeground);
            _line.Opacity = 0.35;
            View icon = tab.Editor is null
                ? new ShadIcon { Glyph = tab.Route == RouteNames.Home ? LucideIcons.House : LucideIcons.Repeat, Size = 14 }
                : new Image { Source = AppIcons.Pdf, WidthRequest = 16, HeightRequest = 16, Aspect = Aspect.AspectFit };
            (icon.VerticalOptions, icon.InputTransparent) = (LayoutOptions.Center, true);
            var content = new Grid
            {
                Padding = new Thickness(12, 0, 8, 2),
                ColumnSpacing = 8,
                ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto)],
                InputTransparent = true,
                CascadeInputTransparent = false,
            };
            content.Add(icon, 0);
            content.Add(_title, 1);
            content.Add(_dot, 2);
            content.Add(_close, 3);
            Children.Add(_active);
            Children.Add(_hover);
            Children.Add(_line);
            Children.Add(_back);
            Children.Add(content);
            ToolTipProperties.SetText(_close, "Đóng (Ctrl+W)");
            var pointer = new PointerGestureRecognizer();
            pointer.PointerEntered += (_, _) => SetHover(true);
            pointer.PointerExited += (_, _) => SetHover(false);
            GestureRecognizers.Add(pointer);
            HideFocusRing(_back);
            HideFocusRing(_close);
            _back.Clicked += (_, _) => tabs.SelectAsync(tab).FireAndForget();
            _close.Clicked += (_, _) => tabs.CloseAsync(tab).FireAndForget();
#if WINDOWS
            _back.HandlerChanged += (_, _) =>
            {
                if (_back.Handler?.PlatformView is Microsoft.UI.Xaml.UIElement element)
                {
                    // Nút chỉ nhận chuột trái; bấm nút giữa để đóng tab như trình duyệt.
                    element.AddHandler(Microsoft.UI.Xaml.UIElement.PointerPressedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler((_, e) =>
                    {
                        if (CanClose && e.GetCurrentPoint(null).Properties.IsMiddleButtonPressed)
                        {
                            tabs.CloseAsync(tab).FireAndForget();
                        }
                    }), true);
                }
            };
#endif
            tab.PropertyChanged += OnTabChanged;
            Show();
        }

        public AppTab Tab { get; }

        public event EventHandler? HoverChanged;

        /// <summary>Có nền riêng: đang xem hoặc đang rê chuột.</summary>
        public bool IsRaised => Tab.IsActive || _isHovered;

        public bool HasLine
        {
            set => _line.IsVisible = value;
        }

        // Bo hai góc trên; chân loe ra hai bên để nối liền với dải công cụ.
        private void BuildActive()
        {
            var body = new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(Curve, Curve, 0, 0) } };
            body.SetToken(BackgroundColorProperty, ShadToken.Card);
            _active.Children.Add(body);
            _active.Children.Add(Foot("M0,8 A8,8 0 0 0 8,0 L8,8 Z", LayoutOptions.Start, 1 - Curve));
            _active.Children.Add(Foot("M8,8 A8,8 0 0 1 0,0 L0,8 Z", LayoutOptions.End, Curve - 1));
        }

        private static View Foot(string shape, LayoutOptions side, double shift)
        {
            var foot = new Microsoft.Maui.Controls.Shapes.Path
            {
                Data = (Geometry)new PathGeometryConverter().ConvertFromInvariantString(shape)!,
                WidthRequest = Curve,
                HeightRequest = Curve,
                HorizontalOptions = side,
                VerticalOptions = LayoutOptions.End,
                TranslationX = shift, // lề âm thì bị đo thành rộng 0 và không vẽ; chờm 1 để không hở khe
            };
            foot.SetAppTheme<Brush>(Shape.FillProperty, new SolidColorBrush(ShadcnColors.Card), new SolidColorBrush(ShadcnColors.DarkCard));
            return foot;
        }

        private void SetHover(bool hover)
        {
            _isHovered = hover;
            ShowHover();
            HoverChanged?.Invoke(this, EventArgs.Empty);
        }

        private void ShowHover() => Motion.Fade(_hover, show: _isHovered && !Tab.IsActive);

        public bool CanClose
        {
            get => _canClose;
            set
            {
                _canClose = value;
                ShowClose();
            }
        }

        public bool IsNarrow
        {
            set
            {
                _isNarrow = value;
                ShowClose();
            }
        }

        private void ShowClose() => _close.IsVisible = _canClose && (Tab.IsActive || !_isNarrow);

        public void Detach() => Tab.PropertyChanged -= OnTabChanged;

        private void OnTabChanged(object? sender, PropertyChangedEventArgs e) => Show();

        private void Show()
        {
            _title.Text = Tab.Title;
            _title.FontFamily = Tab.IsActive ? ShadTheme.FontSemibold : ShadTheme.FontRegular;
            _title.SetToken(Label.TextColorProperty, Tab.IsActive ? ShadToken.Foreground : ShadToken.MutedForeground);
            _dot.IsVisible = Tab.HasUnsavedChanges;
            _active.IsVisible = Tab.IsActive;
            ZIndex = Tab.IsActive ? 1 : 0; // chân loe đè lên tab bên cạnh
            ShowHover();
            ShowClose();
            ToolTipProperties.SetText(_back, Tab.HasUnsavedChanges ? $"{Tab.Tip} (chưa lưu)" : Tab.Tip);
            SemanticProperties.SetDescription(_back, $"Tab {Tab.Title}");
            SemanticProperties.SetDescription(_close, $"Đóng {Tab.Title}");
        }
    }

    // Chỉ để nhận bấm; nền của tab do các mảng bên dưới vẽ.
    private sealed class HitButton : ShadButton
    {
        protected override bool ShrinksOnPress => false;

        protected override void ApplyColors()
        {
            base.ApplyColors();
            this.SetTransparent(BackgroundColorProperty);
        }
    }
}
