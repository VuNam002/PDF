#if WINDOWS
using PdfTricc.Application.Common.Interfaces;
using PdfTricc.Features.Editor.Services;
using PdfTricc.UI.Controls;
using VirtualKey = global::Windows.System.VirtualKey;

namespace PdfTricc.Features.Editor.Views;

/// <summary>Trình chiếu: mỗi lần một trang, đầy màn hình, nền đen. Bấm chuột hoặc phím mũi tên để chuyển trang, Esc để thôi.</summary>
internal sealed class SlideShow
{
    private readonly IPdfDocument _document;
    private readonly Action<int> _closed;
    private readonly Grid _host;
    private readonly Grid _layer = new() { BackgroundColor = Colors.Black, ZIndex = 1000 };
    private readonly Dictionary<int, Task<byte[]?>> _pictures = [];
    private readonly bool _wasFullScreen = FullScreen.IsOn;
    private Image? _shown;
    private int _page;
    private int _turn;

    private SlideShow(IPdfDocument document, int page, Action<int> closed, Grid host)
    {
        (_document, _page, _closed, _host) = (document, page, closed, host);
        var next = new TapGestureRecognizer();
        next.Tapped += (_, _) => Go(_page + 1);
        var back = new TapGestureRecognizer { Buttons = ButtonsMask.Secondary };
        back.Tapped += (_, _) => Go(_page - 1);
        _layer.GestureRecognizers.Add(next);
        _layer.GestureRecognizers.Add(back);
        var hint = new Label
        {
            Text = "Bấm chuột hoặc phím mũi tên để chuyển trang. Esc để thôi.",
            TextColor = Colors.White,
            FontSize = 14,
            Opacity = 0.85,
            ZIndex = 1,
            InputTransparent = true,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.End,
            Margin = 24,
        };
        _layer.Children.Add(hint);
        _layer.SizeChanged += (_, _) =>
        {
            _pictures.Clear(); // vẽ lại cho nét ở cỡ mới
            ShowAsync().FireAndForget();
        };
        host.Children.Add(_layer);
        FullScreen.Set(true);
        _layer.Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(3), () => _layer.Children.Remove(hint));
    }

    /// <summary>Lần trình chiếu đang mở, null là không có.</summary>
    public static SlideShow? Current { get; private set; }

    /// <param name="closed">Gọi khi thôi trình chiếu, nhận trang đang chiếu.</param>
    public static void Start(IPdfDocument document, int page, Action<int> closed)
    {
        if (Current is null && ShadOverlay.GetHost() is { } host)
        {
            Current = new SlideShow(document, page, closed, host);
        }
    }

    public void Close()
    {
        if (Current != this)
        {
            return;
        }

        Current = null;
        _turn++;
        _host.Children.Remove(_layer);
        FullScreen.Set(_wasFullScreen);
        _closed(_page);
    }

    public void Press(VirtualKey key)
    {
        switch (key)
        {
            case VirtualKey.Right or VirtualKey.Down or VirtualKey.PageDown or VirtualKey.Space or VirtualKey.Enter:
                Go(_page + 1);
                break;
            case VirtualKey.Left or VirtualKey.Up or VirtualKey.PageUp or VirtualKey.Back:
                Go(_page - 1);
                break;
            case VirtualKey.Home:
                Go(0);
                break;
            case VirtualKey.End:
                Go(int.MaxValue);
                break;
            case VirtualKey.Escape:
                Close();
                break;
        }
    }

    private void Go(int page)
    {
        page = Math.Clamp(page, 0, _document.Pages.Count - 1);
        if (page != _page)
        {
            _page = page;
            ShowAsync().FireAndForget();
        }
    }

    private async Task ShowAsync()
    {
        if (_layer.Width <= 0 || _layer.Height <= 0)
        {
            return;
        }

        var turn = ++_turn;
        foreach (var far in _pictures.Keys.Where(p => Math.Abs(p - _page) > 1).ToList())
        {
            _pictures.Remove(far);
        }

        var bmp = await DrawAsync(_page);
        if (turn != _turn || bmp is null)
        {
            return;
        }

        // Hình mới nằm đè lên một lát rồi mới bỏ hình cũ, để không nháy đen.
        var (old, image) = (_shown, new Image { Aspect = Aspect.AspectFit, InputTransparent = true, Source = ImageSource.FromStream(() => new MemoryStream(bmp)) });
        _shown = image;
        _layer.Children.Add(image);
        if (old is not null)
        {
            _layer.Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(150), () => _layer.Children.Remove(old));
        }

        if (_page + 1 < _document.Pages.Count)
        {
            await DrawAsync(_page + 1);
        }
    }

    private Task<byte[]?> DrawAsync(int page)
    {
        if (_pictures.TryGetValue(page, out var ready))
        {
            return ready;
        }

        var size = _document.Pages[page];
        var density = _layer.Window?.DisplayDensity is > 0 and var d ? d : 1;
        var width = size.Width * Math.Min(_layer.Width / size.Width, _layer.Height / size.Height) * density;
        return _pictures[page] = _document.RenderAsync(page, Math.Max(1, (int)width));
    }
}
#endif
