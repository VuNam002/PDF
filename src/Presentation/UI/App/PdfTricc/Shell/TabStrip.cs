using System.ComponentModel;
using Microsoft.Maui.Controls.Shapes;
using PdfTricc.UI.Controls;
using PdfTricc.UI.Themes;

namespace PdfTricc;

/// <summary>
/// Hàng tab ở mép trên cửa sổ và nút + mở trang chủ. Mỗi tab là một viên bo tròn nằm giữa hàng: tab đang xem có nền sáng và viền mảnh, các tab khác ngăn nhau bằng vạch.
/// Tab trang chủ chỉ rộng vừa tên.
/// Nhiều tab thì tab hẹp lại, hẹp hết mức mới phải cuộn.
/// </summary>
internal sealed class TabStrip : Grid
{
    public const double RowHeight = 40;

    private const double Widest = 220;
    private const double Narrowest = 96;
    private const double Roomy = 130; // hẹp hơn thì chỉ tab đang xem có nút đóng, chừa chỗ cho tên
    private const double HomeWidth = 122;
    private const double CloseWidth = 24; // nút đóng làm tab trang chủ rộng thêm chừng này
    private const double TabHeight = 30;
    private const double Edge = 8; // lề hai đầu hàng tab
    private const double Gap = 4;
    private const int Corner = 8;
    private const double Reserved = 150 + 48; // ba nút của cửa sổ, và một khoảng trống để kéo cửa sổ

    private readonly AppTabs _tabs;
    private readonly List<TabItem> _items = [];
    private readonly HorizontalStackLayout _row = new() { Padding = new Thickness(Edge, 0, Gap, 0), Spacing = Gap };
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
        var add = new RibbonButton { Icon = LucideIcons.Plus, IconSize = 16, WidthRequest = TabHeight, HeightRequest = TabHeight, MinimumWidthRequest = TabHeight, MinimumHeightRequest = TabHeight, CornerRadius = Corner, Padding = 0, VerticalOptions = LayoutOptions.Center };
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

        var left = _items.Take(at).Sum(i => i.WidthRequest + Gap);
        var right = Edge + left + _items[at].WidthRequest + Gap;
        var to = Math.Clamp(_scroll.ScrollX, Math.Min(left, right - _scroll.Width), left);
        _scroll.ScrollToAsync(to, 0, false).FireAndForget();
    }

    private void Arrange()
    {
        if (Width <= 0 || _items.Count == 0)
        {
            return;
        }

        var room = Math.Max(Narrowest, Width - Edge - Gap - TabHeight - Reserved);
        var home = _items.Where(i => i.Tab.Route == RouteNames.Home).ToList();
        var files = _items.Count - home.Count;
        var forFiles = room - Gap * (_items.Count - 1) - home.Sum(HomeSize);
        var each = files == 0 ? Widest : Math.Clamp(Math.Floor(forFiles / files), Narrowest, Widest);
        foreach (var item in _items)
        {
            var isHome = item.Tab.Route == RouteNames.Home;
            item.WidthRequest = isHome ? HomeSize(item) : each;
            item.IsNarrow = !isHome && each < Roomy;
        }

        var row = Math.Min(room, _items.Sum(i => i.WidthRequest) + Gap * (_items.Count - 1)) + Edge + Gap;
        _scroll.WidthRequest = row;
        Used = row + TabHeight;
        UsedChanged?.Invoke(this, EventArgs.Empty);
    }

    private static double HomeSize(TabItem item) => HomeWidth + (item.CanClose ? CloseWidth : 0);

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
        private readonly Border _active = new() { InputTransparent = true, IsVisible = false, StrokeThickness = ShadTheme.Hairline, StrokeShape = new RoundRectangle { CornerRadius = Corner } };
        private readonly Border _hover = new() { InputTransparent = true, StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = Corner }, Opacity = 0 };
        private readonly BoxView _line = new() { InputTransparent = true, WidthRequest = ShadTheme.Hairline, HeightRequest = 14, TranslationX = (Gap + 1) / 2, HorizontalOptions = LayoutOptions.End, VerticalOptions = LayoutOptions.Center };
        private readonly Label _title = new() { FontSize = 12.5, VerticalOptions = LayoutOptions.Center, LineBreakMode = LineBreakMode.TailTruncation, MaxLines = 1, InputTransparent = true };
        private readonly Label _dot = new() { Text = "●", FontSize = 9, VerticalOptions = LayoutOptions.Center, TextColor = ShadcnColors.AccentAmber, InputTransparent = true };
        private readonly RibbonButton _close = new() { Icon = LucideIcons.X, IconSize = 13, WidthRequest = 22, HeightRequest = 22, MinimumWidthRequest = 22, MinimumHeightRequest = 22, CornerRadius = 6, VerticalOptions = LayoutOptions.Center, Padding = 0, HorizontalOptions = LayoutOptions.Center };

        private bool _canClose = true;
        private bool _isNarrow;
        private bool _isHovered;

        public TabItem(AppTab tab, AppTabs tabs)
        {
            Tab = tab;
            VerticalOptions = LayoutOptions.Center;
            HeightRequest = TabHeight;
            _active.SetToken(BackgroundColorProperty, ShadToken.Card);
            _active.SetTokenBrush(Border.StrokeProperty, ShadToken.Border);
            _hover.SetToken(BackgroundColorProperty, ShadToken.SecondaryHover);
            _line.SetToken(BoxView.ColorProperty, ShadToken.MutedForeground);
            _line.Opacity = 0.35;
            View icon = tab.Editor is null && tab.Word is null
                ? new ShadIcon { Glyph = tab.Route == RouteNames.Home ? LucideIcons.House : LucideIcons.Repeat, Size = 14 }
                : new Image { Source = tab.Word is null ? AppIcons.Pdf : AppIcons.Word, WidthRequest = 16, HeightRequest = 16, Aspect = Aspect.AspectFit };
            (icon.VerticalOptions, icon.InputTransparent) = (LayoutOptions.Center, true);
            var content = new Grid
            {
                Padding = new Thickness(12, 0, 6, 0),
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
