namespace PdfTricc.UI.Controls;

[ContentProperty(nameof(Body))]
public abstract class OverlayControl : ContentView
{
    public static readonly BindableProperty IsOpenProperty =
        BindableProperty.Create(nameof(IsOpen), typeof(bool), typeof(OverlayControl), false, BindingMode.TwoWay,
            propertyChanged: (b, _, n) => ((OverlayControl)b).OnIsOpenChanged((bool)n));

    public static readonly BindableProperty BodyProperty =
        BindableProperty.Create(nameof(Body), typeof(View), typeof(OverlayControl), null);

    public static readonly BindableProperty TitleProperty =
        BindableProperty.Create(nameof(Title), typeof(string), typeof(OverlayControl), string.Empty);

    public static readonly BindableProperty DescriptionProperty =
        BindableProperty.Create(nameof(Description), typeof(string), typeof(OverlayControl), string.Empty);

    public static readonly BindableProperty FooterProperty =
        BindableProperty.Create(nameof(Footer), typeof(View), typeof(OverlayControl), null);

    private OverlayHandle? _handle;

    protected OverlayControl()
    {
        IsVisible = false;
    }

    public bool IsOpen
    {
        get => (bool)GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }

    public View? Body
    {
        get => (View?)GetValue(BodyProperty);
        set => SetValue(BodyProperty, value);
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

    public View? Footer
    {
        get => (View?)GetValue(FooterProperty);
        set => SetValue(FooterProperty, value);
    }

    public void Open() => IsOpen = true;

    public void Close() => IsOpen = false;

    protected abstract OverlayHandle? Show();

    protected void Bind(View? view)
    {
        if (view is not null)
        {
            view.BindingContext = BindingContext;
        }
    }

    private void OnIsOpenChanged(bool open)
    {
        if (open && _handle is null)
        {
            Bind(Body);
            Bind(Footer);
            _handle = Show();
            if (_handle is null)
            {
                IsOpen = false;
                return;
            }

            _handle.Closed += (_, _) =>
            {
                _handle = null;
                IsOpen = false;
            };
        }
        else if (!open && _handle is not null)
        {
            var handle = _handle;
            _handle = null;
            handle.Close();
        }
    }
}
