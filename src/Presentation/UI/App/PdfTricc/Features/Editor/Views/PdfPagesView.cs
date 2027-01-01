using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Layouts;
using PdfTricc.Application.Common.Interfaces;
using PdfTricc.UI.Controls;
using PdfTricc.UI.Themes;

namespace PdfTricc.Features.Editor.Views;

/// <summary>Một điểm trên trang, tính bằng điểm (pt) từ góc trên trái của trang như đang hiện.</summary>
public readonly record struct PagePoint(int Page, double X, double Y);

/// <summary>
/// Các trang PDF xếp dọc, cuộn liên tục. Chỉ tạo và vẽ những trang đang ở gần vùng nhìn thấy nên file 500 trang vẫn nhẹ.
/// Dùng cho vùng xem chính, cột ảnh thu nhỏ (<see cref="IsThumbnails"/>) và lưới xếp trang (<see cref="CellWidth"/>).
/// </summary>
public sealed class PdfPagesView : ContentView
{
    private const double UnitsPerPoint = 96.0 / 72.0;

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
    private int? _dragPage; 
    private int _shownRow; 
    private long _turnedAt;
    private (Point From, double X, double Y)? _pan; 
    private IDispatcherTimer? _autoTimer;
    private long _autoAt;
    private double _autoRest;

    // Bấm và kéo ở cột ảnh thu nhỏ
    private const double DragThreshold = 6;
    private int? _pressedPage;
    private Point _pressedAt;
    private int _anchorPage; 
    private bool _selectOnRelease;
    private double _dragX;
    private double _dragViewportY;
    private int? _hoveredGap;
    private IDispatcherTimer? _dragTimer; 
    private double[] _dragRows = [];
    private int[]? _order; // đang kéo: trang nào nằm ở ô nào
    private int _dropAt; // số trang không kéo nằm trước chỗ thả
    private bool _dropping;
    private View? _ghost;
    private Rect _ghostFrom;

    public PdfPagesView()
    {
        _scroll = new ScrollView { Orientation = ScrollOrientation.Both, Content = _canvas };
        _scroll.Scrolled += (_, _) => OnScrolled();
        _scroll.SizeChanged += (_, _) => Arrange(keepPosition: true);
        _canvas.SizeChanged += (_, _) => Dispatcher.Dispatch(ApplyPendingScroll);
        _canvas.BackgroundColor = Colors.Transparent; 
        Content = _scroll;
        Unloaded += (_, _) =>
        {
            AutoScroll = 0;
            WatchMemory(false);
            if (!IsLoaded) // đóng tab: trả ngay bộ nhớ của các hình trang
            {
                _slots.Keys.ToList().ForEach(RemoveSlot);
            }
            else
            {
                WatchMemory(true);
            }
        };
        Loaded += (_, _) =>
        {
            WatchMemory(true);
            GoToPage(CurrentPage);
            UpdateSlots();
        };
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
                    element.BringIntoViewRequested += (_, e) => e.Handled = true; 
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
                                element.CapturePointer(e.Pointer); 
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

    /// <summary>Cho kéo ảnh thu nhỏ để đổi thứ tự.</summary>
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
    private int Columns { get; set; } = 1;

    /// <summary>Bề ngang của ảnh thu nhỏ.</summary>
    public double ThumbnailWidth { get; set; } = 92;

    /// <summary>Khác 0 thì ảnh thu nhỏ xếp thành lưới, mỗi ô rộng ít nhất chừng này, vừa bao nhiêu ô thì xếp bấy nhiêu.</summary>
    public double CellWidth { get; set; }

    private bool IsGrid => IsThumbnails && CellWidth > 0;

    /// <summary>Các trang đang được tạo hình, tức là ở gần vùng nhìn thấy.</summary>
    public IReadOnlyCollection<int> VisiblePages => _slots.Keys;

    /// <summary><see cref="VisiblePages"/> vừa đổi.</summary>
    public event EventHandler? VisiblePagesChanged;

    /// <summary>Lưới xếp trang: chuột vào khe trước trang ở vị trí này (bằng số trang là cuối file); null là ra khỏi khe.</summary>
    public event EventHandler<int?>? GapHovered;

    /// <summary>Lưới xếp trang: bấm vào khe.</summary>
    public event EventHandler<int>? GapPressed;

    /// <summary>Thả các trang đang chọn vào trước trang ở vị trí này (bằng số trang là cuối file).</summary>
    public Func<int, Task>? MovePages { get; set; }

    /// <summary>Đang kéo trang: các trang hiện theo thứ tự xem trước, chưa phải thứ tự của file.</summary>
    public bool IsReordering => _order is not null;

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
    public int PagePixels(int page) => page < _rects.Length ? (int)Math.Round(_rects[page].Width * PixelDensity) : 0;

    private double PixelDensity => Window?.DisplayDensity is > 0 and var d ? d : DeviceDisplay.MainDisplayInfo.Density is > 0 and var main ? main : 1;

    /// <summary>Làm tròn tới điểm ảnh thật của màn hình. Hình của trang lệch hay co đi dù chỉ một điểm ảnh là chữ bị nhoè.</summary>
    private double Snap(double length) => Math.Round(length * PixelDensity) / PixelDensity;

    /// <summary>Đặt một dải ngang khớp từng điểm ảnh với hình của trang; vị trí tính theo phần của chiều cao trang.</summary>
    public void PlaceBand(View view, int page, double top, double height)
    {
        if (page >= _rects.Length)
        {
            RemoveOverlay(view);
            return;
        }

        PlaceOverlay(view, page, new Rect(0, top * _rects[page].Height, _rects[page].Width, height * _rects[page].Height));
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

    /// <summary>Chỗ của một điểm trên trang, tính trong khung này; dùng để mở menu ngay tại đó.</summary>
    public Point PositionOf(PagePoint at) => new(_rects[at.Page].X + at.X * PixelsPerPoint - _scroll.ScrollX, _rects[at.Page].Y + at.Y * PixelsPerPoint - _scroll.ScrollY);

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

    private const double PageGap = 12; 
    private const double RowEnd = 36; 
    private const double Hidden = 1_000_000; 

    private double Gap => IsThumbnails ? 34 : 16; 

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
            ScrollTo(_pendingX, _canvas.HeightRequest); 
        }
    }

    /// <summary>Con trỏ đang ở trên chữ bôi được: hiện hình chữ I như trong trình duyệt.</summary>
    public bool IsOverText
    {
        get => _isOverText;
        set
        {
            if (_isOverText != value)
            {
                _isOverText = value;
                ApplyCursor();
            }
        }
    }

    private bool _isOverText;

    private void ApplyCursor()
    {
#if WINDOWS
        if (_canvas.Handler?.PlatformView is Microsoft.UI.Xaml.UIElement element)
        {
            typeof(Microsoft.UI.Xaml.UIElement).GetProperty("ProtectedCursor", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?
                .SetValue(element, IsPanning ? Microsoft.UI.Input.InputSystemCursor.Create(Microsoft.UI.Input.InputSystemCursorShape.Hand)
                    : IsOverText ? Microsoft.UI.Input.InputSystemCursor.Create(Microsoft.UI.Input.InputSystemCursorShape.IBeam) : null);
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
        element.PointerMoved += (_, e) =>
        {
            Drag(At(e));
            HoverGap(_pressedPage is null ? GapAt(At(e)) : null);
        };
        element.PointerExited += (_, _) => HoverGap(null);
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
        if (_dropping)
        {
            return;
        }

        EndDrag();
        RemoveGhost();
        if (PageOn(at) is not { } index)
        {
            // Bấm ra ngoài là bỏ chọn; cột ảnh thu nhỏ thì vẫn giữ trang đang xem.
            SelectedPages = IsGrid || _rects.Length == 0 ? [] : [Math.Min(CurrentPage, _rects.Length - 1)];
            if (GapAt(at) is { } gap)
            {
                GapPressed?.Invoke(this, gap);
            }

            return;
        }

        _pressedPage = index;
        _pressedAt = at;
        if (shift)
        {
            var from = Math.Min(_anchorPage, _rects.Length - 1);
            var range = Enumerable.Range(Math.Min(from, index), Math.Abs(from - index) + 1);
            Select(range, index);
            return;
        }

        _anchorPage = index;
        if (ctrl)
        {
            var rest = SelectedPages.Where(i => i != index).ToList();
            var chosen = SelectedPages.Contains(index) ? rest : rest.Append(index);
            if (chosen.Any())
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
        CurrentPage = SelectedPages.Contains(clicked) ? clicked : SelectedPages[^1];
    }

    private void Drag(Point at)
    {
        if (_pressedPage is not { } page || !CanReorder)
        {
            return;
        }

        if (_dragTimer is null)
        {
            if (at.Distance(_pressedAt) < DragThreshold || !SelectedPages.Contains(page) || SelectedPages.Count == _rects.Length)
            {
                return;
            }

            _dragTimer = Dispatcher.CreateTimer();
            _dragTimer.Interval = TimeSpan.FromMilliseconds(30);
            _dragTimer.Tick += (_, _) => ScrollWhileDragging();
            _dragTimer.Start();
            _dragRows = _rowBottoms;
            _dropAt = -1;
            Lift(page);
        }

        _dragX = at.X;
        _dragViewportY = at.Y - _scroll.ScrollY;
        Follow();
    }

    /// <summary>Nhấc trang lên: một bản của trang đi theo chuột, kéo nhiều trang thì thành chồng và có ghi số trang.</summary>
    private void Lift(int page)
    {
        var rect = _rects[page];
        var ghost = new Grid { InputTransparent = true, ZIndex = 5 };
        for (var under = Math.Min(SelectedPages.Count, 3) - 1; under > 0; under--)
        {
            ghost.Children.Add(Sheet(null, under * 5));
        }

        var top = Sheet(_slots.TryGetValue(page, out var slot) ? slot.Image.Source : null, 0);
        top.Shadow = new Shadow { Brush = new SolidColorBrush(Colors.Black), Opacity = 0.3f, Radius = 18, Offset = new Point(0, 8) };
        ghost.Children.Add(top);
        if (SelectedPages.Count > 1)
        {
            ghost.Children.Add(new Border
            {
                BackgroundColor = ShadcnColors.Primary,
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = 12 },
                Padding = new Thickness(8, 0),
                HeightRequest = 24,
                Margin = new Thickness(0, 6, 6, 0),
                HorizontalOptions = LayoutOptions.End,
                VerticalOptions = LayoutOptions.Start,
                Content = new Label { Text = $"{SelectedPages.Count} trang", FontSize = 12, FontFamily = ShadTheme.FontSemibold, TextColor = Colors.White, VerticalOptions = LayoutOptions.Center },
            });
        }

        _ghost = ghost;
        _ghostFrom = rect;
        AbsoluteLayout.SetLayoutBounds(ghost, rect);
        _canvas.Children.Add(ghost);
        Motion.Lift(ghost);
        HighlightAll();

        static Border Sheet(ImageSource? picture, double shift)
        {
            var sheet = new Border { BackgroundColor = Colors.White, StrokeShape = new Rectangle(), StrokeThickness = 2, Padding = 0, TranslationX = shift, TranslationY = shift, Content = new Image { Aspect = Aspect.Fill, Source = picture } };
            sheet.SetTokenBrush(Border.StrokeProperty, ShadToken.Primary);
            return sheet;
        }
    }

    /// <summary>Trang đang cầm đi theo chuột; các trang khác dạt ra để thấy trước thứ tự mới.</summary>
    private void Follow()
    {
        if (_ghost is null || _pressedPage is not { } page)
        {
            return;
        }

        (_ghost.TranslationX, _ghost.TranslationY) = (_dragX - _pressedAt.X, _scroll.ScrollY + _dragViewportY - _pressedAt.Y);

        // Tìm ô theo cách xếp lúc chưa kéo: các trang đang dạt không làm chỗ thả nhảy qua lại.
        var column = Math.Clamp((int)(_dragX / (_canvas.WidthRequest / Columns)), 0, Columns - 1);
        var cell = Math.Min(PageAt(_scroll.ScrollY + _dragViewportY, _dragRows) + column, _rects.Length - 1);
        var held = SelectedPages;
        var rest = Enumerable.Range(0, _rects.Length).Except(held).ToList();
        var at = _dropAt < 0 ? rest.Count(i => i < page) : _dropAt;
        at = Math.Clamp(cell < at ? cell : cell >= at + held.Count ? cell - held.Count + 1 : at, 0, rest.Count);
        if (at != _dropAt)
        {
            _dropAt = at;
            Reflow([.. rest.Take(at), .. held, .. rest.Skip(at)]);
        }
    }

    /// <summary>Trượt các trang tới chỗ của chúng theo thứ tự này; null là thứ tự thật của file.</summary>
    private void Reflow(int[]? order)
    {
        _order = order;
        ArrangeRows(out var height);
        _canvas.HeightRequest = order is null ? height : Math.Max(_canvas.HeightRequest, height);
        foreach (var (index, slot) in _slots)
        {
            Place(slot, index, animate: true);
        }

        UpdateSlots();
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
            Follow();
        }
    }

    private int? PageOn(Point at) => _slots.Keys.Where(i => _rects[i].Contains(at)).Select(i => (int?)i).FirstOrDefault();

    // Khe nằm giữa hai trang cùng hàng; cuối mỗi hàng và trước trang đầu cũng có một khe hẹp.
    private int? GapAt(Point at)
    {
        if (!IsGrid || _rects.Length == 0)
        {
            return null;
        }

        var first = PageAt(at.Y);
        var last = Math.Min(first + Columns, _rects.Length) - 1;
        if (at.Y < _rects[first].Top || at.Y > _rowBottoms[first / Columns] || at.X < _rects[first].Left - (first == 0 ? RowEnd : 0) || at.X > _rects[last].Right + RowEnd || PageOn(at) is not null)
        {
            return null;
        }

        return first + _rects.Skip(first).Take(last - first + 1).Count(r => r.Center.X < at.X);
    }

    private void HoverGap(int? gap)
    {
        if (gap != _hoveredGap)
        {
            _hoveredGap = gap;
            GapHovered?.Invoke(this, gap);
        }
    }

    /// <summary>Khung của khe trước trang <paramref name="position"/>, rộng <paramref name="width"/>. Khe ở chỗ xuống hàng thì vẽ ở cuối hàng trên.</summary>
    private Rect GapRect(int position, double width)
    {
        var before = Math.Max(0, position - 1);
        var (page, row) = (_rects[before], before / Columns);
        var x = position == 0 ? page.Left - RowEnd / 2
            : position < _rects.Length && position % Columns != 0 ? (page.Right + _rects[position].Left) / 2
            : page.Right + RowEnd / 2;
        return new Rect(x - width / 2, page.Top, width, _rowBottoms[row] - page.Top);
    }

    /// <summary>Đặt một dấu vào khe trước trang <paramref name="position"/>.</summary>
    public void PlaceInGap(View view, int position, double width)
    {
        if (_rects.Length == 0 || position > _rects.Length)
        {
            RemoveOverlay(view);
            return;
        }

        AbsoluteLayout.SetLayoutBounds(view, GapRect(position, width));
        if (!_canvas.Children.Contains(view))
        {
            _canvas.Children.Add(view);
        }
    }

    private void Release()
    {
        var page = _pressedPage;
        if (_dragTimer is null || _order is not { } order || page is null)
        {
            var select = _selectOnRelease;
            EndDrag();
            if (select && page is { } index)
            {
                Select([index], index);
            }

            return;
        }

        if (order.Select((p, i) => p == i).All(same => same))
        {
            EndDrag(); // thả lại chỗ cũ
            return;
        }

        var after = _dropAt + SelectedPages.Count;
        StopDrag();
        LandAsync(_rects[page.Value]).FireAndForget();
        DropAsync(after < order.Length ? order[after] : order.Length).FireAndForget();
    }

    // Giữ nguyên các trang ở chỗ mới trong lúc file được sửa, để không giật về chỗ cũ rồi mới nhảy sang.
    private async Task DropAsync(int position)
    {
        _dropping = true;
        try
        {
            await (MovePages?.Invoke(position) ?? Task.CompletedTask);
        }
        finally
        {
            _dropping = false;
            if (_order is not null)
            {
                Reflow(null); // không chuyển được
            }
        }
    }

    /// <summary>Trang đang cầm hạ xuống <paramref name="to"/> rồi biến mất, để lộ trang thật ở đó.</summary>
    private async Task LandAsync(Rect to)
    {
        if (_ghost is not { } ghost)
        {
            return;
        }

        await Motion.LandAsync(ghost, to.X - _ghostFrom.X, to.Y - _ghostFrom.Y);
        if (_ghost == ghost)
        {
            RemoveGhost();
        }
    }

    private void RemoveGhost()
    {
        if (_ghost is { } ghost)
        {
            _ghost = null;
            _canvas.Children.Remove(ghost);
            HighlightAll();
        }
    }

    private void StopDrag()
    {
        _pressedPage = null;
        _selectOnRelease = false;
        _dragTimer?.Stop();
        _dragTimer = null;
    }

    /// <summary>Bỏ kéo: các trang và trang đang cầm trượt về chỗ cũ.</summary>
    private void EndDrag()
    {
        if (_dropping)
        {
            return;
        }

        var page = _pressedPage;
        StopDrag();
        if (_order is not null)
        {
            Reflow(null);
            LandAsync(page is { } index ? _rects[index] : _ghostFrom).FireAndForget();
        }
    }

    // File đã đổi: chỗ cũ không còn đúng nên bỏ kéo ngay, không trượt.
    private void DropDrag()
    {
        StopDrag();
        _order = null;
        RemoveGhost();
    }

    /// <summary>File vừa được đổi thứ tự đúng như đang hiện: đánh lại số, giữ nguyên hình.</summary>
    private void Renumber(int[] order)
    {
        var slots = order.Select((page, i) => (i, Slot: _slots.GetValueOrDefault(page))).Where(s => s.Slot is not null).ToList();
        _slots.Clear();
        foreach (var (i, slot) in slots)
        {
            _slots[i] = slot!;
        }

        _rects = [.. order.Select(page => _rects[page])];
        _order = null;
        Arrange(keepPosition: true);
        HighlightAll();
        foreach (var (index, slot) in _slots.Where(s => s.Value.Image.Source is null))
        {
            RenderAsync(index, slot).FireAndForget();
        }
    }

    private void OnDocumentChanged()
    {
        AutoScroll = 0;
        DropDrag();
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
        if (_dropping && _order is { } order && order.Length == Document?.Pages.Count)
        {
            Renumber(order);
            return;
        }

        DropDrag();
        foreach (var index in _slots.Keys.Where(i => i >= (Document?.Pages.Count ?? 0)).ToList())
        {
            RemoveSlot(index);
        }

        RedrawAll();
    }

    private void OnZoomChanged() => RedrawAll();

    private void WatchMemory(bool isOn)
    {
        MemoryGuard.LevelChanged -= OnMemoryChanged;
        MemoryGuard.CanRetry -= OnCanSharpen;
        if (isOn)
        {
            MemoryGuard.LevelChanged += OnMemoryChanged;
            MemoryGuard.CanRetry += OnCanSharpen;
        }
    }

    private void OnCanSharpen(object? sender, EventArgs e)
    {
        foreach (var (index, slot) in _slots.Where(s => s.Value.IsReduced))
        {
            RenderAsync(index, slot, isRetry: true).FireAndForget();
        }
    }

    private void OnMemoryChanged(object? sender, EventArgs e)
    {
        if (MemoryGuard.Level == MemoryGuard.MemoryLevel.Normal)
        {
            UpdateSlots();
        }
        else if (HiddenBy() is { } hidden)
        {
            // Tab đang khuất: bỏ hình, quay lại thì vẽ lại.
            _slots.Keys.ToList().ForEach(RemoveSlot);
            hidden.PropertyChanged -= OnShownAgain;
            hidden.PropertyChanged += OnShownAgain;
        }
        else
        {
            UpdateSlots();
            if (MemoryGuard.Level == MemoryGuard.MemoryLevel.Critical && !IsThumbnails)
            {
                RedrawAll();
            }
        }
    }

    private void OnShownAgain(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IsVisible) && sender is VisualElement { IsVisible: true } shown)
        {
            shown.PropertyChanged -= OnShownAgain;
            UpdateSlots();
        }
    }

    private VisualElement? HiddenBy()
    {
        for (Element? at = this; at is not null; at = at.Parent)
        {
            if (at is VisualElement { IsVisible: false } hidden)
            {
                return hidden;
            }
        }

        return null;
    }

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
            ? Math.Min(ThumbnailWidth / page.Width, ThumbnailWidth * 1.63 / page.Height)
            : UnitsPerPoint * Zoom;

        // Chiều cao tính từ bề rộng đã làm tròn, đúng như lúc vẽ hình.
        var width = Math.Max(1, Math.Round(page.Width * scale * PixelDensity));
        return (width / PixelDensity, Math.Max(1, Math.Round(width * page.Height / page.Width)) / PixelDensity);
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

        if (IsGrid)
        {
            Columns = Math.Max(1, (int)(_scroll.Width / CellWidth));
        }

        var had = _rects.Length > 0;
        var width = ArrangeRows(out var tall);
        _canvas.WidthRequest = width;
        _canvas.HeightRequest = tall;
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

    /// <summary>Tính khung của từng trang, trả về bề rộng và chiều cao cần có.</summary>
    private double ArrangeRows(out double tall)
    {
        var count = Document!.Pages.Count;
        var sizes = (_order ?? Enumerable.Range(0, count)).Select(SizeOf).ToArray();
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
                rects[PageIn(row * Columns + i)] = new Rect(Snap(IsThumbnails ? i * cell + (cell - size.Width) / 2 : left), Snap(top), size.Width, size.Height);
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
        tall = Math.Max(y, _scroll.Height);
        return width;
    }

    /// <summary>Trang đang hiện ở ô này.</summary>
    private int PageIn(int cell) => _order?[cell] ?? cell;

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
        _pendingX = Snap(Math.Clamp(x, 0, Math.Max(0, _canvas.WidthRequest - _scroll.Width)));
        _pendingY = Snap(Math.Clamp(y, 0, Math.Max(0, _canvas.HeightRequest - _scroll.Height)));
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
    private int PageAt(double y) => PageAt(y, _rowBottoms);

    private int PageAt(double y, double[] bottoms)
    {
        if (IsPaged)
        {
            return _shownRow * Columns;
        }

        int low = 0, high = bottoms.Length - 1;
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (bottoms[middle] + Gap > y)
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
        var margin = MemoryGuard.Level == MemoryGuard.MemoryLevel.Normal ? _scroll.Height / 2 : 0;
        var first = PageAt(top - margin);
        var last = Math.Min(_rects.Length, PageAt(top + _scroll.Height + margin) + Columns) - 1;
        var near = Enumerable.Range(first, last - first + 1).Select(PageIn).ToHashSet();
        var changed = IsGrid || !near.SetEquals(_slots.Keys);
        foreach (var index in _slots.Keys.Where(i => !near.Contains(i)).ToList())
        {
            RemoveSlot(index);
        }

        foreach (var page in near.Where(i => !_slots.ContainsKey(i)))
        {
            AddSlot(page);
        }

        if (changed)
        {
            VisiblePagesChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void AddSlot(int index)
    {
        var image = new Image { Aspect = Aspect.Fill };
        var paper = new Border { BackgroundColor = Colors.White, StrokeShape = new Rectangle(), Padding = 0, Content = image };
        var slot = new Slot(paper, image);
        if (IsThumbnails)
        {
            slot.Number = new Label { FontSize = 11, HorizontalTextAlignment = TextAlignment.Center };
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
            slot.Clear();
            _canvas.Children.Remove(slot.Paper);
            if (slot.Number is not null)
            {
                _canvas.Children.Remove(slot.Number);
            }
        }
    }

    private void Place(Slot slot, int index, bool animate = false)
    {
        var rect = _rects[index];
        MoveTo(slot.Paper, rect.Inflate(slot.Paper.StrokeThickness, slot.Paper.StrokeThickness), animate); // nét viền nằm ngoài, không lấn vào hình
        if (slot.Number is not null)
        {
            slot.Number.Text = ((_order is null ? index : Array.IndexOf(_order, index)) + 1).ToString();
            MoveTo(slot.Number, new Rect(rect.Center.X - 30, rect.Bottom + 4, 60, 18), animate);
        }
    }

    private static void MoveTo(View view, Rect to, bool animate)
    {
        var from = AbsoluteLayout.GetLayoutBounds(view);
        if (from == to)
        {
            return; // đang trượt dở tới đúng chỗ này thì để nó trượt nốt
        }

        AbsoluteLayout.SetLayoutBounds(view, to);
        if (animate)
        {
            Motion.SettleAsync(view, from.X + view.TranslationX - to.X, from.Y + view.TranslationY - to.Y).FireAndForget();
        }
        else if (view.TranslationX != 0 || view.TranslationY != 0)
        {
            Motion.SettleAsync(view, 0, 0).FireAndForget();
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

        slot.Paper.Opacity = selected && _ghost is not null ? 0.3 : 1; // chỗ sẽ thả vào
        var stroke = Math.Max(1, Math.Round((selected ? 2 : 1) * PixelDensity)) / PixelDensity;
        if (Math.Abs(stroke - slot.Paper.StrokeThickness) > 0.01)
        {
            var grow = stroke - slot.Paper.StrokeThickness;
            slot.Paper.StrokeThickness = stroke;
            AbsoluteLayout.SetLayoutBounds(slot.Paper, AbsoluteLayout.GetLayoutBounds(slot.Paper).Inflate(grow, grow));
        }

        slot.Paper.SetTokenBrush(Border.StrokeProperty, selected ? ShadToken.Primary : ShadToken.Border);
    }

    /// <summary>Vẽ và đưa lên màn hình từng trang một: trang phóng to tốn cả trăm MB, vài trang cùng lúc là máy ít RAM không chịu nổi.</summary>
    private static readonly SemaphoreSlim Drawing = new(1, 1);

    private async Task RenderAsync(int index, Slot slot, bool isRetry = false)
    {
        slot.Rendering?.Cancel();
        var rendering = slot.Rendering = new CancellationTokenSource();
        var pixels = PagePixels(index);
        var isDrawing = false;
        try
        {
            if (!IsThumbnails)
            {
                await Drawing.WaitAsync(rendering.Token);
                isDrawing = true;
            }

            var fit = IsThumbnails ? pixels : await MemoryGuard.FitAsync(pixels, _rects[index].Height / _rects[index].Width, isRetry);
            rendering.Token.ThrowIfCancellationRequested();
            slot.IsReduced = fit < pixels;
            if (isRetry && slot.IsReduced && fit < slot.Pixels * 1.3)
            {
                return; // chưa nét hơn bao nhiêu, để lần sau
            }

            if (isRetry)
            {
                Log.Information("Đủ bộ nhớ hơn: trang {Page} vẽ lại rộng {Fit} thay vì {Old} điểm ảnh", index + 1, fit, slot.Pixels);
            }

            slot.Pixels = fit;
            var bmp = await Document!.RenderAsync(index, fit, rendering.Token);
            if (bmp is not null && !rendering.IsCancellationRequested)
            {
                if (IsThumbnails)
                {
                    slot.Image.Source = ImageSource.FromStream(() => new MemoryStream(bmp)); // hình nhỏ, và lúc kéo trang còn hiện thêm ở chỗ khác
                }
                else
                {
                    await slot.ShowAsync(bmp, rendering.Token);
                }

                PageDrawn?.Invoke(this, index);
            }
        }
        catch (OperationCanceledException)
        {
            // Trang đã cuộn qua hoặc đã đổi mức phóng.
        }
        catch (OutOfMemoryException ex)
        {
            (slot.IsReduced, slot.Pixels) = (true, 0);
            MemoryGuard.OnFailed(ex, $"vẽ trang rộng {pixels} điểm ảnh");
        }
        finally
        {
            if (isDrawing)
            {
                Drawing.Release();
            }
        }
    }

    private sealed class Slot(Border paper, Image image)
    {
        public Border Paper { get; } = paper;

        public Image Image { get; } = image;

        public Label? Number { get; set; }

        public CancellationTokenSource? Rendering { get; set; }

        /// <summary>Đang hiện bản mờ, hoặc chưa hiện được, vì thiếu bộ nhớ.</summary>
        public bool IsReduced { get; set; }

        /// <summary>Bề rộng của hình đang hiện.</summary>
        public int Pixels { get; set; }

#if WINDOWS
        private Microsoft.UI.Xaml.Media.Imaging.SoftwareBitmapSource? _shown;

        /// <summary>
        /// Đưa thẳng điểm ảnh vào hình của Windows và trả bộ nhớ của hình cũ ngay. Dùng ImageSource thì hình cũ phải chờ bộ dọn rác,
        /// mà bộ dọn rác không thấy phần bộ nhớ này: cuộn, phóng một lúc là hết bộ nhớ và app tự tắt.
        /// </summary>
        public async Task ShowAsync(byte[] bmp, CancellationToken cancellationToken)
        {
            var header = BitConverter.ToInt32(bmp, 10);
            using var bitmap = new global::Windows.Graphics.Imaging.SoftwareBitmap(
                global::Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, BitConverter.ToInt32(bmp, 18), -BitConverter.ToInt32(bmp, 22), global::Windows.Graphics.Imaging.BitmapAlphaMode.Ignore);
            bitmap.CopyFromBuffer(System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.AsBuffer(bmp, header, bmp.Length - header));
            var source = new Microsoft.UI.Xaml.Media.Imaging.SoftwareBitmapSource();
            try
            {
                await source.SetBitmapAsync(bitmap);
                cancellationToken.ThrowIfCancellationRequested();
                if (Image.Handler?.PlatformView is not Microsoft.UI.Xaml.Controls.Image image)
                {
                    throw new OperationCanceledException();
                }

                image.Source = source;
            }
            catch
            {
                source.Dispose();
                throw;
            }

            _shown?.Dispose();
            _shown = source;
        }

        public void Clear()
        {
            Image.Source = null;
            if (Image.Handler?.PlatformView is Microsoft.UI.Xaml.Controls.Image image)
            {
                image.Source = null;
            }

            _shown?.Dispose();
            _shown = null;
        }
#else
        public Task ShowAsync(byte[] bmp, CancellationToken cancellationToken)
        {
            Image.Source = ImageSource.FromStream(() => new MemoryStream(bmp));
            return Task.CompletedTask;
        }

        public void Clear() => Image.Source = null;
#endif
    }
}
