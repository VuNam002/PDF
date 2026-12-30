using System.Collections.ObjectModel;
using System.Windows.Input;
using PdfTricc.UI.Themes;
using Microsoft.Maui.Controls.Shapes;

namespace PdfTricc.UI.Controls;

[ContentProperty(nameof(Children))]
public class SidebarItem : BindableObject
{
    public static readonly BindableProperty IsExpandedProperty =
        BindableProperty.Create(nameof(IsExpanded), typeof(bool), typeof(SidebarItem), false);

    /// <summary>Các mục con (kiểu shadcn "collapsible": mục cha có mũi tên, mục con thụt vào kèm vạch dọc bên trái).</summary>
    public ObservableCollection<SidebarItem> Children { get; } = [];

    /// <summary>Mục cha đang mở rộng để hiện các mục con.</summary>
    public bool IsExpanded
    {
        get => (bool)GetValue(IsExpandedProperty);
        set => SetValue(IsExpandedProperty, value);
    }

    public static readonly BindableProperty TextProperty =
        BindableProperty.Create(nameof(Text), typeof(string), typeof(SidebarItem), string.Empty);

    public static readonly BindableProperty IconProperty =
        BindableProperty.Create(nameof(Icon), typeof(string), typeof(SidebarItem), string.Empty);

    public static readonly BindableProperty GroupProperty =
        BindableProperty.Create(nameof(Group), typeof(string), typeof(SidebarItem), string.Empty);

    public static readonly BindableProperty RouteProperty =
        BindableProperty.Create(nameof(Route), typeof(string), typeof(SidebarItem), string.Empty);

    public static readonly BindableProperty CommandProperty =
        BindableProperty.Create(nameof(Command), typeof(ICommand), typeof(SidebarItem), null);

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public string Icon
    {
        get => (string)GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public string Group
    {
        get => (string)GetValue(GroupProperty);
        set => SetValue(GroupProperty, value);
    }

    public string Route
    {
        get => (string)GetValue(RouteProperty);
        set => SetValue(RouteProperty, value);
    }

    public ICommand? Command
    {
        get => (ICommand?)GetValue(CommandProperty);
        set => SetValue(CommandProperty, value);
    }
}

public class ShadSidebar : Border
{
    public static readonly BindableProperty SelectedItemProperty =
        BindableProperty.Create(nameof(SelectedItem), typeof(SidebarItem), typeof(ShadSidebar), null, BindingMode.TwoWay,
            propertyChanged: (b, _, n) =>
            {
                var bar = (ShadSidebar)b;
                // Chỉ tự mở mục cha khi chọn một mục con; bấm mũi tên để đóng thì không bị mở lại.
                if (n is SidebarItem active && bar.ParentOf(active) is { } owner)
                {
                    owner.IsExpanded = true;
                }

                bar.Render();
            });

    public static readonly BindableProperty HeaderProperty =
        BindableProperty.Create(nameof(Header), typeof(View), typeof(ShadSidebar), null,
            propertyChanged: (b, _, _) => ((ShadSidebar)b).Render());

    public static readonly BindableProperty FooterProperty =
        BindableProperty.Create(nameof(Footer), typeof(View), typeof(ShadSidebar), null,
            propertyChanged: (b, _, _) => ((ShadSidebar)b).Render());

    public static readonly BindableProperty IsCollapsedProperty =
        BindableProperty.Create(nameof(IsCollapsed), typeof(bool), typeof(ShadSidebar), false,
            propertyChanged: (b, _, _) => ((ShadSidebar)b).Render());

    /// <summary>Độ mờ của mọi nhãn chữ (0 = ẩn, 1 = rõ). Chạy theo hiệu ứng giãn/co; header/footer ngoài có thể gắn Opacity vào đây cho đồng bộ.</summary>
    public static readonly BindableProperty LabelOpacityProperty =
        BindableProperty.Create(nameof(LabelOpacity), typeof(double), typeof(ShadSidebar), 1d,
            propertyChanged: (b, _, _) => ((ShadSidebar)b).ApplyLabelOpacity());

    private readonly List<View> _labels = [];
    private bool _builtCollapsed;

    public double LabelOpacity
    {
        get => (double)GetValue(LabelOpacityProperty);
        set => SetValue(LabelOpacityProperty, value);
    }

    private void ApplyLabelOpacity()
    {
        var value = LabelOpacity;
        foreach (var label in _labels)
        {
            label.Opacity = value;
        }
    }

    private T Label<T>(T view) where T : View
    {
        _labels.Add(view);
        view.Opacity = LabelOpacity;
        return view;
    }

    public ShadSidebar()
    {
        StrokeThickness = 0;
        Stroke = Colors.Transparent;
        Padding = new Thickness(8);
        StrokeShape = new Rectangle();
        this.SetToken(BackgroundColorProperty, ShadToken.Sidebar);
        Items.CollectionChanged += (_, _) => Render();
        Render();
    }

    public event EventHandler<SidebarItem>? ItemInvoked;

    public ObservableCollection<SidebarItem> Items { get; } = [];

    /// <summary>Tìm mục (kể cả mục con) theo route.</summary>
    public SidebarItem? Find(string route) =>
        Items.SelectMany(i => new[] { i }.Concat(i.Children))
            .FirstOrDefault(i => string.Equals(i.Route, route, StringComparison.OrdinalIgnoreCase));

    /// <summary>Mục cha của một mục con, hoặc null nếu là mục gốc.</summary>
    public SidebarItem? ParentOf(SidebarItem child) => Items.FirstOrDefault(i => i.Children.Contains(child));

    public SidebarItem? SelectedItem
    {
        get => (SidebarItem?)GetValue(SelectedItemProperty);
        set => SetValue(SelectedItemProperty, value);
    }

    public View? Header
    {
        get => (View?)GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    public View? Footer
    {
        get => (View?)GetValue(FooterProperty);
        set => SetValue(FooterProperty, value);
    }

    public bool IsCollapsed
    {
        get => (bool)GetValue(IsCollapsedProperty);
        set => SetValue(IsCollapsedProperty, value);
    }

    private void Render()
    {
        var collapsing = IsCollapsed;
        var target = collapsing ? 56d : 256d;
        var from = WidthRequest > 0 ? WidthRequest : target;
        if (AnimateWidth && Math.Abs(from - target) > 0.5 && IsLoaded)
        {
            // Thu: nhãn mờ dần trước, rồi khung co lại, xong mới bỏ nhãn. Mở: dựng nhãn (đang mờ hẳn), khung giãn ra, nhãn rõ dần ở nửa sau.
            this.AbortAnimation(WidthAnimation);
            if (!collapsing && _builtCollapsed)
            {
                LabelOpacity = 0;
                BuildContent();
            }

            WidthAnimationStarting?.Invoke(this, target);
            var animation = new Animation();
            var startOpacity = LabelOpacity;
            if (collapsing)
            {
                animation.Add(0, 0.45, new Animation(v => LabelOpacity = v, startOpacity, 0, Easing.CubicIn));
                animation.Add(0.15, 1, new Animation(v => WidthRequest = v, from, target, Easing.CubicInOut));
            }
            else
            {
                animation.Add(0, 1, new Animation(v => WidthRequest = v, from, target, Easing.CubicOut));
                animation.Add(0.4, 1, new Animation(v => LabelOpacity = v, startOpacity, 1, Easing.CubicOut));
            }

            animation.Commit(this, WidthAnimation, 16, 300, null, (_, cancelled) =>
            {
                if (cancelled)
                {
                    return;
                }

                WidthRequest = target;
                if (collapsing)
                {
                    BuildContent();
                }
                else
                {
                    LabelOpacity = 1;
                }

                WidthAnimationFinished?.Invoke(this, EventArgs.Empty);
            });
            return;
        }

        WidthRequest = target;
        LabelOpacity = collapsing ? 0 : 1;
        BuildContent();
    }

    private const string WidthAnimation = "SidebarWidth";

    /// <summary>Báo trước khi bắt đầu giãn/co (kèm chiều rộng đích) để trang cố định bề ngang vùng nội dung, tránh dàn lại cả bảng lớn ở mỗi khung hình.</summary>
    public event EventHandler<double>? WidthAnimationStarting;

    public event EventHandler? WidthAnimationFinished;

    /// <summary>Hiệu ứng giãn/co chiều rộng. Chỉ mượt khi trang cố định bề ngang nội dung trong lúc chạy (xem <see cref="WidthAnimationStarting"/>), nếu không bảng lớn bên cạnh dàn lại mỗi khung hình.</summary>
    public bool AnimateWidth { get; set; }

    private void BuildContent()
    {
        if (Content is Grid previous)
        {
            previous.Children.Clear();
        }

        _builtCollapsed = IsCollapsed;
        _labels.Clear();
        var menu = new VerticalStackLayout { Spacing = 2 };
        foreach (var group in Items.GroupBy(i => i.Group))
        {
            if (!string.IsNullOrWhiteSpace(group.Key) && !IsCollapsed)
            {
                var title = Shad.Text(group.Key, 12, false, ShadToken.MutedForeground);
                title.Padding = new Thickness(12, 6, 12, 2);
                menu.Children.Add(Label(title));
            }

            foreach (var item in group)
            {
                menu.Children.Add(item.Children.Count > 0 ? BuildParent(item) : BuildItem(item));
            }
        }

        var grid = new Grid { RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star), new RowDefinition(GridLength.Auto) }, RowSpacing = 4 };
        if (Header is not null)
        {
            grid.Add(Header, 0, 0);
        }

        grid.Add(new ScrollView { Content = menu }, 0, 1);
        if (Footer is not null)
        {
            grid.Add(Footer, 0, 2);
        }

        Content = grid;
    }

    /// <summary>Mục cha có mục con: hàng có mũi tên quay khi mở, bên dưới là danh sách con thụt vào có vạch dọc bên trái.</summary>
    private View BuildParent(SidebarItem item)
    {
        var childSelected = item.Children.Any(c => ReferenceEquals(c, SelectedItem));
        var row = new HorizontalStackLayout { Spacing = 8 };
        if (!string.IsNullOrEmpty(item.Icon))
        {
            row.Children.Add(Shad.IconView(item.Icon, 16, ShadToken.Foreground));
        }

        var header = row;
        View headerView = header;
        if (!IsCollapsed)
        {
            var grid = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) }, ColumnSpacing = 8 };
            row.Children.Add(Label(Shad.Text(item.Text, 14, childSelected, ShadToken.Foreground)));
            grid.Add(row, 0, 0);
            var chevron = Shad.Icon(item.IsExpanded ? LucideIcons.ChevronDown : LucideIcons.ChevronRight, 14, ShadToken.MutedForeground);
            chevron.VerticalOptions = LayoutOptions.Center;
            grid.Add(Label(chevron), 1, 0);
            headerView = grid;
        }

        var button = new Border
        {
            Content = headerView,
            Padding = new Thickness(12, 7, IsCollapsed ? 2 : 12, 7), // thu gọn: bớt lề phải để biểu tượng không bị cắt
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 6 },
        };
        Shad.OnHover(button, hover =>
        {
            if (hover)
            {
                button.SetToken(BackgroundColorProperty, ShadToken.Hover);
            }
            else
            {
                button.SetTransparent(BackgroundColorProperty);
            }
        });
        Shad.OnTap(button, () =>
        {
            if (IsCollapsed)
            {
                // Thanh bên thu gọn không có chỗ cho mục con: bấm mục cha thì mở thẳng mục con đầu tiên.
                var first = item.Children[0];
                SelectedItem = first;
                ItemInvoked?.Invoke(this, first);
                return;
            }

            item.IsExpanded = !item.IsExpanded;
            BuildContent();
        });

        var box = new VerticalStackLayout { Spacing = 2 };
        box.Children.Add(button);
        if (item.IsExpanded && !IsCollapsed)
        {
            var list = new VerticalStackLayout { Spacing = 2, Padding = new Thickness(10, 2, 0, 2) };
            foreach (var child in item.Children)
            {
                list.Children.Add(BuildChild(child));
            }

            var line = new BoxView { WidthRequest = ShadTheme.Hairline, HorizontalOptions = LayoutOptions.Start };
            line.SetToken(BoxView.ColorProperty, ShadToken.Border);
            var wrap = new Grid { Margin = new Thickness(14, 0, 0, 0) };
            wrap.Children.Add(line);
            wrap.Children.Add(list);
            box.Children.Add(Label(wrap));
        }

        return box;
    }

    private static View ChildContent(SidebarItem item, bool selected)
    {
        var color = selected ? ShadToken.AccentForeground : ShadToken.Foreground;
        var row = new HorizontalStackLayout { Spacing = 8 };
        if (!string.IsNullOrEmpty(item.Icon))
        {
            row.Children.Add(Shad.IconView(item.Icon, 16, color));
        }

        row.Children.Add(Shad.Text(item.Text, 14, selected, color));
        return row;
    }

    private View BuildChild(SidebarItem item)
    {
        var selected = ReferenceEquals(item, SelectedItem);
        var border = new Border
        {
            Content = ChildContent(item, selected),
            Padding = new Thickness(8, 5),
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 6 },
        };
        if (selected)
        {
            border.SetToken(BackgroundColorProperty, ShadToken.Accent);
        }
        else
        {
            Shad.OnHover(border, hover =>
            {
                if (hover)
                {
                    border.SetToken(BackgroundColorProperty, ShadToken.Hover);
                }
                else
                {
                    border.SetTransparent(BackgroundColorProperty);
                }
            });
        }

        Shad.OnTap(border, () =>
        {
            SelectedItem = item;
            ItemInvoked?.Invoke(this, item);
            if (item.Command?.CanExecute(item.Route) == true)
            {
                item.Command.Execute(item.Route);
            }
        });
        return border;
    }

    private View BuildItem(SidebarItem item)
    {
        var selected = ReferenceEquals(item, SelectedItem);
        var row = new HorizontalStackLayout { Spacing = 8 };
        if (!string.IsNullOrEmpty(item.Icon))
        {
            row.Children.Add(Shad.IconView(item.Icon, 16, selected ? ShadToken.AccentForeground : ShadToken.Foreground));
        }

        if (!IsCollapsed || string.IsNullOrEmpty(item.Icon))
        {
            var text = Shad.Text(item.Text, 14, selected, selected ? ShadToken.AccentForeground : ShadToken.Foreground);
            row.Children.Add(string.IsNullOrEmpty(item.Icon) ? text : Label(text));
        }

        var border = new Border
        {
            Content = row,
            Padding = new Thickness(12, 7, IsCollapsed ? 2 : 12, 7), // thu gọn: bớt lề phải để biểu tượng không bị cắt
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 6 }
        };
        if (selected)
        {
            border.SetToken(BackgroundColorProperty, ShadToken.Accent);
        }
        else
        {
            Shad.OnHover(border, hover =>
            {
                if (hover)
                {
                    border.SetToken(BackgroundColorProperty, ShadToken.Hover);
                }
                else
                {
                    border.SetTransparent(BackgroundColorProperty);
                }
            });
        }

        Shad.OnTap(border, () =>
        {
            SelectedItem = item;
            ItemInvoked?.Invoke(this, item);
            if (item.Command?.CanExecute(item.Route) == true)
            {
                item.Command.Execute(item.Route);
            }
        });
        return border;
    }
}

public class Resizable : Grid
{
    public static readonly BindableProperty LeadingWidthProperty =
        BindableProperty.Create(nameof(LeadingWidth), typeof(double), typeof(Resizable), 280d,
            propertyChanged: (b, _, n) => ((Resizable)b).ColumnDefinitions[0].Width = new GridLength((double)n));

    private double _start;

    public Resizable()
    {
        ColumnDefinitions.Add(new ColumnDefinition(new GridLength(280)));
        ColumnDefinitions.Add(new ColumnDefinition(new GridLength(ShadTheme.Hairline)));
        ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        var handle = new BoxView { WidthRequest = 5, HorizontalOptions = LayoutOptions.Center, Color = Colors.Transparent };
        var line = new Separator { Orientation = ShadOrientation.Vertical };
        var pan = new PanGestureRecognizer();
        pan.PanUpdated += (_, e) =>
        {
            if (e.StatusType == GestureStatus.Started)
            {
                _start = LeadingWidth;
            }
            else if (e.StatusType == GestureStatus.Running)
            {
                LeadingWidth = Math.Clamp(_start + e.TotalX, MinLeading, Math.Max(MinLeading, Width - MinTrailing));
            }
        };
        handle.GestureRecognizers.Add(pan);
        SetColumn((BindableObject)line, 1);
        SetColumn((BindableObject)handle, 1);
        Children.Add(line);
        Children.Add(handle);
    }

    public double MinLeading { get; set; } = 120;

    public double MinTrailing { get; set; } = 160;

    public double LeadingWidth
    {
        get => (double)GetValue(LeadingWidthProperty);
        set => SetValue(LeadingWidthProperty, value);
    }

    public View? Leading
    {
        set => Place(value, 0);
    }

    public View? Trailing
    {
        set => Place(value, 2);
    }

    private void Place(View? view, int column)
    {
        if (view is not null)
        {
            SetColumn((BindableObject)view, column);
            Children.Add(view);
        }
    }
}
