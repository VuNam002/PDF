using PdfTricc.UI.Themes;
using Microsoft.Maui.Controls.Shapes;

namespace PdfTricc.UI.Controls;

public class Separator : BoxView
{
    public static readonly BindableProperty OrientationProperty =
        BindableProperty.Create(nameof(Orientation), typeof(ShadOrientation), typeof(Separator), ShadOrientation.Horizontal,
            propertyChanged: (b, _, _) => ((Separator)b).Apply());

    public Separator()
    {
        this.SetToken(ColorProperty, ShadToken.Border);
        Apply();
    }

    public ShadOrientation Orientation
    {
        get => (ShadOrientation)GetValue(OrientationProperty);
        set => SetValue(OrientationProperty, value);
    }

    private void Apply()
    {
        if (Orientation == ShadOrientation.Horizontal)
        {
            HeightRequest = ShadTheme.Hairline;
            WidthRequest = -1;
            HorizontalOptions = LayoutOptions.Fill;
        }
        else
        {
            WidthRequest = ShadTheme.Hairline;
            HeightRequest = -1;
            VerticalOptions = LayoutOptions.Fill;
        }
    }
}

public class Skeleton : BoxView
{
    private const string AnimationName = "ShadSkeletonPulse";

    public Skeleton()
    {
        CornerRadius = 6;
        HeightRequest = 16;
        this.SetToken(ColorProperty, ShadToken.Muted);
        Loaded += (_, _) => Start();
        Unloaded += (_, _) => this.AbortAnimation(AnimationName);
    }

    private void Start()
    {
        var animation = new Animation
        {
            { 0, 0.5, new Animation(v => Opacity = v, 1, 0.5) },
            { 0.5, 1, new Animation(v => Opacity = v, 0.5, 1) }
        };
        animation.Commit(this, AnimationName, length: 2000, repeat: () => true);
    }
}

public class Spinner : ActivityIndicator
{
    public Spinner()
    {
        IsRunning = true;
        WidthRequest = 16;
        HeightRequest = 16;
        this.SetToken(ColorProperty, ShadToken.Foreground);
    }
}

public class Progress : Grid
{
    public static readonly BindableProperty ValueProperty =
        BindableProperty.Create(nameof(Value), typeof(double), typeof(Progress), 0d,
            propertyChanged: (b, _, _) => ((Progress)b).UpdateBar());

    public static readonly BindableProperty ColorTokenProperty =
        BindableProperty.Create(nameof(ColorToken), typeof(ShadToken), typeof(Progress), ShadToken.Primary,
            propertyChanged: (b, _, n) => ((Progress)b)._bar.SetToken(BoxView.ColorProperty, (ShadToken)n));

    private readonly BoxView _bar;

    /// <summary>Màu phần đã chạy.</summary>
    public ShadToken ColorToken
    {
        get => (ShadToken)GetValue(ColorTokenProperty);
        set => SetValue(ColorTokenProperty, value);
    }

    public Progress()
    {
        HeightRequest = 8;
        var track = new BoxView { CornerRadius = 4 };
        track.SetToken(BoxView.ColorProperty, ShadToken.Muted);
        _bar = new BoxView { CornerRadius = 4, HorizontalOptions = LayoutOptions.Start, WidthRequest = 0 };
        _bar.SetToken(BoxView.ColorProperty, ShadToken.Primary);
        Children.Add(track);
        Children.Add(_bar);
        SizeChanged += (_, _) => UpdateBar();
    }

    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    private void UpdateBar()
    {
        if (Width <= 0)
        {
            return;
        }

        _bar.WidthRequest = Width * Math.Clamp(Value, 0, 100) / 100;
    }
}

public class Kbd : Border
{
    public static readonly BindableProperty TextProperty =
        BindableProperty.Create(nameof(Text), typeof(string), typeof(Kbd), string.Empty,
            propertyChanged: (b, _, n) => ((Kbd)b)._label.Text = (string)n);

    private readonly Label _label = Shad.Text(null, 12, true, ShadToken.MutedForeground);

    public Kbd()
    {
        Content = _label;
        Padding = new Thickness(6, 1);
        StrokeThickness = ShadTheme.Hairline;
        StrokeShape = new RoundRectangle { CornerRadius = 4 };
        HorizontalOptions = LayoutOptions.Start;
        VerticalOptions = LayoutOptions.Center;
        this.SetToken(BackgroundColorProperty, ShadToken.Muted);
        this.SetTokenBrush(StrokeProperty, ShadToken.Border);
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }
}

public class Avatar : Border
{
    public static readonly BindableProperty SourceProperty =
        BindableProperty.Create(nameof(Source), typeof(ImageSource), typeof(Avatar), null,
            propertyChanged: (b, _, _) => ((Avatar)b).Update());

    public static readonly BindableProperty FallbackProperty =
        BindableProperty.Create(nameof(Fallback), typeof(string), typeof(Avatar), string.Empty,
            propertyChanged: (b, _, _) => ((Avatar)b).Update());

    public static readonly BindableProperty SizeProperty =
        BindableProperty.Create(nameof(Size), typeof(double), typeof(Avatar), 40d,
            propertyChanged: (b, _, _) => ((Avatar)b).Update());

    private readonly Image _image = new() { Aspect = Aspect.AspectFill };
    private readonly Label _fallback = Shad.Text(null, 14, true);

    public Avatar()
    {
        _fallback.HorizontalTextAlignment = TextAlignment.Center;
        StrokeThickness = 0;
        HorizontalOptions = LayoutOptions.Start;
        VerticalOptions = LayoutOptions.Center;
        this.SetToken(BackgroundColorProperty, ShadToken.Muted);
        Content = new Grid { Children = { _fallback, _image } };
        Update();
    }

    public ImageSource? Source
    {
        get => (ImageSource?)GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public string Fallback
    {
        get => (string)GetValue(FallbackProperty);
        set => SetValue(FallbackProperty, value);
    }

    public double Size
    {
        get => (double)GetValue(SizeProperty);
        set => SetValue(SizeProperty, value);
    }

    private void Update()
    {
        WidthRequest = Size;
        HeightRequest = Size;
        StrokeShape = new RoundRectangle { CornerRadius = Size / 2 };
        _fallback.FontSize = Math.Max(10, Size * 0.35);
        _fallback.Text = Fallback;
        _image.Source = Source;
        _image.IsVisible = Source is not null;
    }
}

public class AspectRatio : ContentView
{
    public static readonly BindableProperty RatioProperty =
        BindableProperty.Create(nameof(Ratio), typeof(double), typeof(AspectRatio), 16d / 9d);

    public double Ratio
    {
        get => (double)GetValue(RatioProperty);
        set => SetValue(RatioProperty, value);
    }

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        if (width <= 0 || Ratio <= 0)
        {
            return;
        }

        var target = width / Ratio;
        if (Math.Abs(HeightRequest - target) > 0.5)
        {
            HeightRequest = target;
        }
    }
}
