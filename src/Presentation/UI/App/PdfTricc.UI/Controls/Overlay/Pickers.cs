using System.Collections;
using System.Globalization;
using PdfTricc.UI.Themes;

namespace PdfTricc.UI.Controls;

public class Combobox : ContentView
{
    public static readonly BindableProperty ItemsSourceProperty =
        BindableProperty.Create(nameof(ItemsSource), typeof(IEnumerable), typeof(Combobox), null);

    public static readonly BindableProperty SelectedItemProperty =
        BindableProperty.Create(nameof(SelectedItem), typeof(object), typeof(Combobox), null, BindingMode.TwoWay,
            propertyChanged: (b, _, _) => ((Combobox)b).UpdateText());

    public static readonly BindableProperty PlaceholderProperty =
        BindableProperty.Create(nameof(Placeholder), typeof(string), typeof(Combobox), "Chọn...",
            propertyChanged: (b, _, _) => ((Combobox)b).UpdateText());

    public static readonly BindableProperty SearchPlaceholderProperty =
        BindableProperty.Create(nameof(SearchPlaceholder), typeof(string), typeof(Combobox), "Tìm kiếm...");

    public static readonly BindableProperty EmptyTextProperty =
        BindableProperty.Create(nameof(EmptyText), typeof(string), typeof(Combobox), "Không có kết quả.");

    public static readonly BindableProperty SearchableProperty =
        BindableProperty.Create(nameof(Searchable), typeof(bool), typeof(Combobox), true);

    private readonly Label _text = Shad.Text(null, 14);
    private readonly Border _trigger;
    private OverlayHandle? _handle;

    public Combobox()
    {
        var grid = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
            ColumnSpacing = 8
        };
        grid.Add(_text, 0);
        grid.Add(Shad.Icon(ShadIcons.ChevronDown, 10, ShadToken.MutedForeground), 1);

        _trigger = new Border
        {
            Content = grid,
            Padding = new Thickness(12, 0),
            MinimumHeightRequest = 36,
            StrokeThickness = ShadTheme.Hairline,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = ShadTheme.FieldRadius }
        };
        _trigger.SetToken(BackgroundColorProperty, ShadToken.Background);
        _trigger.SetTokenBrush(Border.StrokeProperty, ShadToken.Input);
        Shad.OnTap(_trigger, Toggle);
        Content = _trigger;
        UpdateText();
    }

    public event EventHandler? SelectionChanged;

    public IEnumerable? ItemsSource
    {
        get => (IEnumerable?)GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    public object? SelectedItem
    {
        get => GetValue(SelectedItemProperty);
        set => SetValue(SelectedItemProperty, value);
    }

    public string Placeholder
    {
        get => (string)GetValue(PlaceholderProperty);
        set => SetValue(PlaceholderProperty, value);
    }

    public string SearchPlaceholder
    {
        get => (string)GetValue(SearchPlaceholderProperty);
        set => SetValue(SearchPlaceholderProperty, value);
    }

    public string EmptyText
    {
        get => (string)GetValue(EmptyTextProperty);
        set => SetValue(EmptyTextProperty, value);
    }

    public bool Searchable
    {
        get => (bool)GetValue(SearchableProperty);
        set => SetValue(SearchableProperty, value);
    }

    private void UpdateText()
    {
        _text.Text = SelectedItem?.ToString() ?? Placeholder;
        _text.SetToken(Label.TextColorProperty, SelectedItem is null ? ShadToken.MutedForeground : ShadToken.Foreground);
    }

    private void Toggle()
    {
        if (_handle?.IsOpen == true)
        {
            _handle.Close();
            return;
        }

        var items = (ItemsSource ?? Array.Empty<object>()).Cast<object>().ToList();
        var list = new VerticalStackLayout { Spacing = 0 };
        var search = new BareEntry { Placeholder = SearchPlaceholder, FontSize = 14, IsVisible = Searchable };

        void Render()
        {
            list.Children.Clear();
            var query = search.Text?.Trim() ?? string.Empty;
            var shown = items.Where(i => query.Length == 0 || (i.ToString() ?? string.Empty).Contains(query, StringComparison.CurrentCultureIgnoreCase)).ToList();
            if (shown.Count == 0)
            {
                var empty = Shad.Text(EmptyText, 14, false, ShadToken.MutedForeground);
                empty.HorizontalTextAlignment = TextAlignment.Center;
                empty.Padding = new Thickness(0, 16);
                list.Children.Add(empty);
                return;
            }

            foreach (var item in shown)
            {
                var captured = item;
                var row = new Grid
                {
                    ColumnDefinitions = { new ColumnDefinition(new GridLength(20)), new ColumnDefinition(GridLength.Star) },
                    ColumnSpacing = 8
                };
                row.Add(Shad.Icon(Equals(item, SelectedItem) ? ShadIcons.Check : string.Empty, 12), 0);
                row.Add(Shad.Text(item.ToString(), 14), 1);
                list.Children.Add(Shad.HoverRow(row, () =>
                {
                    SelectedItem = captured;
                    SelectionChanged?.Invoke(this, EventArgs.Empty);
                    _handle?.Close();
                }));
            }
        }

        search.TextChanged += (_, _) => Render();
        Render();

        var body = new VerticalStackLayout { Spacing = 4 };
        if (Searchable)
        {
            body.Children.Add(new Border
            {
                Content = search,
                Padding = new Thickness(8, 0),
                StrokeThickness = 0,
                Margin = new Thickness(0, 0, 0, 2)
            });
            body.Children.Add(new Separator());
        }

        body.Children.Add(new ScrollView { Content = list, MaximumHeightRequest = 240 });
        var panel = Shad.Surface(body, ShadToken.Popover, 6, new Thickness(4));
        panel.StrokeThickness = ShadTheme.Hairline;
        _handle = ShadOverlay.Show(panel, new OverlayOptions { Anchor = _trigger, Placement = OverlayPlacement.Bottom, MatchAnchorWidth = true });
        if (Searchable)
        {
            search.Focus();
        }
    }
}

public class ShadCalendar : Border
{
    public static readonly BindableProperty SelectedDateProperty =
        BindableProperty.Create(nameof(SelectedDate), typeof(DateTime?), typeof(ShadCalendar), null, BindingMode.TwoWay,
            propertyChanged: (b, _, n) => ((ShadCalendar)b).OnSelectedChanged(n as DateTime?));

    public static readonly BindableProperty MonthProperty =
        BindableProperty.Create(nameof(Month), typeof(DateTime), typeof(ShadCalendar), new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1),
            propertyChanged: (b, _, _) => ((ShadCalendar)b).Render());

    private readonly Grid _days = new() { ColumnSpacing = 2, RowSpacing = 2 };
    private readonly Label _title = Shad.Text(null, 14, true);

    public ShadCalendar()
    {
        for (var i = 0; i < 7; i++)
        {
            _days.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(36)));
        }

        var prev = Nav(ShadIcons.ChevronLeft, -1);
        var next = Nav(ShadIcons.ChevronRight, 1);
        var header = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) }
        };
        _title.HorizontalTextAlignment = TextAlignment.Center;
        header.Add(prev, 0);
        header.Add(_title, 1);
        header.Add(next, 2);

        Content = new VerticalStackLayout { Spacing = 8, Children = { header, _days } };
        Padding = new Thickness(12);
        StrokeThickness = 0;
        HorizontalOptions = LayoutOptions.Start;
        Render();
    }

    public event EventHandler<DateTime>? DateSelected;

    public DateTime? SelectedDate
    {
        get => (DateTime?)GetValue(SelectedDateProperty);
        set => SetValue(SelectedDateProperty, value);
    }

    public DateTime Month
    {
        get => (DateTime)GetValue(MonthProperty);
        set => SetValue(MonthProperty, value);
    }

    private ShadButton Nav(string glyph, int delta)
    {
        var button = new ShadButton
        {
            Text = glyph,
            FontFamily = ShadTheme.FontIcon,
            FontSize = 14,
            Variant = ButtonVariant.Outline,
            Size = ButtonSize.Icon,
            WidthRequest = 28,
            HeightRequest = 28
        };
        button.Clicked += (_, _) => Month = Month.AddMonths(delta);
        return button;
    }

    private void OnSelectedChanged(DateTime? value)
    {
        if (value is DateTime date && (date.Year != Month.Year || date.Month != Month.Month))
        {
            Month = new DateTime(date.Year, date.Month, 1);
            return;
        }

        Render();
    }

    private void Render()
    {
        var culture = CultureInfo.CurrentCulture;
        _title.Text = Month.ToString("MMMM yyyy", culture);
        _days.Children.Clear();
        _days.RowDefinitions.Clear();
        for (var r = 0; r < 7; r++)
        {
            _days.RowDefinitions.Add(new RowDefinition(new GridLength(36)));
        }

        var first = culture.DateTimeFormat.FirstDayOfWeek;
        var names = culture.DateTimeFormat.AbbreviatedDayNames;
        for (var i = 0; i < 7; i++)
        {
            var name = names[((int)first + i) % 7];
            var label = Shad.Text(name.Length > 2 ? name[..2] : name, 12, false, ShadToken.MutedForeground);
            label.HorizontalTextAlignment = TextAlignment.Center;
            _days.Add(label, i, 0);
        }

        var offset = ((int)Month.DayOfWeek - (int)first + 7) % 7;
        var count = DateTime.DaysInMonth(Month.Year, Month.Month);
        for (var day = 1; day <= count; day++)
        {
            var index = offset + day - 1;
            var date = new DateTime(Month.Year, Month.Month, day);
            var selected = SelectedDate?.Date == date;
            var today = date == DateTime.Today;
            var button = new Button
            {
                Text = day.ToString(),
                CornerRadius = 6,
                FontSize = 14,
                FontFamily = ShadTheme.FontRegular,
                Padding = new Thickness(0),
                WidthRequest = 36,
                HeightRequest = 36
            };
            if (selected)
            {
                button.SetToken(Button.BackgroundColorProperty, ShadToken.Primary);
                button.SetToken(Button.TextColorProperty, ShadToken.PrimaryForeground);
            }
            else
            {
                if (today)
                {
                    button.SetToken(Button.BackgroundColorProperty, ShadToken.Accent);
                }
                else
                {
                    button.BackgroundColor = Colors.Transparent;
                }

                button.SetToken(Button.TextColorProperty, ShadToken.Foreground);
            }

            button.Clicked += (_, _) =>
            {
                SelectedDate = date;
                DateSelected?.Invoke(this, date);
            };
            _days.Add(button, index % 7, index / 7 + 1);
        }
    }
}

public class DatePickerField : ContentView
{
    public static readonly BindableProperty DateProperty =
        BindableProperty.Create(nameof(Date), typeof(DateTime?), typeof(DatePickerField), null, BindingMode.TwoWay,
            propertyChanged: (b, _, _) => ((DatePickerField)b).UpdateText());

    public static readonly BindableProperty PlaceholderProperty =
        BindableProperty.Create(nameof(Placeholder), typeof(string), typeof(DatePickerField), "Chọn ngày",
            propertyChanged: (b, _, _) => ((DatePickerField)b).UpdateText());

    public static readonly BindableProperty FormatProperty =
        BindableProperty.Create(nameof(Format), typeof(string), typeof(DatePickerField), "dd/MM/yyyy",
            propertyChanged: (b, _, _) => ((DatePickerField)b).UpdateText());

    private readonly Label _text = Shad.Text(null, 14);
    private readonly Border _trigger;
    private OverlayHandle? _handle;

    public DatePickerField()
    {
        var grid = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star) },
            ColumnSpacing = 8
        };
        grid.Add(Shad.Icon(ShadIcons.Calendar, 14, ShadToken.MutedForeground), 0);
        grid.Add(_text, 1);
        _trigger = new Border
        {
            Content = grid,
            Padding = new Thickness(12, 0),
            MinimumHeightRequest = 36,
            StrokeThickness = ShadTheme.Hairline,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = ShadTheme.FieldRadius }
        };
        _trigger.SetToken(BackgroundColorProperty, ShadToken.Background);
        _trigger.SetTokenBrush(Border.StrokeProperty, ShadToken.Input);
        Shad.OnTap(_trigger, Toggle);
        Content = _trigger;
        UpdateText();
    }

    public DateTime? Date
    {
        get => (DateTime?)GetValue(DateProperty);
        set => SetValue(DateProperty, value);
    }

    public string Placeholder
    {
        get => (string)GetValue(PlaceholderProperty);
        set => SetValue(PlaceholderProperty, value);
    }

    public string Format
    {
        get => (string)GetValue(FormatProperty);
        set => SetValue(FormatProperty, value);
    }

    private void UpdateText()
    {
        _text.Text = Date?.ToString(Format, CultureInfo.CurrentCulture) ?? Placeholder;
        _text.SetToken(Label.TextColorProperty, Date is null ? ShadToken.MutedForeground : ShadToken.Foreground);
    }

    private void Toggle()
    {
        if (_handle?.IsOpen == true)
        {
            _handle.Close();
            return;
        }

        var calendar = new ShadCalendar { SelectedDate = Date };
        calendar.DateSelected += (_, date) =>
        {
            Date = date;
            _handle?.Close();
        };
        var panel = Shad.Surface(calendar, ShadToken.Popover, 8, new Thickness(0));
        _handle = ShadOverlay.Show(panel, new OverlayOptions { Anchor = _trigger, Placement = OverlayPlacement.Bottom });
    }
}

public class CommandItem : BindableObject
{
    public string Text { get; set; } = string.Empty;

    public string Group { get; set; } = string.Empty;

    public string Shortcut { get; set; } = string.Empty;

    public string Icon { get; set; } = string.Empty;

    public Action? Execute { get; set; }
}

public static class ShadCommand
{
    public static OverlayHandle? Show(IEnumerable<CommandItem> items, string placeholder = "Gõ lệnh hoặc tìm kiếm...", string emptyText = "Không có kết quả.")
    {
        OverlayHandle? handle = null;
        var all = items.ToList();
        var search = new BareEntry { Placeholder = placeholder, FontSize = 14 };
        var list = new VerticalStackLayout { Spacing = 0 };

        void Render()
        {
            list.Children.Clear();
            var query = search.Text?.Trim() ?? string.Empty;
            var shown = all.Where(i => query.Length == 0 || i.Text.Contains(query, StringComparison.CurrentCultureIgnoreCase)).ToList();
            if (shown.Count == 0)
            {
                var empty = Shad.Text(emptyText, 14, false, ShadToken.MutedForeground);
                empty.HorizontalTextAlignment = TextAlignment.Center;
                empty.Padding = new Thickness(0, 24);
                list.Children.Add(empty);
                return;
            }

            foreach (var group in shown.GroupBy(i => i.Group))
            {
                if (!string.IsNullOrWhiteSpace(group.Key))
                {
                    var heading = Shad.Text(group.Key, 12, true, ShadToken.MutedForeground);
                    heading.Padding = new Thickness(8, 8, 8, 4);
                    list.Children.Add(heading);
                }

                foreach (var item in group)
                {
                    var captured = item;
                    var row = new Grid
                    {
                        ColumnDefinitions = { new ColumnDefinition(new GridLength(20)), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
                        ColumnSpacing = 8
                    };
                    row.Add(Shad.Icon(item.Icon, 13), 0);
                    row.Add(Shad.Text(item.Text, 14), 1);
                    if (!string.IsNullOrEmpty(item.Shortcut))
                    {
                        row.Add(Shad.Text(item.Shortcut, 12, false, ShadToken.MutedForeground), 2);
                    }

                    list.Children.Add(Shad.HoverRow(row, () =>
                    {
                        handle?.Close();
                        captured.Execute?.Invoke();
                    }, new Thickness(8, 8)));
                }
            }
        }

        search.TextChanged += (_, _) => Render();
        Render();

        var bar = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star) },
            Padding = new Thickness(12, 0),
            ColumnSpacing = 8,
            HeightRequest = 44
        };
        bar.Add(Shad.Icon(ShadIcons.Search, 14, ShadToken.MutedForeground), 0);
        bar.Add(search, 1);

        var body = new VerticalStackLayout
        {
            Spacing = 0,
            Children = { bar, new Separator(), new ScrollView { Content = list, MaximumHeightRequest = 320, Padding = new Thickness(4) } }
        };
        var panel = Shad.Surface(body, ShadToken.Popover, 8, new Thickness(0));
        panel.WidthRequest = 520;
        handle = ShadOverlay.Show(panel, new OverlayOptions { Placement = OverlayPlacement.Center, Backdrop = true });
        search.Focus();
        return handle;
    }
}
