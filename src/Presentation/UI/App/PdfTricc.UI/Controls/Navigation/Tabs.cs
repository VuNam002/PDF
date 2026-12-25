using System.Collections.ObjectModel;
using PdfTricc.UI.Themes;
using Microsoft.Maui.Controls.Shapes;

namespace PdfTricc.UI.Controls;

[ContentProperty(nameof(Content))]
public class TabItem : BindableObject
{
    public static readonly BindableProperty TitleProperty =
        BindableProperty.Create(nameof(Title), typeof(string), typeof(TabItem), string.Empty);

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public View? Content { get; set; }
}

public class Tabs : VerticalStackLayout
{
    public static readonly BindableProperty SelectedIndexProperty =
        BindableProperty.Create(nameof(SelectedIndex), typeof(int), typeof(Tabs), 0, BindingMode.TwoWay,
            propertyChanged: (b, _, _) => ((Tabs)b).Render());

    private readonly HorizontalStackLayout _list = new() { Spacing = 0 };
    private readonly ContentView _body = new();

    public Tabs()
    {
        Spacing = 8;
        var track = new Border
        {
            Content = _list,
            Padding = new Thickness(3),
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 8 },
            HorizontalOptions = LayoutOptions.Start
        };
        track.SetToken(BackgroundColorProperty, ShadToken.Muted);
        Children.Add(track);
        Children.Add(_body);
        Items.CollectionChanged += (_, _) => Render();
    }

    public ObservableCollection<TabItem> Items { get; } = [];

    public int SelectedIndex
    {
        get => (int)GetValue(SelectedIndexProperty);
        set => SetValue(SelectedIndexProperty, value);
    }

    protected override void OnBindingContextChanged()
    {
        base.OnBindingContextChanged();
        foreach (var item in Items)
        {
            if (item.Content is not null)
            {
                item.Content.BindingContext = BindingContext;
            }
        }
    }

    private void Render()
    {
        _list.Children.Clear();
        for (var i = 0; i < Items.Count; i++)
        {
            var index = i;
            var active = i == SelectedIndex;
            var label = Shad.Text(Items[i].Title, 14, true, active ? ShadToken.Foreground : ShadToken.MutedForeground);
            var tab = new Border
            {
                Content = label,
                Padding = new Thickness(12, 6),
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = 6 }
            };
            if (active)
            {
                tab.SetToken(BackgroundColorProperty, ShadToken.Background);
                tab.Shadow = new Shadow { Brush = new SolidColorBrush(Colors.Black), Opacity = 0.08f, Radius = 2, Offset = new Point(0, 1) };
            }

            Shad.OnTap(tab, () => SelectedIndex = index);
            _list.Children.Add(tab);
        }

        var current = SelectedIndex >= 0 && SelectedIndex < Items.Count ? Items[SelectedIndex].Content : null;
        if (current is not null)
        {
            current.BindingContext = BindingContext;
        }

        _body.Content = current;
    }
}

public class AccordionItem : BindableObject
{
    public static readonly BindableProperty TitleProperty =
        BindableProperty.Create(nameof(Title), typeof(string), typeof(AccordionItem), string.Empty);

    public static readonly BindableProperty IsExpandedProperty =
        BindableProperty.Create(nameof(IsExpanded), typeof(bool), typeof(AccordionItem), false, BindingMode.TwoWay);

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public bool IsExpanded
    {
        get => (bool)GetValue(IsExpandedProperty);
        set => SetValue(IsExpandedProperty, value);
    }

    public View? Content { get; set; }
}

public class Accordion : VerticalStackLayout
{
    public static readonly BindableProperty AllowMultipleProperty =
        BindableProperty.Create(nameof(AllowMultiple), typeof(bool), typeof(Accordion), false);

    public Accordion()
    {
        Spacing = 0;
        Items.CollectionChanged += (_, _) => Render();
    }

    public ObservableCollection<AccordionItem> Items { get; } = [];

    public bool AllowMultiple
    {
        get => (bool)GetValue(AllowMultipleProperty);
        set => SetValue(AllowMultipleProperty, value);
    }

    private void Render()
    {
        Children.Clear();
        foreach (var item in Items)
        {
            var captured = item;
            var chevron = Shad.Icon(item.IsExpanded ? ShadIcons.ChevronUp : ShadIcons.ChevronDown, 11, ShadToken.MutedForeground);
            var header = new Grid
            {
                ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
                Padding = new Thickness(0, 16)
            };
            header.Add(Shad.Text(item.Title, 14, true), 0);
            header.Add(chevron, 1);
            Shad.OnTap(header, () =>
            {
                var open = !captured.IsExpanded;
                if (open && !AllowMultiple)
                {
                    foreach (var other in Items)
                    {
                        other.IsExpanded = false;
                    }
                }

                captured.IsExpanded = open;
                Render();
            });

            Children.Add(header);
            if (item.IsExpanded && item.Content is not null)
            {
                item.Content.BindingContext = BindingContext;
                item.Content.Margin = new Thickness(0, 0, 0, 16);
                Children.Add(item.Content);
            }

            Children.Add(new Separator());
        }
    }
}

[ContentProperty(nameof(Body))]
public class Collapsible : VerticalStackLayout
{
    public static readonly BindableProperty IsOpenProperty =
        BindableProperty.Create(nameof(IsOpen), typeof(bool), typeof(Collapsible), false, BindingMode.TwoWay,
            propertyChanged: (b, _, _) => ((Collapsible)b).Render());

    public static readonly BindableProperty TitleProperty =
        BindableProperty.Create(nameof(Title), typeof(string), typeof(Collapsible), string.Empty,
            propertyChanged: (b, _, _) => ((Collapsible)b).Render());

    public static readonly BindableProperty BodyProperty =
        BindableProperty.Create(nameof(Body), typeof(View), typeof(Collapsible), null,
            propertyChanged: (b, _, _) => ((Collapsible)b).Render());

    public Collapsible()
    {
        Spacing = 8;
        Render();
    }

    public bool IsOpen
    {
        get => (bool)GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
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

    private void Render()
    {
        Children.Clear();
        var header = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
            ColumnSpacing = 12
        };
        header.Add(Shad.Text(Title, 14, true), 0);
        header.Add(Shad.Icon(IsOpen ? ShadIcons.ChevronUp : ShadIcons.ChevronDown, 11, ShadToken.MutedForeground), 1);
        Shad.OnTap(header, () => IsOpen = !IsOpen);
        Children.Add(header);
        if (IsOpen && Body is not null)
        {
            Body.BindingContext = BindingContext;
            Children.Add(Body);
        }
    }
}

public class BreadcrumbItem
{
    public string Text { get; set; } = string.Empty;

    public Action? Navigate { get; set; }
}

public class Breadcrumb : HorizontalStackLayout
{
    public Breadcrumb()
    {
        Spacing = 6;
        Items.CollectionChanged += (_, _) => Render();
    }

    public ObservableCollection<BreadcrumbItem> Items { get; } = [];

    private void Render()
    {
        Children.Clear();
        for (var i = 0; i < Items.Count; i++)
        {
            var item = Items[i];
            var last = i == Items.Count - 1;
            var label = Shad.Text(item.Text, 14, last, last ? ShadToken.Foreground : ShadToken.MutedForeground);
            if (!last)
            {
                Shad.OnTap(label, () => item.Navigate?.Invoke());
            }

            Children.Add(label);
            if (!last)
            {
                Children.Add(Shad.Icon(ShadIcons.ChevronRight, 10, ShadToken.MutedForeground));
            }
        }
    }
}

public class Pagination : HorizontalStackLayout
{
    public static readonly BindableProperty PageProperty =
        BindableProperty.Create(nameof(Page), typeof(int), typeof(Pagination), 1, BindingMode.TwoWay,
            propertyChanged: (b, _, _) => ((Pagination)b).Render());

    public static readonly BindableProperty PageCountProperty =
        BindableProperty.Create(nameof(PageCount), typeof(int), typeof(Pagination), 1,
            propertyChanged: (b, _, _) => ((Pagination)b).Render());

    public Pagination()
    {
        Spacing = 4;
        Render();
    }

    public int Page
    {
        get => (int)GetValue(PageProperty);
        set => SetValue(PageProperty, value);
    }

    public int PageCount
    {
        get => (int)GetValue(PageCountProperty);
        set => SetValue(PageCountProperty, value);
    }

    private void Render()
    {
        Children.Clear();
        Children.Add(Step("Trước", Page - 1, Page > 1));
        foreach (var number in PageWindow())
        {
            if (number == 0)
            {
                Children.Add(new Label { Text = "…", VerticalOptions = LayoutOptions.Center, WidthRequest = 36, HorizontalTextAlignment = TextAlignment.Center });
                continue;
            }

            var captured = number;
            var button = new ShadButton
            {
                Text = number.ToString(),
                Variant = number == Page ? ButtonVariant.Outline : ButtonVariant.Ghost,
                Size = ButtonSize.Icon
            };
            button.Clicked += (_, _) => Page = captured;
            Children.Add(button);
        }

        Children.Add(Step("Sau", Page + 1, Page < PageCount));
    }

    private ShadButton Step(string text, int target, bool enabled)
    {
        var button = new ShadButton { Text = text, Variant = ButtonVariant.Ghost, IsEnabled = enabled };
        button.Clicked += (_, _) => Page = target;
        return button;
    }

    private IEnumerable<int> PageWindow()
    {
        if (PageCount <= 7)
        {
            return Enumerable.Range(1, Math.Max(PageCount, 1));
        }

        var result = new List<int> { 1 };
        var from = Math.Max(2, Page - 1);
        var to = Math.Min(PageCount - 1, Page + 1);
        if (from > 2)
        {
            result.Add(0);
        }

        result.AddRange(Enumerable.Range(from, to - from + 1));
        if (to < PageCount - 1)
        {
            result.Add(0);
        }

        result.Add(PageCount);
        return result;
    }
}

public class Stepper : HorizontalStackLayout
{
    public static readonly BindableProperty CurrentProperty =
        BindableProperty.Create(nameof(Current), typeof(int), typeof(Stepper), 0,
            propertyChanged: (b, _, _) => ((Stepper)b).Render());

    public Stepper()
    {
        Spacing = 12;
        Steps.CollectionChanged += (_, _) => Render();
    }

    public ObservableCollection<string> Steps { get; } = [];

    public int Current
    {
        get => (int)GetValue(CurrentProperty);
        set => SetValue(CurrentProperty, value);
    }

    private void Render()
    {
        Children.Clear();
        for (var i = 0; i < Steps.Count; i++)
        {
            var done = i < Current;
            var active = i == Current;
            var circle = new Border
            {
                Content = Shad.Text(done ? ShadIcons.Check : (i + 1).ToString(), 12, true, done || active ? ShadToken.PrimaryForeground : ShadToken.MutedForeground),
                WidthRequest = 28,
                HeightRequest = 28,
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = 14 }
            };
            if (done)
            {
                ((Label)circle.Content).FontFamily = ShadTheme.FontIcon;
            }

            circle.SetToken(BackgroundColorProperty, done || active ? ShadToken.Primary : ShadToken.Muted);
            ((Label)circle.Content).HorizontalTextAlignment = TextAlignment.Center;
            Children.Add(circle);
            Children.Add(Shad.Text(Steps[i], 14, active, active ? ShadToken.Foreground : ShadToken.MutedForeground));
            if (i < Steps.Count - 1)
            {
                Children.Add(new Separator { WidthRequest = 32, VerticalOptions = LayoutOptions.Center });
            }
        }
    }
}
