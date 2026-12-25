using System.Collections.ObjectModel;
using PdfTricc.UI.Themes;

namespace PdfTricc.UI.Controls;

public class ShadCarousel : Grid
{
    public static readonly BindableProperty IndexProperty =
        BindableProperty.Create(nameof(Index), typeof(int), typeof(ShadCarousel), 0, BindingMode.TwoWay,
            propertyChanged: (b, _, _) => ((ShadCarousel)b).Render());

    private readonly ContentView _slide = new();
    private readonly ShadButton _prev;
    private readonly ShadButton _next;

    public ShadCarousel()
    {
        _prev = Arrow(ShadIcons.ChevronLeft, -1, LayoutOptions.Start);
        _next = Arrow(ShadIcons.ChevronRight, 1, LayoutOptions.End);
        Children.Add(_slide);
        Children.Add(_prev);
        Children.Add(_next);
        Items.CollectionChanged += (_, _) => Render();
    }

    public ObservableCollection<View> Items { get; } = [];

    public int Index
    {
        get => (int)GetValue(IndexProperty);
        set => SetValue(IndexProperty, value);
    }

    private ShadButton Arrow(string glyph, int delta, LayoutOptions align)
    {
        var button = new ShadButton
        {
            Text = glyph,
            FontFamily = ShadTheme.FontIcon,
            FontSize = 16,
            Variant = ButtonVariant.Outline,
            Size = ButtonSize.Icon,
            CornerRadius = 16,
            WidthRequest = 32,
            HeightRequest = 32,
            HorizontalOptions = align,
            VerticalOptions = LayoutOptions.Center,
            Margin = new Thickness(8, 0)
        };
        button.Clicked += (_, _) => Index = Math.Clamp(Index + delta, 0, Math.Max(0, Items.Count - 1));
        return button;
    }

    private void Render()
    {
        _slide.Content = Index >= 0 && Index < Items.Count ? Items[Index] : null;
        _prev.IsEnabled = Index > 0;
        _next.IsEnabled = Index < Items.Count - 1;
    }
}
