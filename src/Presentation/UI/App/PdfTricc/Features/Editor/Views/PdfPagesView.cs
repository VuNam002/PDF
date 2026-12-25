using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Layouts;
using PdfTricc.Application.Common.Interfaces;
using PdfTricc.UI.Themes;

namespace PdfTricc.Features.Editor.Views;

/// <summary>Một điểm trên trang, tính bằng điểm (pt) từ góc trên trái của trang như đang hiện.</summary>
public readonly record struct PagePoint(int Page, double X, double Y);

/// <summary>
/// Các trang PDF xếp dọc, cuộn liên tục. Chỉ tạo và vẽ những trang đang ở gần vùng nhìn thấy nên file 500 trang vẫn nhẹ.
/// Dùng cho cả vùng xem chính và cột ảnh thu nhỏ (<see cref="IsThumbnails"/>).
/// </summary>
public sealed class PdfPagesView : ContentView
{
    private const double UnitsPerPoint = 96.0 / 72.0;
    private const double ThumbnailWidth = 92;
    private const double ThumbnailMaxHeight = 150;

    public static readonly BindableProperty DocumentProperty = BindableProperty.Create(
        nameof(Document), typeof(IPdfDocument), typeof(PdfPagesView), propertyChanged: (b, _, _) => ((PdfPagesView)b).OnDocumentChanged());

    public static readonly BindableProperty CurrentPageProperty = BindableProperty.Create(
        nameof(CurrentPage), typeof(int), typeof(PdfPagesView), 0, BindingMode.TwoWay, propertyChanged: (b, o, _) => ((PdfPagesView)b).OnCurrentPageChanged());

    public static readonly BindableProperty ZoomProperty = BindableProperty.Create(
        nameof(Zoom), typeof(double), typeof(PdfPagesView), 1.0, propertyChanged: (b, _, _) => ((PdfPagesView)b).OnZoomChanged());

    public static readonly BindableProperty ContentVersionProperty = BindableProperty.Create(
        nameof(ContentVersion), typeof(int), typeof(PdfPagesView), 0, propertyChanged: (b, _, _) => ((PdfPagesView)b).OnContentChanged());

    public static readonly BindableProperty SelectedPagesProperty = BindableProperty.Create(
        nameof(SelectedPages), typeof(IReadOnlyList<int>), typeof(PdfPagesView), Array.Empty<int>(), BindingMode.TwoWay, propertyChanged: (b, _, _) => ((PdfPagesView)b).HighlightAll());

    public static readonly BindableProperty CanReorderProperty = BindableProperty.Create(nameof(CanReorder), typeof(bool), typeof(PdfPagesView), false);

    public static readonly BindableProperty IsTwoPagesProperty = BindableProperty.Create(
        nameof(IsTwoPages), typeof(bool), typeof(PdfPagesView), false, propertyChanged: (b, _, _) => ((PdfPagesView)b).OnLayoutChanged());

    public static readonly BindableProperty IsContinuousProperty = BindableProperty.Create(
        nameof(IsContinuous), typeof(bool), typeof(PdfPagesView), true, propertyChanged: (b, _, _) => ((PdfPagesView)b).OnLayoutChanged());

    public static readonly BindableProperty IsPanningProperty = BindableProperty.Create(
        nameof(IsPanning), typeof(bool), typeof(PdfPagesView), false, propertyChanged: (b, _, _) => ((PdfPagesView)b).ApplyCursor());

    public static readonly BindableProperty AutoScrollProperty = BindableProperty.Create(
        nameof(AutoScroll), typeof(double), typeof(PdfPagesView), 0.0, BindingMode.TwoWay, propertyChanged: (b, _, _) => ((PdfPagesView)b).OnAutoScrollChanged());

    private readonly ScrollView _scroll;
    private readonly AbsoluteLayout _canvas = [];
    private readonly Dictionary<int, Slot> _slots = [];
    private Rect[] _rects = [];
    private double[] _rowBottoms = [];
    private double? _pendingY;
    private double _pendingX;
    private double _pinnedY = double.NaN;
    private bool _updatingFromScroll;
    private int? _dragPage; // trang đang giữ chuột ở vùng xem chính
    private int _shownRow; // hàng đang hiện khi xem từng trang
    private long _turnedAt;
    private (Point From, double X, double Y)? _pan; // đang kéo trang bằng tay kéo
    private IDispatcherTimer? _autoTimer;
    private long _autoAt;
    private double _autoRest;

    // Bấm và kéo ở cột ảnh thu nhỏ
    private const double DragThreshold = 6;
    private readonly BoxView _dropLine = new() { Color = ShadcnColors.Primary, InputTransparent = true };
    private int? _pressedPage;
    private Point _pressedAt;
    private int _anchorPage; // đầu của khoảng chọn khi giữ Shift
    private bool _selectOnRelease;
    private double _dragViewportY;
    private IDispatcherTimer? _dragTimer; // khác null là đang kéo

    public PdfPagesView()
    {
        _scroll = new ScrollView { Orientation = ScrollOrientation.Both, Content = _canvas };
        _scroll.Scrolled += (_, _) => OnScrolled();
        _scroll.SizeChanged += (_, _) => Arrange(keepPosition: true);
        _canvas.SizeChanged += (_, _) => Dispatcher.Dispatch(ApplyPendingScroll);
        _canvas.BackgroundColor = Colors.Transparent; // để nhận chuột cả ở khoảng trống giữa các trang
        Content = _scroll;
        Unloaded += (_, _) => AutoScroll = 0;
        Loaded += (_, _) => GoToPage(CurrentPage); // quay lại từ màn khác thì về đúng trang đang xem
#if WINDOWS
        _canvas.HandlerChanged += (_, _) =>
        {
            if (_canvas.Handler?.PlatformView is Microsoft.UI.Xaml.UIElement element)
            {
                element.PointerWheelChanged += OnWheel;
                if (IsThumbnails)
                {
                    HookPointer(element);
                }
                else
                {
                    element.BringIntoViewRequested += (_, e) => e.Handled = true; // ô gõ nhận con trỏ không được làm trang tự cuộn
                    ApplyCursor();
                    element.PointerMoved += (_, e) =>
                    {
                        if (_pan is { } pan)
                        {
                            var now = e.GetCurrentPoint(null).Position;
                            _scroll.ScrollToAsync(
                                Math.Clamp(pan.X + pan.From.X - now.X, 0, Math.Max(0, _canvas.Width - _scroll.Width)),
                                Math.Clamp(pan.Y + pan.From.Y - now.Y, 0, Math.Max(0, _canvas.Height - _scroll.Height)), false).FireAndForget();
                            return;
                        }

                        var position = e.GetCurrentPoint(element).Position;
                        if (_dragPage is { } page && page < _rects.Length)
                        {
                            PageDragged?.Invoke(this, PointOn(page, position));
                        }
                        else
                        {
                            PageHovered?.Invoke(this, PointAt(position));
                        }
                    };
                    element.PointerExited += (_, _) => PageHovered?.Invoke(this, null);
                    element.PointerPressed += (_, e) =>
                    {
                        AutoScroll = 0;
                        if (e.GetCurrentPoint(element).Properties.IsLeftButtonPressed)
                        {
                            if (IsPanning)
                            {
                                var from = e.GetCurrentPoint(null).Position;
                                _pan = (new Point(from.X, from.Y), _scroll.ScrollX, _scroll.ScrollY);
                                element.CapturePointer(e.Pointer);
                                return;
                            }

                            var at = PointAt(e.GetCurrentPoint(element).Position);
                            IsControlDown = e.KeyModifiers.HasFlag(global::Windows.System.VirtualKeyModifiers.Control);
                            _dragPage = at?.Page;
                            if (at is not null)
                            {
                                element.CapturePointer(e.Pointer); // kéo ra ngoài trang vẫn theo được
                            }

                            PagePressed?.Invoke(this, at);
                        }
                    };
                    element.RightTapped += (_, e) =>
                    {
                        if (Handler?.PlatformView is Microsoft.UI.Xaml.UIElement self)
                        {
                            e.Handled = true;
                            var position = e.GetPosition(self);
                            MenuRequested?.Invoke(this, (PointAt(e.GetPosition(element)), new Point(position.X, position.Y)));
                        }
                    };
                    element.PointerReleased += (_, e) =>
                    {
                        if (_pan is not null)
                        {
                            _pan = null;
                            element.ReleasePointerCapture(e.Pointer);
                            return;
                        }

                        if (_dragPage is { } page)
                        {
                            _dragPage = null;
                            PageReleased?.Invoke(this, page);
                            element.ReleasePointerCapture(e.Pointer);
                        }
                    };
                    element.PointerCaptureLost += (_, _) =>
                    {
                        _pan = null;
                        if (_dragPage is not null)
                        {
                            _dragPage = null;
                            DragCancelled?.Invoke(this, EventArgs.Empty);
                        }
                    };
                }
            }
        };
#endif
    }

    /// <summary>Ctrl + lăn chuột: true là phóng to.</summary>
    public event EventHandler<bool>? ZoomRequested;

    /// <summary>Chuột đi qua trang (chỉ ở vùng xem chính); null khi ra ngoài trang.</summary>
    public event EventHandler<PagePoint?>? PageHovered;

    /// <summary>Bấm chuột trái vào vùng xem chính; null khi bấm ngoài trang.</summary>
    public event EventHandler<PagePoint?>? PagePressed;

    /// <summary>Bấm chuột phải ở vùng xem chính: điểm trên trang (null nếu ngoài trang), và chỗ bấm tính trong khung này để mở menu.</summary>
    public event EventHandler<(PagePoint? At, Point Position)>? MenuRequested;

    /// <summary>Đang giữ chuột trái và kéo; toạ độ luôn theo trang lúc bấm, có thể ra ngoài trang.</summary>
    public event EventHandler<PagePoint>? PageDragged;

    /// <summary>Nhả chuột trái sau khi bấm vào một trang.</summary>
    public event EventHandler<int>? PageReleased;

    /// <summary>Đang kéo thì bị ngắt (chuyển cửa sổ, chạm tay để cuộn…).</summary>
    public event EventHandler? DragCancelled;

    /// <summary>Phím Ctrl được giữ ở lần bấm chuột gần nhất.</summary>
    public bool IsControlDown { get; private set; }

    /// <summary>Các trang vừa được xếp lại: lớp phủ phải đặt lại chỗ.</summary>
    public event EventHandler? Arranged;

    /// <summary>Một trang vừa có hình mới.</summary>
    public event EventHandler<int>? PageDrawn;

    public double PixelsPerPoint => UnitsPerPoint * Zoom;

    public IPdfDocument? Document
    {
        get => (IPdfDocument?)GetValue(DocumentProperty);
        set => SetValue(DocumentProperty, value);
    }

    /// <summary>Trang đang xem (chỉ số từ 0).</summary>
    public int CurrentPage
    {
        get => (int)GetValue(CurrentPageProperty);
        set => SetValue(CurrentPageProperty, value);
    }

    public double Zoom
    {
        get => (double)GetValue(ZoomProperty);
        set => SetValue(ZoomProperty, value);
    }

    /// <summary>Đổi giá trị này thì đọc lại số trang, khổ trang và vẽ lại những trang đang hiện.</summary>
    public int ContentVersion
    {
        get => (int)GetValue(ContentVersionProperty);
        set => SetValue(ContentVersionProperty, value);
    }

    public bool IsThumbnails { get; set; }

    /// <summary>Các trang đang chọn (chỉ số từ 0, tăng dần), chỉ dùng ở chế độ ảnh thu nhỏ.</summary>
    public IReadOnlyList<int> SelectedPages
    {
        get => (IReadOnlyList<int>)GetValue(SelectedPagesProperty);
        set => SetValue(SelectedPagesProperty, value);
    }

    /// <summary>Cho kéo ảnh thu nhỏ để đổi thứ tự (chỉ khi xếp một cột).</summary>
    public bool CanReorder
    {
        get => (bool)GetValue(CanReorderProperty);
        set => SetValue(CanReorderProperty, value);
    }

    /// <summary>Xếp hai trang cạnh nhau như mở sách.</summary>
    public bool IsTwoPages
    {
        get => (bool)GetValue(IsTwoPagesProperty);
        set => SetValue(IsTwoPagesProperty, value);
    }

    /// <summary>Cuộn liền qua các trang; false là mỗi lần chỉ hiện một trang (hoặc một cặp trang), lăn chuột tới mép thì sang trang.</summary>
    public bool IsContinuous
    {
        get => (bool)GetValue(IsContinuousProperty);
        set => SetValue(IsContinuousProperty, value);
    }

    /// <summary>Tay kéo: giữ chuột và kéo để di chuyển trang, không bấm vào nội dung.</summary>
    public bool IsPanning
    {
        get => (bool)GetValue(IsPanningProperty);
        set => SetValue(IsPanningProperty, value);
    }

    /// <summary>Tốc độ tự cuộn (điểm ảnh mỗi giây), 0 là dừng. Tự về 0 khi tới cuối hoặc khi bấm chuột vào trang.</summary>
    public double AutoScroll
    {
        get => (double)GetValue(AutoScrollProperty);
        set => SetValue(AutoScrollProperty, value);
    }

    private bool IsPaged => !IsContinuous && !IsThumbnails;

    /// <summary>Số trang trên một hàng.</summary>
    public int Columns { get; set; } = 1;

    /// <summary>Bấm là chọn thêm hoặc bỏ chọn, không cần giữ Ctrl.</summary>
    public bool ToggleOnClick { get; set; }

    /// <summary>Thả các trang đang chọn vào trước trang ở vị trí này (bằng số trang là cuối file).</summary>
    public event EventHandler<int>? MoveRequested;

    /// <summary>Phóng cho trang đang xem rộng vừa vùng xem, hoặc thấy trọn cả trang.</summary>
    public void FitTo(bool wholePage)
    {
        if (Document is { } document && CurrentPage < document.Pages.Count && _scroll.Width > 100 && _scroll.Height > 100)
        {
            var page = CurrentPage;
            var row = document.Pages.Skip(page / Columns * Columns).Take(Columns).ToList();
            var width = (_scroll.Width - 48 - PageGap * (row.Count - 1)) / (row.Sum(p => p.Width) * UnitsPerPoint);
            Zoom = Math.Clamp(wholePage ? Math.Min(width, (_scroll.Height - 32) / (row.Max(p => p.Height) * UnitsPerPoint)) : width, 0.1, 5);
            GoToPage(page);
        }
    }

    /// <summary>Cuộn tới trang đang xem, dùng khi cột ảnh vừa được mở lại.</summary>
    public void ShowCurrent() => GoToPage(CurrentPage);

    /// <summary>Đặt một lớp phủ lên trang, <paramref name="rect"/> tính bằng điểm ảnh từ góc trên trái của trang.</summary>
    public void PlaceOverlay(View view, int page, Rect rect)
    {
        if (page >= _rects.Length)
        {
            RemoveOverlay(view);
            return;
        }

        AbsoluteLayout.SetLayoutBounds(view, rect.Offset(_rects[page].X, _rects[page].Y));
        if (!_canvas.Children.Contains(view))
        {
            _canvas.Children.Add(view);
        }
    }

    /// <summary>Bề rộng (điểm ảnh thật của màn hình) mà trang đang được vẽ.</summary>
    public int PagePixels(int page)
    {
        var density = Window?.DisplayDensity is > 0 and var d ? d : DeviceDisplay.MainDisplayInfo.Density;
        return page < _rects.Length ? (int)Math.Ceiling(_rects[page].Width * density) : 0;
    }

    /// <summary>Đặt một dải ngang khớp từng điểm ảnh với hình của trang; vị trí tính theo phần của chiều cao trang.</summary>
    public void PlaceBand(View view, int page, double top, double height)
    {
        if (page >= _rects.Length)
        {
            RemoveOverlay(view);
            return;
        }

        // Hình của trang nằm bên trong nét viền.
        var inset = _slots.TryGetValue(page, out var slot) ? Math.Clamp(slot.Image.Frame.X, 0, 2) : 0;
        var (width, tall) = (_rects[page].Width - 2 * inset, _rects[page].Height - 2 * inset);
        PlaceOverlay(view, page, new Rect(inset, inset + top * tall, width, height * tall));
    }

    /// <summary>Cuộn ngang vừa đủ để thấy lớp phủ, khi trang rộng hơn vùng xem.</summary>
    public void KeepVisibleAcross(View view)
    {
        var rect = AbsoluteLayout.GetLayoutBounds(view);
        var x = _pendingY is null ? _scroll.ScrollX : _pendingX;
        var target = Math.Max(Math.Min(x, rect.Left - 40), rect.Right + 40 - _scroll.Width);
        if (_canvas.WidthRequest > _scroll.Width + 1 && Math.Abs(target - x) >= 1)
        {
            ScrollTo(target, _pendingY ?? _scroll.ScrollY);
        }
    }

    /// <summary>Bề rộng còn nhìn thấy trên trang, tính từ <paramref name="x"/> (điểm ảnh, từ mép trái trang).</summary>
    public double RoomRightOf(int page, double x) =>
        page < _rects.Length ? Math.Min(_rects[page].Right, (_pendingY is null ? _scroll.ScrollX : _pendingX) + _scroll.Width - 12) - _rects[page].X - x : 0;

    public void RemoveOverlay(View view) => _canvas.Children.Remove(view);

    /// <summary>Cuộn vừa đủ để lớp phủ không bị khuất, kể cả dưới phần <paramref name="top"/> bị che ở mép trên.</summary>
    public void KeepVisible(View view, double top)
    {
        var rect = AbsoluteLayout.GetLayoutBounds(view);
        var y = _pendingY ?? _scroll.ScrollY;
        var target = Math.Max(Math.Min(y, rect.Top - top), rect.Bottom + 12 - _scroll.Height);
        if (Math.Abs(target - y) >= 1)
        {
            ScrollTo(_pendingY is null ? _scroll.ScrollX : _pendingX, target);
        }
    }

#if WINDOWS
    private PagePoint? PointAt(global::Windows.Foundation.Point at)
    {
        foreach (var page in _slots.Keys)
        {
            if (_rects[page].Contains(at.X, at.Y))
            {
                return PointOn(page, at);
            }
        }

        return null;
    }

    private PagePoint PointOn(int page, global::Windows.Foundation.Point at) =>
        new(page, (at.X - _rects[page].X) / PixelsPerPoint, (at.Y - _rects[page].Y) / PixelsPerPoint);
#endif

    private const double PageGap = 12; // giữa hai trang cạnh nhau
    private const double Hidden = 1_000_000; // xem từng trang: các trang khác nằm hẳn ra ngoài vùng xem

    private double Gap => IsThumbnails ? 34 : 16; // cột ảnh nhỏ chừa chỗ cho số trang

#if WINDOWS
    private void OnWheel(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (!IsThumbnails && e.KeyModifiers.HasFlag(global::Windows.System.VirtualKeyModifiers.Control))
        {
            e.Handled = true;
            ZoomRequested?.Invoke(this, e.GetCurrentPoint(null).Properties.MouseWheelDelta > 0);
        }
        else if (IsPaged && e.GetCurrentPoint(null).Properties is { IsHorizontalMouseWheel: false, MouseWheelDelta: not 0 and var delta })
        {
            var y = _pendingY ?? _scroll.ScrollY;
            if (delta < 0 ? y >= _canvas.HeightRequest - _scroll.Height - 1 : y <= 1)
            {
                e.Handled = true;
                TurnRow(delta < 0 ? 1 : -1);
            }
        }
    }
#endif

    // Bàn di chuột gửi rất nhiều lần lăn liền nhau: mỗi lần sang một trang rồi nghỉ một chút.
    private void TurnRow(int step)
    {
        var page = (_shownRow + step) * Columns;
        if (page < 0 || page >= _rects.Length || Environment.TickCount64 - _turnedAt < 250)
        {
            return;
        }

        _turnedAt = Environment.TickCount64;
        CurrentPage = page;
        if (step < 0)
        {
            ScrollTo(_pendingX, _canvas.HeightRequest); // lùi thì vào từ cuối trang trước
        }
    }

    private void ApplyCursor()
    {
#if WINDOWS
        if (_canvas.Handler?.PlatformView is Microsoft.UI.Xaml.UIElement element)
        {
            // WinUI chỉ cho lớp con đặt con trỏ chuột.
            typeof(Microsoft.UI.Xaml.UIElement).GetProperty("ProtectedCursor", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?
                .SetValue(element, IsPanning ? Microsoft.UI.Input.InputSystemCursor.Create(Microsoft.UI.Input.InputSystemCursorShape.Hand) : null);
        }
#endif
    }

    private void OnLayoutChanged()
    {
        Columns = IsTwoPages ? 2 : 1;
        Arrange(keepPosition: false);
        GoToPage(CurrentPage);
    }

    private void OnAutoScrollChanged()
    {
        _autoTimer?.Stop();
        _autoTimer = null;
        if (AutoScroll <= 0)
        {
            return;
        }

        (_autoAt, _autoRest) = (Environment.TickCount64, 0);
        _autoTimer = Dispatcher.CreateTimer();
        _autoTimer.Interval = TimeSpan.FromMilliseconds(16);
        _autoTimer.Tick += (_, _) => ScrollOn();
        _autoTimer.Start();
    }

    private void ScrollOn()
    {
        if (_pendingY is not null)
        {
            return;
        }

        if (Document is null || _scroll.ScrollY >= _canvas.Height - _scroll.Height - 1)
        {
            AutoScroll = 0;
            return;
        }

        var now = Environment.TickCount64;
        _autoRest += AutoScroll * Math.Min(now - _autoAt, 100) / 1000;
        _autoAt = now;
        var step = Math.Floor(_autoRest);
        if (step >= 1)
        {
            _autoRest -= step;
            _scroll.ScrollToAsync(_scroll.ScrollX, _scroll.ScrollY + step, false).FireAndForget();
        }
    }

#if WINDOWS
    private void HookPointer(Microsoft.UI.Xaml.UIElement element)
    {
        Point At(Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
        {
            var position = e.GetCurrentPoint(element).Position;
            return new Point(position.X, position.Y);
        }

        element.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(element).Properties.IsLeftButtonPressed)
            {
                element.CapturePointer(e.Pointer);
                Press(At(e), e.KeyModifiers.HasFlag(global::Windows.System.VirtualKeyModifiers.Control), e.KeyModifiers.HasFlag(global::Windows.System.VirtualKeyModifiers.Shift));
            }
        };
        element.PointerMoved += (_, e) => Drag(At(e));
        element.PointerReleased += (_, e) =>
        {
            Release();
            element.ReleasePointerCapture(e.Pointer);
        };
        element.PointerCaptureLost += (_, _) => EndDrag(); // chạm tay để cuộn, chuyển cửa sổ… thì bỏ kéo
    }
#endif

    private void Press(Point at, bool ctrl, bool shift)
    {
        EndDrag();
        var page = _slots.Keys.Where(i => _rects[i].Contains(at)).Select(i => (int?)i).FirstOrDefault();
        if (page is not { } index)
        {
            return;
        }

        _pressedPage = index;
        _pressedAt = at;
        if (shift)
        {
            var from = Math.Min(_anchorPage, _rects.Length - 1);
            var range = Enumerable.Range(Math.Min(from, index), Math.Abs(from - index) + 1);
            Select(ToggleOnClick ? range.Union(SelectedPages) : range, index);
            return;
        }

        _anchorPage = index;
        if (ctrl || ToggleOnClick)
        {
            var rest = SelectedPages.Where(i => i != index).ToList();
            var chosen = SelectedPages.Contains(index) ? rest : rest.Append(index);
            if (ToggleOnClick || chosen.Any())
            {
                Select(chosen, index);
            }
        }
        else if (SelectedPages.Contains(index))
        {
            _selectOnRelease = true; // có thể là bắt đầu kéo cả nhóm đang chọn
            CurrentPage = index;
        }
        else
        {
            Select([index], index);
        }
    }

    private void Select(IEnumerable<int> pages, int clicked)
    {
        SelectedPages = [.. pages.Order()];
        if (!ToggleOnClick)
        {
            CurrentPage = SelectedPages.Contains(clicked) ? clicked : SelectedPages[^1];
        }
    }

    private void Drag(Point at)
    {
        if (_pressedPage is not { } page || !CanReorder)
        {
            return;
        }

        if (_dragTimer is null)
        {
            if (at.Distance(_pressedAt) < DragThreshold || !SelectedPages.Contains(page))
            {
                return;
            }

            _dragTimer = Dispatcher.CreateTimer();
            _dragTimer.Interval = TimeSpan.FromMilliseconds(30);
            _dragTimer.Tick += (_, _) => ScrollWhileDragging();
            _dragTimer.Start();
            _canvas.Children.Add(_dropLine);
        }

        _dragViewportY = at.Y - _scroll.ScrollY;
        PlaceDropLine();
    }

    // Kéo tới sát mép trên hoặc dưới thì cột tự cuộn.
    private void ScrollWhileDragging()
    {
        const double edge = 40;
        var step = _dragViewportY < edge ? _dragViewportY - edge : Math.Max(0, _dragViewportY - (_scroll.Height - edge));
        var target = Math.Clamp(_scroll.ScrollY + Math.Clamp(step, -edge, edge) / 2, 0, Math.Max(0, _canvas.Height - _scroll.Height));
        if (Math.Abs(target - _scroll.ScrollY) >= 1)
        {
            _scroll.ScrollToAsync(0, target, false).FireAndForget();
            PlaceDropLine();
        }
    }

    private int DropPosition() => _rects.Count(r => r.Center.Y < _scroll.ScrollY + _dragViewportY);

    private void PlaceDropLine()
    {
        var position = DropPosition();
        var y = position < _rects.Length ? _rects[position].Top - 7 : _rects[^1].Bottom + Gap - 8;
        AbsoluteLayout.SetLayoutBounds(_dropLine, new Rect((_canvas.WidthRequest - ThumbnailWidth) / 2 - 8, y, ThumbnailWidth + 16, 3));
    }

    private void Release()
    {
        var page = _pressedPage;
        var select = _selectOnRelease;
        int? position = _dragTimer is null ? null : DropPosition();
        EndDrag();
        if (position is { } target)
        {
            MoveRequested?.Invoke(this, target);
        }
        else if (select && page is { } index)
        {
            Select([index], index);
        }
    }

    private void EndDrag()
    {
        _pressedPage = null;
        _selectOnRelease = false;
        if (_dragTimer is not null)
        {
            _dragTimer.Stop();
            _dragTimer = null;
            _canvas.Children.Remove(_dropLine);
        }
    }

    private void OnDocumentChanged()
    {
        AutoScroll = 0;
        EndDrag();
        foreach (var index in _slots.Keys.ToList())
        {
            RemoveSlot(index);
        }

        _rects = [];
        Arrange(keepPosition: false);
        GoToPage(CurrentPage);
    }

    private void OnContentChanged()
    {
        EndDrag();
        foreach (var index in _slots.Keys.Where(i => i >= (Document?.Pages.Count ?? 0)).ToList())
        {
            RemoveSlot(index);
        }

        RedrawAll();
    }

    private void OnZoomChanged() => RedrawAll();

    private void RedrawAll()
    {
        Arrange(keepPosition: true);
        foreach (var (index, slot) in _slots)
        {
            RenderAsync(index, slot).FireAndForget();
        }
    }

    private void OnCurrentPageChanged()
    {
        HighlightAll();

        if (IsPaged && _rects.Length > 0 && Math.Min(CurrentPage, _rects.Length - 1) / Columns != _shownRow)
        {
            Arrange(keepPosition: false);
            GoToPage(CurrentPage);
        }
        else if (!_updatingFromScroll)
        {
            GoToPage(CurrentPage);
        }
    }

    private (double Width, double Height) SizeOf(int index)
    {
        var page = Document!.Pages[index];
        var scale = IsThumbnails
            ? Math.Min(ThumbnailWidth / page.Width, ThumbnailMaxHeight / page.Height)
            : UnitsPerPoint * Zoom;
        return (page.Width * scale, page.Height * scale);
    }

    /// <summary>Tính lại chỗ của mọi trang. Giữ nguyên chỗ đang đọc khi phóng to hoặc đổi cỡ cửa sổ.</summary>
    private void Arrange(bool keepPosition)
    {
        if (Document is null || _scroll.Width <= 0)
        {
            return;
        }

        var focus = _pendingY ?? _scroll.ScrollY;
        var middle = _canvas.WidthRequest > 0 ? ((_pendingY is null ? _scroll.ScrollX : _pendingX) + _scroll.Width / 2) / _canvas.WidthRequest : 0.5;
        var anchor = 0;
        var fraction = 0.0;
        if (keepPosition && _rects.Length > 0)
        {
            anchor = Math.Min(PageAt(focus), Document.Pages.Count - 1);
            fraction = (focus - _rects[anchor].Y) / _rects[anchor].Height;
        }

        var had = _rects.Length > 0;
        var count = Document.Pages.Count;
        var sizes = Enumerable.Range(0, count).Select(SizeOf).ToArray();
        var rows = sizes.Chunk(Columns).ToList();
        var spread = IsThumbnails ? 0 : rows.Max(r => r.Sum(s => s.Width) + PageGap * (r.Length - 1)); // ảnh nhỏ thì chia ô đều nhau
        var width = Math.Max(_scroll.Width, (IsThumbnails ? sizes.Max(s => s.Width) * Columns : spread) + 32);
        var rects = new Rect[count];
        var y = 12.0;
        var cell = width / Columns;
        _shownRow = IsPaged ? Math.Clamp(CurrentPage, 0, count - 1) / Columns : 0;
        _rowBottoms = new double[rows.Count];
        for (var row = 0; row < rows.Count; row++)
        {
            var height = rows[row].Max(s => s.Height);
            var top = IsPaged ? Math.Max(12, (_scroll.Height - height) / 2) : y;
            var left = (width - rows[row].Sum(s => s.Width) - PageGap * (rows[row].Length - 1)) / 2 - (IsPaged && row != _shownRow ? Hidden : 0);
            for (var i = 0; i < rows[row].Length; i++)
            {
                var size = rows[row][i];
                rects[row * Columns + i] = new Rect(IsThumbnails ? i * cell + (cell - size.Width) / 2 : left, top, size.Width, size.Height);
                left += size.Width + PageGap;
            }

            _rowBottoms[row] = top + height;
            y += height + Gap;
        }

        if (IsPaged)
        {
            y = _rowBottoms[_shownRow] + 12;
        }

        _rects = rects;
        _canvas.WidthRequest = width;
        _canvas.HeightRequest = Math.Max(y, _scroll.Height);
        foreach (var (index, slot) in _slots)
        {
            Place(slot, index);
        }

        if (keepPosition && had)
        {
            ScrollTo(middle * width - _scroll.Width / 2, _rects[anchor].Y + fraction * _rects[anchor].Height);
        }
        else if (!had)
        {
            GoToPage(CurrentPage);
        }

        UpdateSlots();
        Arranged?.Invoke(this, EventArgs.Empty);
    }

    private void GoToPage(int index)
    {
        if (index < 0 || index >= _rects.Length)
        {
            return;
        }

        var rect = _rects[index];
        var top = _pendingY ?? _scroll.ScrollY;
        if (IsThumbnails)
        {
            if (rect.Top >= top && rect.Bottom + Gap <= top + _scroll.Height)
            {
                return;
            }

            ScrollTo(0, rect.Center.Y - _scroll.Height / 2);
            return;
        }

        // Trang vừa màn hình thì đặt giữa; rộng hơn thì bắt đầu từ mép trái của trang.
        var x = rect.Width <= _scroll.Width ? rect.Center.X - _scroll.Width / 2 : rect.X - 8;
        ScrollTo(x, rect.Y - 8);
    }

    private void ScrollTo(double x, double y)
    {
        _pendingX = Math.Clamp(x, 0, Math.Max(0, _canvas.WidthRequest - _scroll.Width));
        _pendingY = Math.Clamp(y, 0, Math.Max(0, _canvas.HeightRequest - _scroll.Height));
        _pinnedY = _pendingY.Value;
        UpdateSlots();
        Dispatcher.Dispatch(ApplyPendingScroll);
    }

    // Chỉ cuộn được khi vùng cuộn đã có chiều cao mới; chưa có thì chờ SizeChanged gọi lại.
    private void ApplyPendingScroll()
    {
        if (_pendingY is { } y && Math.Abs(_canvas.Height - _canvas.HeightRequest) < 1 && Math.Abs(_canvas.Width - _canvas.WidthRequest) < 1)
        {
            _pendingY = null;
            _scroll.ScrollToAsync(_pendingX, y, false).FireAndForget();
        }
    }

    private void OnScrolled()
    {
        if (_rects.Length == 0 || _pendingY is not null)
        {
            return;
        }

        UpdateSlots();

        // Vừa nhảy tới một trang thì giữ trang đó làm trang hiện tại, kể cả khi trang cuối quá ngắn để cuộn lên đầu.
        if (IsThumbnails || IsPaged || Math.Abs(_scroll.ScrollY - _pinnedY) < 2)
        {
            return;
        }

        _pinnedY = double.NaN;
        var atEnd = _scroll.ScrollY + _scroll.Height >= _canvas.HeightRequest - 1;
        _updatingFromScroll = true;
        var page = atEnd ? _rects.Length - 1 : PageAt(_scroll.ScrollY + _scroll.Height / 3);
        if (page / Columns != CurrentPage / Columns)
        {
            CurrentPage = page;
        }

        _updatingFromScroll = false;
    }

    /// <summary>Trang ở độ cao này (trang đầu hàng nếu xếp nhiều cột).</summary>
    private int PageAt(double y)
    {
        if (IsPaged)
        {
            return _shownRow * Columns;
        }

        int low = 0, high = _rowBottoms.Length - 1;
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (_rowBottoms[middle] + Gap > y)
            {
                high = middle;
            }
            else
            {
                low = middle + 1;
            }
        }

        return low * Columns;
    }

    /// <summary>Tạo các trang trong vùng nhìn thấy (thêm nửa màn hình mỗi phía) và bỏ các trang đã ở xa.</summary>
    private void UpdateSlots()
    {
        if (_rects.Length == 0)
        {
            return;
        }

        var top = _pendingY ?? _scroll.ScrollY;
        var margin = _scroll.Height / 2;
        var first = PageAt(top - margin);
        var last = Math.Min(_rects.Length, PageAt(top + _scroll.Height + margin) + Columns) - 1;
        foreach (var index in _slots.Keys.Where(i => i < first || i > last).ToList())
        {
            RemoveSlot(index);
        }

        for (var i = first; i <= last; i++)
        {
            if (!_slots.ContainsKey(i))
            {
                AddSlot(i);
            }
        }
    }

    private void AddSlot(int index)
    {
        var image = new Image { Aspect = Aspect.Fill };
        var paper = new Border { BackgroundColor = Colors.White, StrokeShape = new Rectangle(), Padding = 0, Content = image };
        var slot = new Slot(paper, image);
        if (IsThumbnails)
        {
            slot.Number = new Label { Text = (index + 1).ToString(), FontSize = 11, HorizontalTextAlignment = TextAlignment.Center };
            _canvas.Children.Add(slot.Number);
        }

        _slots[index] = slot;
        Highlight(slot, index);
        Place(slot, index);
        _canvas.Children.Add(paper);
        RenderAsync(index, slot).FireAndForget();
    }

    private void RemoveSlot(int index)
    {
        if (_slots.Remove(index, out var slot))
        {
            slot.Rendering?.Cancel();
            slot.Image.Source = null;
            _canvas.Children.Remove(slot.Paper);
            if (slot.Number is not null)
            {
                _canvas.Children.Remove(slot.Number);
            }
        }
    }

    private void Place(Slot slot, int index)
    {
        var rect = _rects[index];
        AbsoluteLayout.SetLayoutBounds(slot.Paper, rect);
        if (slot.Number is not null)
        {
            AbsoluteLayout.SetLayoutBounds(slot.Number, new Rect(rect.Center.X - 30, rect.Bottom + 4, 60, 18));
        }
    }

    private void HighlightAll()
    {
        foreach (var (index, slot) in _slots)
        {
            Highlight(slot, index);
        }
    }

    private void Highlight(Slot slot, int index)
    {
        var selected = IsThumbnails && SelectedPages.Contains(index);
        if (slot.Number is { } number)
        {
            number.SetToken(Label.TextColorProperty, selected ? ShadToken.Primary : ShadToken.MutedForeground);
            number.FontAttributes = selected ? FontAttributes.Bold : FontAttributes.None;
        }

        slot.Paper.StrokeThickness = selected ? 2 : 1;
        slot.Paper.SetTokenBrush(Border.StrokeProperty, selected ? ShadToken.Primary : ShadToken.Border);
    }

    private async Task RenderAsync(int index, Slot slot)
    {
        slot.Rendering?.Cancel();
        var rendering = slot.Rendering = new CancellationTokenSource();
        var pixels = PagePixels(index);
        try
        {
            var bmp = await Document!.RenderAsync(index, pixels, rendering.Token);
            if (bmp is not null && !rendering.IsCancellationRequested)
            {
                slot.Image.Source = ImageSource.FromStream(() => new MemoryStream(bmp));
                PageDrawn?.Invoke(this, index);
            }
        }
        catch (OperationCanceledException)
        {
            // Trang đã cuộn qua hoặc đã đổi mức phóng.
        }
    }

    private sealed class Slot(Border paper, Image image)
    {
        public Border Paper { get; } = paper;

        public Image Image { get; } = image;

        public Label? Number { get; set; }

        public CancellationTokenSource? Rendering { get; set; }
    }
}
