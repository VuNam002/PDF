using System.Globalization;
using Microsoft.Maui.Controls.Shapes;
using PdfTricc.UI.Themes;

namespace PdfTricc.UI.Controls;

/// <summary>
/// Ô chọn cho danh sách dài: bấm vào là gõ được ngay tại chỗ để lọc. Mũi tên lên, xuống để chuyển dòng, Enter để chọn, Esc để đóng.
/// </summary>
public sealed class SearchSelect : ContentView
{
    public static readonly BindableProperty ItemsSourceProperty =
        BindableProperty.Create(nameof(ItemsSource), typeof(IEnumerable<string>), typeof(SearchSelect), null);

    public static readonly BindableProperty SelectedItemProperty =
        BindableProperty.Create(nameof(SelectedItem), typeof(string), typeof(SearchSelect), null, BindingMode.TwoWay,
            propertyChanged: (b, _, n) => ((SearchSelect)b)._text.Text = n as string);

    public static readonly BindableProperty SearchPlaceholderProperty =
        BindableProperty.Create(nameof(SearchPlaceholder), typeof(string), typeof(SearchSelect), "Gõ để tìm…");

    private const double MinPanelWidth = 72;
    private const double NarrowWidth = 120; // hẹp hơn mức này thì bỏ biểu tượng, dành chỗ cho chữ
    private const double ListHeight = 288;
    private const int Batch = 40; // máy có thể có hàng trăm phông: vẽ dần khi cuộn tới

    private readonly Label _text = Shad.Text(null, 14);
    private readonly Border _trigger;
    private OverlayHandle? _handle;

    public SearchSelect()
    {
        _text.LineBreakMode = LineBreakMode.TailTruncation;
        var grid = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 6 };
        grid.Add(_text, 0);
        grid.Add(Shad.Icon(ShadIcons.ChevronDown, 10, ShadToken.MutedForeground), 1);
        _trigger = new Border { Content = grid, Padding = new Thickness(10, 0), StrokeThickness = ShadTheme.Hairline, StrokeShape = new RoundRectangle { CornerRadius = ShadTheme.FieldRadius } };
        _trigger.SetToken(BackgroundColorProperty, ShadToken.Card);
        _trigger.SetTokenBrush(Border.StrokeProperty, ShadToken.Input);
        Shad.OnHover(_trigger, hover => _trigger.SetTokenBrush(Border.StrokeProperty, hover ? ShadToken.Primary : ShadToken.Input));
        Shad.OnTap(_trigger, Open);
        Content = _trigger;
        Unloaded += (_, _) => Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(200), () =>
        {
            // Lần hiện khung nổi đầu tiên cũng gỡ rồi gắn lại cả trang: chỉ đóng khi ô chọn đã mất hẳn.
            if (!IsLoaded)
            {
                _handle?.Close();
            }
        });
    }

    /// <summary>Danh sách vừa đóng, dù có chọn hay không.</summary>
    public event EventHandler? Closed;

    public IEnumerable<string>? ItemsSource
    {
        get => (IEnumerable<string>?)GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    public string? SelectedItem
    {
        get => (string?)GetValue(SelectedItemProperty);
        set => SetValue(SelectedItemProperty, value);
    }

    public string SearchPlaceholder
    {
        get => (string)GetValue(SearchPlaceholderProperty);
        set => SetValue(SearchPlaceholderProperty, value);
    }

    /// <summary>Tên bắt đầu bằng chữ đã gõ đứng trước, rồi tới tên có một từ bắt đầu như vậy, cuối cùng là tên chỉ chứa chữ đó.</summary>
    private static List<string> Filter(IEnumerable<string> items, string query)
    {
        const CompareOptions loose = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
        var compare = CultureInfo.InvariantCulture.CompareInfo;
        return [.. items
            .Select(i => (Item: i, Rank: compare.IsPrefix(i, query, loose) ? 0 : compare.IndexOf(i, " " + query, loose) >= 0 ? 1 : compare.IndexOf(i, query, loose) >= 0 ? 2 : 3))
            .Where(i => i.Rank < 3)
            .OrderBy(i => i.Rank)
            .Select(i => i.Item)];
    }

    private void Open()
    {
        if (!IsEnabled || _handle?.IsOpen == true)
        {
            return;
        }

        var items = (ItemsSource ?? []).ToList();
        if (SelectedItem is { } selected && items.Remove(selected))
        {
            items.Insert(0, selected); // đang dùng thì đứng đầu, khỏi phải cuộn đi tìm
        }

        var width = Math.Max(MinPanelWidth, _trigger.Width); // danh sách rộng đúng bằng ô chọn
        var isNarrow = width < NarrowWidth;
        List<string> shown = [];
        var rows = new List<Border>();
        var current = 0;
        var list = new VerticalStackLayout { Spacing = 0 };
        var scroll = new ScrollView { Content = list, HeightRequest = ListHeight };
        var search = new BareEntry { Placeholder = SearchPlaceholder, FontSize = 14, IsSpellCheckEnabled = false, IsTextPredictionEnabled = false, MinimumWidthRequest = 0 };

        void Paint(int index, bool on)
        {
            if (index < 0 || index >= rows.Count)
            {
                return;
            }

            if (on)
            {
                rows[index].SetToken(BackgroundColorProperty, ShadToken.Accent);
            }
            else
            {
                rows[index].SetTransparent(BackgroundColorProperty);
            }
        }

        void Highlight(int index)
        {
            Paint(current, false);
            current = index;
            Paint(current, true);
        }

        void Pick(string item)
        {
            SelectedItem = item;
            _handle?.Close();
        }

        void AddRows()
        {
            foreach (var item in shown.Skip(rows.Count).Take(Batch).ToList())
            {
                var index = rows.Count;
                var line = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 8 };
                var name = Shad.Text(item, 14, item == SelectedItem, item == SelectedItem ? ShadToken.Primary : ShadToken.Foreground);
                ToolTipProperties.SetText(name, item); // tên dài bị cắt bớt thì rê chuột để xem đủ
                name.LineBreakMode = LineBreakMode.TailTruncation;
                line.Add(name, 0);
                if (item == SelectedItem && !isNarrow)
                {
                    line.Add(Shad.Icon(ShadIcons.Check, 12, ShadToken.Primary), 1);
                }

                var row = new Border { Content = line, HeightRequest = 32, Padding = new Thickness(8, 0), StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 6 }, BackgroundColor = Colors.Transparent };
                Shad.OnTap(row, () => Pick(item));
                Shad.OnHover(row, hover =>
                {
                    if (hover)
                    {
                        Highlight(index);
                    }
                });
                rows.Add(row);
                list.Children.Add(row);
            }
        }

        void Render()
        {
            var query = search.Text?.Trim() ?? string.Empty;
            shown = query.Length == 0 ? items : Filter(items, query);
            rows.Clear();
            list.Children.Clear();
            current = 0;
            AddRows();
            Paint(0, true);
            if (shown.Count == 0)
            {
                var none = Shad.Text("Không có tên nào như vậy.", 14, false, ShadToken.MutedForeground);
                none.HorizontalTextAlignment = TextAlignment.Center;
                none.Padding = new Thickness(0, 16);
                list.Children.Add(none);
            }

            scroll.ScrollToAsync(0, 0, false);
        }

        void Move(int by)
        {
            var to = Math.Clamp(current + by, 0, Math.Max(0, shown.Count - 1));
            if (to >= rows.Count)
            {
                AddRows();
            }

            if (to < rows.Count)
            {
                Highlight(to);
                scroll.ScrollToAsync(rows[to], ScrollToPosition.MakeVisible, false);
            }
        }

        search.TextChanged += (_, _) => Render();
        search.Completed += (_, _) => // Enter: nhận lúc nhả phím, để phím này không lọt sang ô đang gõ trên trang
        {
            if (current < shown.Count)
            {
                Pick(shown[current]);
            }
        };
        search.Loaded += (_, _) => search.Focus();
#if WINDOWS
        search.HandlerChanged += (_, _) =>
        {
            if (search.Handler?.PlatformView is not Microsoft.UI.Xaml.Controls.TextBox box)
            {
                return;
            }

            box.PreviewKeyDown += (_, e) =>
            {
                switch (e.Key)
                {
                    case global::Windows.System.VirtualKey.Down:
                        Move(1);
                        break;
                    case global::Windows.System.VirtualKey.Up:
                        Move(-1);
                        break;
                    case global::Windows.System.VirtualKey.PageDown:
                        Move(8);
                        break;
                    case global::Windows.System.VirtualKey.PageUp:
                        Move(-8);
                        break;
                    case global::Windows.System.VirtualKey.Escape:
                        _handle?.Close();
                        break;
                    default:
                        return;
                }

                e.Handled = true;
            };
        };
#endif
        scroll.Scrolled += (_, e) =>
        {
            if (rows.Count < shown.Count && e.ScrollY + ListHeight > list.Height - 160)
            {
                AddRows();
            }
        };
        Render();

        var top = new Grid { ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star)], ColumnSpacing = isNarrow ? 0 : 4, Padding = new Thickness(8, 0, 4, 0) };
        if (!isNarrow)
        {
            top.Add(Shad.Icon(ShadIcons.Search, 12, ShadToken.MutedForeground), 0);
        }

        top.Add(search, 1);
        var panel = Shad.Surface(new VerticalStackLayout { Spacing = 4, Children = { top, new Separator(), scroll } }, ShadToken.Popover, 6, new Thickness(4));
        (panel.WidthRequest, panel.StrokeThickness) = (width, ShadTheme.Hairline);

        // Đè lên đúng ô chọn, nên bấm vào ô là như gõ thẳng vào nó.
        _handle = ShadOverlay.Show(panel, new OverlayOptions { Anchor = _trigger, Placement = OverlayPlacement.Bottom, Offset = -_trigger.Height });
        if (_handle is { } handle)
        {
            handle.Closed += (_, _) => Closed?.Invoke(this, EventArgs.Empty);
        }
    }
}
