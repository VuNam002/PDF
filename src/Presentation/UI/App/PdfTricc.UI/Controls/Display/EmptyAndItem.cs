using PdfTricc.UI.Themes;
using Microsoft.Maui.Controls.Shapes;

namespace PdfTricc.UI.Controls;

public class EmptyState : Border
{
    public static readonly BindableProperty IconProperty =
        BindableProperty.Create(nameof(Icon), typeof(string), typeof(EmptyState), ShadIcons.Inbox,
            propertyChanged: (b, _, n) => ((EmptyState)b)._icon.Text = (string)n);

    public static readonly BindableProperty TitleProperty =
        BindableProperty.Create(nameof(Title), typeof(string), typeof(EmptyState), string.Empty,
            propertyChanged: (b, _, n) => ((EmptyState)b)._title.Text = (string)n);

    public static readonly BindableProperty DescriptionProperty =
        BindableProperty.Create(nameof(Description), typeof(string), typeof(EmptyState), string.Empty,
            propertyChanged: (b, _, n) => ((EmptyState)b)._description.Text = (string)n);

    public static readonly BindableProperty ActionProperty =
        BindableProperty.Create(nameof(Action), typeof(View), typeof(EmptyState), null,
            propertyChanged: (b, _, n) => ((EmptyState)b).SetAction(n as View));

    private readonly Label _icon = Shad.Icon(ShadIcons.Inbox, 20);
    private readonly Label _title = Shad.Text(null, 18, true);
    private readonly Label _description = Shad.Text(null, 14, false, ShadToken.MutedForeground);
    private readonly ContentView _action = new() { HorizontalOptions = LayoutOptions.Center };

    public EmptyState()
    {
        var iconBox = new Border
        {
            Content = _icon,
            WidthRequest = 40,
            HeightRequest = 40,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 8 },
            HorizontalOptions = LayoutOptions.Center
        };
        iconBox.SetToken(BackgroundColorProperty, ShadToken.Muted);
        _title.HorizontalTextAlignment = TextAlignment.Center;
        _description.HorizontalTextAlignment = TextAlignment.Center;

        Content = new VerticalStackLayout
        {
            Spacing = 8,
            HorizontalOptions = LayoutOptions.Center,
            Children = { iconBox, _title, _description, _action }
        };
        Padding = new Thickness(48);
        StrokeThickness = ShadTheme.Hairline;
        StrokeDashArray = [4, 4];
        StrokeShape = new RoundRectangle { CornerRadius = 8 };
        this.SetTokenBrush(StrokeProperty, ShadToken.Border);
    }

    public string Icon
    {
        get => (string)GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string Description
    {
        get => (string)GetValue(DescriptionProperty);
        set => SetValue(DescriptionProperty, value);
    }

    public View? Action
    {
        get => (View?)GetValue(ActionProperty);
        set => SetValue(ActionProperty, value);
    }

    private void SetAction(View? view)
    {
        _action.Content = view;
        _action.Margin = view is null ? 0 : new Thickness(0, 8, 0, 0);
    }
}

public class ItemRow : Border
{
    public static readonly BindableProperty TitleProperty =
        BindableProperty.Create(nameof(Title), typeof(string), typeof(ItemRow), string.Empty,
            propertyChanged: (b, _, n) => ((ItemRow)b)._title.Text = (string)n);

    public static readonly BindableProperty DescriptionProperty =
        BindableProperty.Create(nameof(Description), typeof(string), typeof(ItemRow), string.Empty,
            propertyChanged: (b, _, n) => ((ItemRow)b).SetDescription((string)n));

    public static readonly BindableProperty MediaProperty =
        BindableProperty.Create(nameof(Media), typeof(View), typeof(ItemRow), null,
            propertyChanged: (b, _, n) => ((ItemRow)b)._media.Content = n as View);

    public static readonly BindableProperty ActionsProperty =
        BindableProperty.Create(nameof(Actions), typeof(View), typeof(ItemRow), null,
            propertyChanged: (b, _, n) => ((ItemRow)b)._actions.Content = n as View);

    public static readonly BindableProperty VariantProperty =
        BindableProperty.Create(nameof(Variant), typeof(ItemVariant), typeof(ItemRow), ItemVariant.Default,
            propertyChanged: (b, _, _) => ((ItemRow)b).ApplyVariant());

    private readonly Label _title = Shad.Text(null, 14, true);
    private readonly Label _description = Shad.Text(null, 14, false, ShadToken.MutedForeground);
    private readonly ContentView _media = new() { VerticalOptions = LayoutOptions.Center };
    private readonly ContentView _actions = new() { VerticalOptions = LayoutOptions.Center };

    public ItemRow()
    {
        _description.IsVisible = false;
        var grid = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
            ColumnSpacing = 16
        };
        grid.Add(_media, 0);
        grid.Add(new VerticalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center, Children = { _title, _description } }, 1);
        grid.Add(_actions, 2);
        Content = grid;
        Padding = new Thickness(16, 12);
        StrokeShape = new RoundRectangle { CornerRadius = 8 };
        ApplyVariant();
    }

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string Description
    {
        get => (string)GetValue(DescriptionProperty);
        set => SetValue(DescriptionProperty, value);
    }

    public View? Media
    {
        get => (View?)GetValue(MediaProperty);
        set => SetValue(MediaProperty, value);
    }

    public View? Actions
    {
        get => (View?)GetValue(ActionsProperty);
        set => SetValue(ActionsProperty, value);
    }

    public ItemVariant Variant
    {
        get => (ItemVariant)GetValue(VariantProperty);
        set => SetValue(VariantProperty, value);
    }

    private void SetDescription(string text)
    {
        _description.Text = text;
        _description.IsVisible = !string.IsNullOrWhiteSpace(text);
    }

    private void ApplyVariant()
    {
        StrokeThickness = Variant == ItemVariant.Outline ? ShadTheme.Hairline : 0;
        this.SetTokenBrush(StrokeProperty, ShadToken.Border);
        if (Variant == ItemVariant.Muted)
        {
            this.SetToken(BackgroundColorProperty, ShadToken.Muted);
        }
        else
        {
            this.SetTransparent(BackgroundColorProperty);
        }
    }
}
