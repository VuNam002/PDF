using System.Collections;
using System.Collections.ObjectModel;
using System.Reflection;
using PdfTricc.UI.Themes;

namespace PdfTricc.UI.Controls;

public class DataColumn : BindableObject
{
    public string Header { get; set; } = string.Empty;

    public string Path { get; set; } = string.Empty;

    public double Width { get; set; }

    public bool Sortable { get; set; } = true;

    public bool Numeric { get; set; }

    public string? Format { get; set; }

    public Func<object, View>? Template { get; set; }
}

public class DataTable : Border
{
    public static readonly BindableProperty ItemsSourceProperty =
        BindableProperty.Create(nameof(ItemsSource), typeof(IEnumerable), typeof(DataTable), null,
            propertyChanged: (b, o, n) => ((DataTable)b).OnItemsChanged(o as IEnumerable, n as IEnumerable));

    public static readonly BindableProperty PageSizeProperty =
        BindableProperty.Create(nameof(PageSize), typeof(int), typeof(DataTable), 10,
            propertyChanged: (b, _, _) => ((DataTable)b).Render());

    public static readonly BindableProperty FilterTextProperty =
        BindableProperty.Create(nameof(FilterText), typeof(string), typeof(DataTable), string.Empty,
            propertyChanged: (b, _, _) =>
            {
                ((DataTable)b)._page = 1;
                ((DataTable)b).Render();
            });

    public static readonly BindableProperty EmptyTextProperty =
        BindableProperty.Create(nameof(EmptyText), typeof(string), typeof(DataTable), "Không có dữ liệu.",
            propertyChanged: (b, _, _) => ((DataTable)b).Render());

    public static readonly BindableProperty SelectedItemProperty =
        BindableProperty.Create(nameof(SelectedItem), typeof(object), typeof(DataTable), null, BindingMode.TwoWay,
            propertyChanged: (b, _, _) => ((DataTable)b).Render());

    private readonly VerticalStackLayout _root = new() { Spacing = 0 };
    private readonly Dictionary<string, PropertyInfo?> _props = [];
    private int _page = 1;
    private bool _renderQueued;
    private DataColumn? _sort;
    private bool _descending;

    public DataTable()
    {
        Content = _root;
        Padding = new Thickness(0);
        StrokeThickness = ShadTheme.Hairline;
        StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 8 };
        this.SetTokenBrush(StrokeProperty, ShadToken.Border);
        Columns.CollectionChanged += (_, _) => QueueRender();
    }

    public event EventHandler<object>? RowTapped;

    public ObservableCollection<DataColumn> Columns { get; } = [];

    public IEnumerable? ItemsSource
    {
        get => (IEnumerable?)GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    public int PageSize
    {
        get => (int)GetValue(PageSizeProperty);
        set => SetValue(PageSizeProperty, value);
    }

    public string FilterText
    {
        get => (string)GetValue(FilterTextProperty);
        set => SetValue(FilterTextProperty, value);
    }

    public string EmptyText
    {
        get => (string)GetValue(EmptyTextProperty);
        set => SetValue(EmptyTextProperty, value);
    }

    public object? SelectedItem
    {
        get => GetValue(SelectedItemProperty);
        set => SetValue(SelectedItemProperty, value);
    }

    private void OnItemsChanged(IEnumerable? oldValue, IEnumerable? newValue)
    {
        if (oldValue is System.Collections.Specialized.INotifyCollectionChanged oldNotify)
        {
            oldNotify.CollectionChanged -= OnCollectionChanged;
        }

        if (newValue is System.Collections.Specialized.INotifyCollectionChanged newNotify)
        {
            newNotify.CollectionChanged += OnCollectionChanged;
        }

        _page = 1;
        Render();
    }

    private void OnCollectionChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) =>
        QueueRender();

    /// <summary>
    /// Gom nhiều thay đổi liên tiếp (thêm/xoá từng dòng hoặc từng cột) thành đúng một lượt dựng lại,
    /// thay vì dựng lại toàn bộ bảng sau mỗi thay đổi.
    /// </summary>
    private void QueueRender()
    {
        if (_renderQueued)
        {
            return;
        }

        _renderQueued = true;
        MainThread.BeginInvokeOnMainThread(() =>
        {
            _renderQueued = false;
            Render();
        });
    }

    private object? Read(object item, string path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return item;
        }

        var key = item.GetType().FullName + "." + path;
        if (!_props.TryGetValue(key, out var prop))
        {
            prop = item.GetType().GetProperty(path);
            _props[key] = prop;
        }

        return prop?.GetValue(item);
    }

    private string TextOf(object item, DataColumn column)
    {
        var value = Read(item, column.Path);
        return value switch
        {
            null => string.Empty,
            IFormattable formattable when column.Format is not null => formattable.ToString(column.Format, null),
            _ => value.ToString() ?? string.Empty
        };
    }

    private void Render()
    {
        _root.Children.Clear();
        var items = (ItemsSource ?? Array.Empty<object>()).Cast<object>().ToList();
        if (!string.IsNullOrWhiteSpace(FilterText))
        {
            items = items.Where(i => Columns.Any(c => TextOf(i, c).Contains(FilterText, StringComparison.CurrentCultureIgnoreCase))).ToList();
        }

        if (_sort is not null)
        {
            items = (_descending
                ? items.OrderByDescending(i => Read(i, _sort.Path))
                : items.OrderBy(i => Read(i, _sort.Path))).ToList();
        }

        var pages = Math.Max(1, (int)Math.Ceiling(items.Count / (double)Math.Max(PageSize, 1)));
        _page = Math.Clamp(_page, 1, pages);

        _root.Children.Add(BuildHeader());
        if (items.Count == 0)
        {
            var empty = Shad.Text(EmptyText, 14, false, ShadToken.MutedForeground);
            empty.HorizontalTextAlignment = TextAlignment.Center;
            empty.Padding = new Thickness(0, 32);
            _root.Children.Add(empty);
        }
        else
        {
            foreach (var item in items.Skip((_page - 1) * PageSize).Take(PageSize))
            {
                _root.Children.Add(BuildRow(item));
            }
        }

        _root.Children.Add(BuildFooter(items.Count, pages));
    }

    private Grid NewGrid()
    {
        var grid = new Grid { ColumnSpacing = 16, Padding = new Thickness(16, 0) };
        foreach (var column in Columns)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(column.Width > 0 ? new GridLength(column.Width) : GridLength.Star));
        }

        return grid;
    }

    private View BuildHeader()
    {
        var grid = NewGrid();
        grid.HeightRequest = 40;
        grid.SetToken(BackgroundColorProperty, ShadToken.Muted);
        for (var i = 0; i < Columns.Count; i++)
        {
            var column = Columns[i];
            var text = column.Header;
            if (ReferenceEquals(_sort, column))
            {
                text += _descending ? "  ↓" : "  ↑";
            }

            var label = Shad.Text(text, 13, true, ShadToken.MutedForeground);
            label.HorizontalTextAlignment = column.Numeric ? TextAlignment.End : TextAlignment.Start;
            if (column.Sortable)
            {
                Shad.OnTap(label, () =>
                {
                    _descending = ReferenceEquals(_sort, column) && !_descending;
                    _sort = column;
                    Render();
                });
            }

            grid.Add(label, i);
        }

        return grid;
    }

    private View BuildRow(object item)
    {
        var grid = NewGrid();
        grid.HeightRequest = 48;
        for (var i = 0; i < Columns.Count; i++)
        {
            var column = Columns[i];
            View cell;
            if (column.Template is not null)
            {
                cell = column.Template(item);
            }
            else
            {
                var label = Shad.Text(TextOf(item, column), 14);
                label.HorizontalTextAlignment = column.Numeric ? TextAlignment.End : TextAlignment.Start;
                cell = label;
            }

            cell.VerticalOptions = LayoutOptions.Center;
            grid.Add(cell, i);
        }

        var row = new Border
        {
            Content = new VerticalStackLayout { Spacing = 0, Children = { grid, new Separator() } },
            StrokeThickness = 0,
            Padding = new Thickness(0)
        };
        if (ReferenceEquals(SelectedItem, item))
        {
            row.SetToken(BackgroundColorProperty, ShadToken.Muted);
        }
        else
        {
            row.BackgroundColor = Colors.Transparent;
            Shad.OnHover(row, hover =>
            {
                if (hover)
                {
                    row.SetToken(BackgroundColorProperty, ShadToken.Muted);
                }
                else
                {
                    row.SetTransparent(BackgroundColorProperty);
                }
            });
        }

        Shad.OnTap(row, () =>
        {
            SelectedItem = item;
            RowTapped?.Invoke(this, item);
        });
        return row;
    }

    private View BuildFooter(int total, int pages)
    {
        var grid = new Grid
        {
            Padding = new Thickness(16, 10),
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) }
        };
        grid.Add(Shad.Text($"{total} dòng", 13, false, ShadToken.MutedForeground), 0);
        var pager = new Pagination { Page = _page, PageCount = pages };
        pager.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Pagination.Page) && pager.Page != _page)
            {
                _page = pager.Page;
                Render();
            }
        };
        grid.Add(pager, 1);
        return grid;
    }
}

public class SimpleTable : VerticalStackLayout
{
    public SimpleTable()
    {
        Spacing = 0;
    }

    public void AddRow(params string[] cells)
    {
        var grid = new Grid { ColumnSpacing = 16, Padding = new Thickness(0, 12) };
        for (var i = 0; i < cells.Length; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            grid.Add(Shad.Text(cells[i], 14), i);
        }

        Children.Add(grid);
        Children.Add(new Separator());
    }
}
