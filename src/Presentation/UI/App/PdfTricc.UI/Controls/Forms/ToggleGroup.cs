using System.Collections;
using System.Collections.ObjectModel;

namespace PdfTricc.UI.Controls;

public class ToggleGroup : HorizontalStackLayout
{
    public static readonly BindableProperty ItemsSourceProperty =
        BindableProperty.Create(nameof(ItemsSource), typeof(IEnumerable), typeof(ToggleGroup), null,
            propertyChanged: (b, _, _) => ((ToggleGroup)b).Rebuild());

    public static readonly BindableProperty TypeProperty =
        BindableProperty.Create(nameof(Type), typeof(ToggleGroupType), typeof(ToggleGroup), ToggleGroupType.Single);

    public static readonly BindableProperty SelectedItemProperty =
        BindableProperty.Create(nameof(SelectedItem), typeof(object), typeof(ToggleGroup), null, BindingMode.TwoWay,
            propertyChanged: (b, _, _) => ((ToggleGroup)b).Sync());

    public static readonly BindableProperty IsOutlineProperty =
        BindableProperty.Create(nameof(IsOutline), typeof(bool), typeof(ToggleGroup), false,
            propertyChanged: (b, _, _) => ((ToggleGroup)b).Rebuild());

    private readonly List<(object Item, Toggle Toggle)> _toggles = [];
    private bool _syncing;

    public ToggleGroup()
    {
        Spacing = 4;
    }

    public event EventHandler? SelectionChanged;

    public IEnumerable? ItemsSource
    {
        get => (IEnumerable?)GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    public ToggleGroupType Type
    {
        get => (ToggleGroupType)GetValue(TypeProperty);
        set => SetValue(TypeProperty, value);
    }

    public object? SelectedItem
    {
        get => GetValue(SelectedItemProperty);
        set => SetValue(SelectedItemProperty, value);
    }

    public bool IsOutline
    {
        get => (bool)GetValue(IsOutlineProperty);
        set => SetValue(IsOutlineProperty, value);
    }

    public ObservableCollection<object> SelectedItems { get; } = [];

    private void Rebuild()
    {
        Children.Clear();
        _toggles.Clear();
        if (ItemsSource is null)
        {
            return;
        }

        foreach (var item in ItemsSource)
        {
            var toggle = new Toggle { Text = item?.ToString(), IsOutline = IsOutline };
            var captured = item!;
            toggle.Toggled += (_, on) => OnToggled(captured, on);
            _toggles.Add((captured, toggle));
            Children.Add(toggle);
        }

        Sync();
    }

    private void OnToggled(object item, bool on)
    {
        if (_syncing)
        {
            return;
        }

        if (Type == ToggleGroupType.Single)
        {
            SelectedItem = on ? item : Equals(SelectedItem, item) ? null : SelectedItem;
        }
        else if (on && !SelectedItems.Contains(item))
        {
            SelectedItems.Add(item);
        }
        else if (!on)
        {
            SelectedItems.Remove(item);
        }

        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Sync()
    {
        if (Type != ToggleGroupType.Single)
        {
            return;
        }

        _syncing = true;
        foreach (var (item, toggle) in _toggles)
        {
            toggle.IsOn = Equals(item, SelectedItem);
        }

        _syncing = false;
    }
}
