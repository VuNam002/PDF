using Microsoft.Maui.Layouts;

namespace PdfTricc.UI.Controls;

public enum OverlayPlacement
{
    Center,
    Bottom,
    Top,
    Right,
    Left,
    Point,
    SheetRight,
    SheetLeft,
    SheetTop,
    SheetBottom,
    BottomRight,
    TopRight
}

public sealed class OverlayOptions
{
    public OverlayPlacement Placement { get; init; } = OverlayPlacement.Center;

    public VisualElement? Anchor { get; init; }

    public Point? Position { get; init; }

    public bool Backdrop { get; init; }

    public bool BlockInput { get; init; } = true;

    public bool DismissOnOutside { get; init; } = true;

    public bool AlignEnd { get; init; }

    public bool MatchAnchorWidth { get; init; }

    public double Offset { get; init; } = 4;
}

public sealed class OverlayHandle
{
    private readonly Grid _host;
    private readonly AbsoluteLayout _layer;

    internal OverlayHandle(Grid host, AbsoluteLayout layer)
    {
        _host = host;
        _layer = layer;
    }

    public event EventHandler? Closed;

    public bool IsOpen { get; private set; } = true;

    public void Close()
    {
        if (!IsOpen)
        {
            return;
        }

        IsOpen = false;
        _host.Children.Remove(_layer);
        Closed?.Invoke(this, EventArgs.Empty);
    }
}

public static class ShadOverlay
{
    private const string HostId = "ShadOverlayHost";
    private const double SheetSize = 380;
    private const double Margin = 8;

    private static int _blocking;
    private static int _dialogs;

    /// <summary>Đang có hộp thoại hoặc danh sách chặn phần bên dưới: phím tắt cũng không được tác động xuống dưới.</summary>
    public static bool IsBlocking => _blocking > 0;

    /// <summary>Đang có hộp thoại (nền tối), không kể danh sách và menu.</summary>
    public static bool HasDialog => _dialogs > 0;

    public static Page? CurrentPage()
    {
        var page = Application.Current?.Windows.FirstOrDefault()?.Page;
        for (var i = 0; i < 10 && page is not null; i++)
        {
            Page? next = page.Navigation.ModalStack.LastOrDefault() ?? page switch
            {
                Shell shell => shell.CurrentPage,
                NavigationPage navigation => navigation.CurrentPage,
                FlyoutPage flyout => flyout.Detail,
                TabbedPage tabbed => tabbed.CurrentPage,
                _ => null
            };

            if (next is null || ReferenceEquals(next, page))
            {
                break;
            }

            page = next;
        }

        return page;
    }

    public static Grid? GetHost()
    {
        if (CurrentPage() is not ContentPage page)
        {
            return null;
        }

        if (page.Content is Grid existing && existing.ClassId == HostId)
        {
            return existing;
        }

        var original = page.Content;
        var host = new Grid { ClassId = HostId };
        page.Content = host;
        if (original is not null)
        {
            host.Children.Add(original);
        }

        return host;
    }

    public static OverlayHandle? Show(View content, OverlayOptions options)
    {
        var host = GetHost();
        if (host is null)
        {
            return null;
        }

        var layer = new AbsoluteLayout();
        var handle = new OverlayHandle(host, layer);

        if (options.BlockInput)
        {
            _blocking++;
            handle.Closed += (_, _) => _blocking--;
            if (options.Backdrop)
            {
                _dialogs++;
                handle.Closed += (_, _) => _dialogs--;
            }

            var backdrop = new BoxView
            {
                Color = options.Backdrop ? Color.FromRgba(0, 0, 0, 0.5) : Color.FromRgba(0, 0, 0, 0.01)
            };
            if (options.DismissOnOutside)
            {
                Shad.OnTap(backdrop, handle.Close);
                Shad.OnTap(backdrop, handle.Close, secondary: true);
            }

            AbsoluteLayout.SetLayoutFlags(backdrop, AbsoluteLayoutFlags.All);
            AbsoluteLayout.SetLayoutBounds(backdrop, new Rect(0, 0, 1, 1));
            layer.Children.Add(backdrop);
        }
        else
        {
            layer.InputTransparent = true;
            layer.CascadeInputTransparent = false;
        }

        if (options.MatchAnchorWidth && options.Anchor is not null && content.WidthRequest < 0)
        {
            content.WidthRequest = options.Anchor.Width;
        }

        layer.Children.Add(content);
        Place(host, content, options);
        host.Children.Add(layer);
        Animate(content, options.Placement);
        return handle;
    }

    public static Point GetPosition(VisualElement element, VisualElement host)
    {
#if WINDOWS
        if (element.Handler?.PlatformView is Microsoft.UI.Xaml.UIElement native &&
            host.Handler?.PlatformView is Microsoft.UI.Xaml.UIElement nativeHost)
        {
            var point = native.TransformToVisual(nativeHost).TransformPoint(new Windows.Foundation.Point(0, 0));
            return new Point(point.X, point.Y);
        }
#endif
        double x = 0;
        double y = 0;
        Element? current = element;
        while (current is VisualElement visual && !ReferenceEquals(visual, host))
        {
            x += visual.X + visual.TranslationX;
            y += visual.Y + visual.TranslationY;
            if (visual.Parent is ScrollView scroll)
            {
                x -= scroll.ScrollX;
                y -= scroll.ScrollY;
            }

            current = visual.Parent;
        }

        return new Point(x, y);
    }

    private static void Place(Grid host, View content, OverlayOptions options)
    {
        var auto = AbsoluteLayout.AutoSize;
        switch (options.Placement)
        {
            case OverlayPlacement.Center:
                AbsoluteLayout.SetLayoutFlags(content, AbsoluteLayoutFlags.PositionProportional);
                AbsoluteLayout.SetLayoutBounds(content, new Rect(0.5, 0.5, auto, auto));
                return;
            case OverlayPlacement.SheetRight:
                AbsoluteLayout.SetLayoutFlags(content, AbsoluteLayoutFlags.XProportional | AbsoluteLayoutFlags.HeightProportional);
                AbsoluteLayout.SetLayoutBounds(content, new Rect(1, 0, Size(content.WidthRequest), 1));
                return;
            case OverlayPlacement.SheetLeft:
                AbsoluteLayout.SetLayoutFlags(content, AbsoluteLayoutFlags.HeightProportional);
                AbsoluteLayout.SetLayoutBounds(content, new Rect(0, 0, Size(content.WidthRequest), 1));
                return;
            case OverlayPlacement.SheetTop:
                AbsoluteLayout.SetLayoutFlags(content, AbsoluteLayoutFlags.WidthProportional);
                AbsoluteLayout.SetLayoutBounds(content, new Rect(0, 0, 1, auto));
                return;
            case OverlayPlacement.SheetBottom:
                AbsoluteLayout.SetLayoutFlags(content, AbsoluteLayoutFlags.WidthProportional | AbsoluteLayoutFlags.YProportional);
                AbsoluteLayout.SetLayoutBounds(content, new Rect(0, 1, 1, auto));
                return;
            case OverlayPlacement.BottomRight:
                AbsoluteLayout.SetLayoutFlags(content, AbsoluteLayoutFlags.PositionProportional);
                AbsoluteLayout.SetLayoutBounds(content, new Rect(1, 1, auto, auto));
                return;
            case OverlayPlacement.TopRight:
                AbsoluteLayout.SetLayoutFlags(content, AbsoluteLayoutFlags.PositionProportional);
                AbsoluteLayout.SetLayoutBounds(content, new Rect(1, 0, auto, auto));
                return;
        }

        AbsoluteLayout.SetLayoutFlags(content, AbsoluteLayoutFlags.None);
        void Reposition()
        {
            var point = ComputeAnchored(host, content, options);
            AbsoluteLayout.SetLayoutBounds(content, new Rect(point.X, point.Y, auto, auto));
        }

        Reposition();
        content.SizeChanged += (_, _) => Reposition();
    }

    private static double Size(double request) => request > 0 ? request : SheetSize;

    private static Point ComputeAnchored(Grid host, View content, OverlayOptions options)
    {
        var width = Math.Max(content.Width, 0);
        var height = Math.Max(content.Height, 0);
        Point point;

        if (options.Position is Point position)
        {
            point = position;
        }
        else if (options.Anchor is VisualElement anchor)
        {
            var origin = GetPosition(anchor, host);
            point = options.Placement switch
            {
                OverlayPlacement.Top => new Point(origin.X, origin.Y - height - options.Offset),
                OverlayPlacement.Right => new Point(origin.X + anchor.Width + options.Offset, origin.Y),
                OverlayPlacement.Left => new Point(origin.X - width - options.Offset, origin.Y),
                _ => new Point(origin.X, origin.Y + anchor.Height + options.Offset)
            };

            if (options.AlignEnd && options.Placement is OverlayPlacement.Bottom or OverlayPlacement.Top)
            {
                point = new Point(origin.X + anchor.Width - width, point.Y);
            }
            else if (options.AlignEnd && options.Placement is OverlayPlacement.Right or OverlayPlacement.Left)
            {
                // Menu mở sang bên: căn đáy menu với đáy mục neo (như menu tài khoản ở chân thanh bên).
                point = new Point(point.X, origin.Y + anchor.Height - height);
            }

            if (options.Placement == OverlayPlacement.Bottom && point.Y + height > host.Height - Margin && origin.Y - height - options.Offset >= Margin)
            {
                point = new Point(point.X, origin.Y - height - options.Offset);
            }
        }
        else
        {
            point = new Point(Margin, Margin);
        }

        var x = Math.Max(Margin, Math.Min(point.X, host.Width - width - Margin));
        var y = Math.Max(Margin, Math.Min(point.Y, host.Height - height - Margin));
        return new Point(x, y);
    }

    private static void Animate(View content, OverlayPlacement placement)
    {
        content.Opacity = 0;
        switch (placement)
        {
            case OverlayPlacement.SheetRight:
                content.TranslationX = 80;
                break;
            case OverlayPlacement.SheetLeft:
                content.TranslationX = -80;
                break;
            case OverlayPlacement.SheetTop:
                content.TranslationY = -80;
                break;
            case OverlayPlacement.TopRight:
                content.TranslationY = -40;
                break;
            case OverlayPlacement.SheetBottom:
            case OverlayPlacement.BottomRight:
                content.TranslationY = 40;
                break;
            case OverlayPlacement.Center:
                content.Scale = 0.96;
                break;
        }

        content.FadeTo(1, 150);
        content.TranslateTo(0, 0, 200, Easing.CubicOut);
        content.ScaleTo(1, 150, Easing.CubicOut);
    }
}
