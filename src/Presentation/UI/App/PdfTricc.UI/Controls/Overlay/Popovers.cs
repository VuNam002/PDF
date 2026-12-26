using PdfTricc.UI.Themes;

namespace PdfTricc.UI.Controls;

public abstract class TriggerControl : ContentView
{
    private View? _attached;

    protected override void OnPropertyChanged(string? propertyName = null)
    {
        base.OnPropertyChanged(propertyName);
        if (propertyName == ContentProperty.PropertyName && Content is not null && !ReferenceEquals(Content, _attached))
        {
            _attached = Content;
            Attach(Content);
        }
    }

    protected abstract void Attach(View trigger);

    /// <summary>Nội dung được dùng lại ở lần mở sau, nên đóng là phải gỡ khỏi khung cũ; còn nằm trong đó thì WinUI làm văng ứng dụng.</summary>
    protected static void ReleaseOnClose(OverlayHandle? handle, Border panel)
    {
        if (handle is null)
        {
            panel.Content = null;
        }
        else
        {
            handle.Closed += (_, _) => panel.Content = null;
        }
    }

    protected static void BindTo(View? view, object? context)
    {
        if (view is not null)
        {
            view.BindingContext = context;
        }
    }
}

public class Popover : TriggerControl
{
    public static readonly BindableProperty PopoverContentProperty =
        BindableProperty.Create(nameof(PopoverContent), typeof(View), typeof(Popover), null);

    public static readonly BindableProperty PlacementProperty =
        BindableProperty.Create(nameof(Placement), typeof(OverlayPlacement), typeof(Popover), OverlayPlacement.Bottom);

    public static readonly BindableProperty PopoverWidthProperty =
        BindableProperty.Create(nameof(PopoverWidth), typeof(double), typeof(Popover), 288d);

    private OverlayHandle? _handle;

    public View? PopoverContent
    {
        get => (View?)GetValue(PopoverContentProperty);
        set => SetValue(PopoverContentProperty, value);
    }

    public OverlayPlacement Placement
    {
        get => (OverlayPlacement)GetValue(PlacementProperty);
        set => SetValue(PlacementProperty, value);
    }

    public double PopoverWidth
    {
        get => (double)GetValue(PopoverWidthProperty);
        set => SetValue(PopoverWidthProperty, value);
    }

    public bool IsOpen => _handle?.IsOpen == true;

    public void Open()
    {
        if (IsOpen || PopoverContent is null)
        {
            return;
        }

        BindTo(PopoverContent, BindingContext);
        var panel = Shad.Surface(PopoverContent, ShadToken.Popover, 8, new Thickness(16));
        panel.WidthRequest = PopoverWidth;
        _handle = ShadOverlay.Show(panel, new OverlayOptions { Anchor = this, Placement = Placement });
        ReleaseOnClose(_handle, panel);
    }

    public void Close() => _handle?.Close();

    /// <summary>Mở một khung nhỏ cạnh <paramref name="anchor"/>, cho nút bấm không nằm trong Popover.</summary>
    public static OverlayHandle? ShowAt(View anchor, View content, double width)
    {
        var panel = Shad.Surface(content, ShadToken.Popover, 8, new Thickness(14));
        panel.WidthRequest = width;
        return ShadOverlay.Show(panel, new OverlayOptions { Anchor = anchor, Placement = OverlayPlacement.Bottom });
    }

    protected override void Attach(View trigger) => Shad.OnTap(trigger, () =>
    {
        if (IsOpen)
        {
            Close();
        }
        else
        {
            Open();
        }
    });
}

public class HoverCard : TriggerControl
{
    public static readonly BindableProperty CardContentProperty =
        BindableProperty.Create(nameof(CardContent), typeof(View), typeof(HoverCard), null);

    public static readonly BindableProperty CardWidthProperty =
        BindableProperty.Create(nameof(CardWidth), typeof(double), typeof(HoverCard), 256d);

    private OverlayHandle? _handle;
    private int _version;
    private bool _overTrigger;
    private bool _overCard;

    public View? CardContent
    {
        get => (View?)GetValue(CardContentProperty);
        set => SetValue(CardContentProperty, value);
    }

    public double CardWidth
    {
        get => (double)GetValue(CardWidthProperty);
        set => SetValue(CardWidthProperty, value);
    }

    protected override void Attach(View trigger) => Shad.OnHover(trigger, hover =>
    {
        _overTrigger = hover;
        Schedule();
    });

    private async void Schedule()
    {
        var version = ++_version;
        await Task.Delay(_overTrigger || _overCard ? 400 : 200);
        if (version != _version)
        {
            return;
        }

        if ((_overTrigger || _overCard) && _handle?.IsOpen != true && CardContent is not null)
        {
            BindTo(CardContent, BindingContext);
            var panel = Shad.Surface(CardContent, ShadToken.Popover, 8, new Thickness(16));
            panel.WidthRequest = CardWidth;
            Shad.OnHover(panel, hover =>
            {
                _overCard = hover;
                Schedule();
            });
            _handle = ShadOverlay.Show(panel, new OverlayOptions { Anchor = this, Placement = OverlayPlacement.Bottom, BlockInput = false });
            ReleaseOnClose(_handle, panel);
        }
        else if (!_overTrigger && !_overCard)
        {
            _handle?.Close();
            _handle = null;
        }
    }
}

public class Tooltip : TriggerControl
{
    public static readonly BindableProperty TextProperty =
        BindableProperty.Create(nameof(Text), typeof(string), typeof(Tooltip), string.Empty);

    public static readonly BindableProperty PlacementProperty =
        BindableProperty.Create(nameof(Placement), typeof(OverlayPlacement), typeof(Tooltip), OverlayPlacement.Top);

    private OverlayHandle? _handle;
    private int _version;

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public OverlayPlacement Placement
    {
        get => (OverlayPlacement)GetValue(PlacementProperty);
        set => SetValue(PlacementProperty, value);
    }

    protected override void Attach(View trigger) => Shad.OnHover(trigger, async hover =>
    {
        var version = ++_version;
        if (!hover)
        {
            _handle?.Close();
            _handle = null;
            return;
        }

        await Task.Delay(300);
        if (version != _version || string.IsNullOrEmpty(Text))
        {
            return;
        }

        var label = Shad.Text(Text, 12, false, ShadToken.PrimaryForeground);
        var bubble = Shad.Surface(label, ShadToken.Primary, 6, new Thickness(12, 6));
        bubble.StrokeThickness = 0;
        bubble.Shadow = new Shadow { Opacity = 0 };
        _handle = ShadOverlay.Show(bubble, new OverlayOptions { Anchor = this, Placement = Placement, BlockInput = false });
    });
}
