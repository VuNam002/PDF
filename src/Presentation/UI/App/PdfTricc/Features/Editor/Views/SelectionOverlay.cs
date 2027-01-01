using System.ComponentModel;
using Microsoft.Maui.Controls.Shapes;
using PdfTricc.Application.Common.Models;
using PdfTricc.Features.Editor.Pages;
using PdfTricc.UI.Themes;

namespace PdfTricc.Features.Editor.Views;

/// <summary>
/// Lớp chọn nằm trên vùng xem: bấm hoặc kéo khung để chọn, kéo để dời, kéo góc để đổi cỡ (UC03);
/// với công cụ "Chữ ký/Dấu" và "Che và gõ đè" thì kéo khung quanh vùng cần làm.
/// </summary>
internal sealed class SelectionOverlay
{
    private const double HandleSize = 10;
    private const double DragThreshold = 4;

    private enum Mode
    {
        Finding, // đang đọc xem bấm trúng mục nào
        Move,
        Resize,
        Marquee,
        Text, // bôi chữ trên trang scan
    }

    private sealed class Gesture(PagePoint start, bool toggle)
    {
        public PagePoint Start { get; } = start;
        public PagePoint Now { get; set; } = start;
        public bool Toggle { get; } = toggle;
        public Mode Mode { get; set; }
        public ItemSelection? Selection { get; set; }
        public int Corner { get; set; }
        public bool Dragging { get; set; }
        public bool Released { get; set; }
        public PdfPageItem? Clicked { get; set; } // bấm trúng nét vẽ: nhả chuột mới chọn, để kéo khung qua nó vẫn được
        public List<PdfPoint> Trail { get; } = [];
    }

    private readonly PdfPagesView _viewer;
    private readonly EditorPageViewModel _viewModel;
    private readonly PickOverlay _pick;
    private readonly List<Border> _outlines = [];
    private readonly Border _frame = Outline(12);
    private readonly Border _marquee = Outline(13);
    private readonly Border[] _handles = new Border[4]; // trên trái, trên phải, dưới trái, dưới phải
    private readonly Polyline _drawing = new() { InputTransparent = true, ZIndex = 13 }; // hình đang kéo dở
    private Gesture? _gesture;
    private (PagePoint At, long Time)? _lastClick;
    private int _pressing; // lần bấm thứ mấy, để bỏ kết quả đọc của lần bấm cũ
    private bool _released;
    private PagePoint? _latest;

    public SelectionOverlay(PdfPagesView viewer, EditorPageViewModel viewModel)
    {
        _viewer = viewer;
        _viewModel = viewModel;
        _pick = new PickOverlay(viewer, viewModel);
        _marquee.StrokeDashArray = [4, 3];
        for (var i = 0; i < 4; i++)
        {
            _handles[i] = Outline(14);
            _handles[i].BackgroundColor = Colors.White;
            _handles[i].StrokeShape = new RoundRectangle { CornerRadius = 2 };
        }

        _viewer.PagePressed += (_, at) => PressAsync(at).FireAndForget();
        _viewer.PageDragged += (_, at) => Drag(at);
        _viewer.PageReleased += (_, _) => Release();
        _viewer.DragCancelled += (_, _) => Cancel();
        _viewer.Arranged += (_, _) => Place();
        _viewModel.PropertyChanged += OnViewModelChanged;
    }

    private double Scale => _viewer.PixelsPerPoint;

    private bool DrawsArea => _viewModel.Tool is EditorTool.Signature or EditorTool.Cover or EditorTool.Capture || DrawsShape;

    private bool DrawsShape => _viewModel.Tool is EditorTool.Rectangle or EditorTool.Ellipse or EditorTool.Table or EditorTool.Line or EditorTool.Arrow or EditorTool.Pen;

    private static Border Outline(int zIndex)
    {
        var border = new Border { InputTransparent = true, StrokeThickness = 1, Padding = 0, ZIndex = zIndex, BackgroundColor = Colors.Transparent };
        border.SetTokenBrush(Border.StrokeProperty, ShadToken.Primary);
        return border;
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(EditorPageViewModel.Selection):
                Place();
                if (_viewModel.Selection is { Pasted: true } && _gesture is null)
                {
                    _viewer.KeepVisible(_frame, 12);
                }

                break;

            case nameof(EditorPageViewModel.Tool) or nameof(EditorPageViewModel.Document):
                Cancel();
                break;
        }
    }

    private async Task PressAsync(PagePoint? at)
    {
        _gesture = null;
        var press = ++_pressing;
        (_released, _latest) = (false, at);
        if (at is { } pressed)
        {
            _viewModel.RememberPress(pressed.Page, pressed.X, pressed.Y);
        }

        if (_viewModel.IsBusy || _viewModel.IsEditingText)
        {
            return;
        }

        if (at is not { } point)
        {
            (_viewModel.Selection, _viewModel.Picked) = (null, null);
            return;
        }

        var gesture = new Gesture(point, _viewer.IsControlDown);
        if (DrawsArea)
        {
            gesture.Mode = Mode.Marquee;
            _gesture = gesture;
            return;
        }

        if (_viewModel.Tool == EditorTool.Note)
        {
            await _viewModel.AddNoteAsync(point.Page, point.X, point.Y);
            return;
        }

        if (_viewModel.Tool == EditorTool.Stamp)
        {
            await _viewModel.PlaceStampAsync(point.Page);
            return;
        }

        if (_viewModel.Tool == EditorTool.Painter)
        {
            await _viewModel.PaintAsync(point.Page, point.X, point.Y);
            return;
        }

        if (_viewModel.Tool != EditorTool.Select)
        {
            return;
        }

        if (await _viewModel.FindNoteAsync(point.Page, point.X, point.Y) is { } note)
        {
            await _viewModel.OpenNoteAsync(point.Page, note);
            return;
        }

        if (!_viewModel.CanSelect || _pressing != press)
        {
            return;
        }

        if (_lastClick is var (last, time) && Environment.TickCount64 - time < 450 && last.Page == point.Page
            && Math.Max(Math.Abs(last.X - point.X), Math.Abs(last.Y - point.Y)) * Scale < DragThreshold
            && await _viewModel.FindItemAsync(point.Page, point.X, point.Y) is { Kind: PdfItemKind.Text })
        {
            _lastClick = null;
            await _viewModel.EditLineAsync(point.Page, point.X, point.Y);
            return;
        }

        _lastClick = (point, Environment.TickCount64);
        _gesture = gesture;
        (gesture.Released, gesture.Now) = (_released, _latest ?? point);
        if (_viewModel.Selection is { } current && current.Page == point.Page && !gesture.Toggle)
        {
            if (_viewModel.CanEdit && CornerAt(current.Bounds, point) is { } corner)
            {
                (gesture.Mode, gesture.Selection, gesture.Corner) = (Mode.Resize, current, corner);
                Settle(gesture);
                return;
            }

            if (current.Items.Any(i => i.Bounds.Contains(point.X, point.Y)))
            {
                (gesture.Mode, gesture.Selection) = (Mode.Move, current);
                Settle(gesture);
                return;
            }
        }

        var item = await _viewModel.FindItemAsync(point.Page, point.X, point.Y);
        if (_gesture != gesture)
        {
            return;
        }

        if (item is null or { Kind: PdfItemKind.Shape })
        {
            gesture.Clicked = item;
            if (!gesture.Toggle)
            {
                (_viewModel.Selection, _viewModel.Picked) = (null, null);
            }

            var onText = !gesture.Toggle && await _pick.PressAsync(point);
            if (_gesture != gesture)
            {
                return;
            }

            gesture.Mode = onText ? Mode.Text : Mode.Marquee;
        }
        else
        {
            _viewModel.SelectItem(point.Page, item, gesture.Toggle);
            (gesture.Mode, gesture.Selection) = (Mode.Move, _viewModel.Selection);
        }

        Settle(gesture);
    }

    // Chuột có thể đã kéo hoặc nhả trong lúc đọc trang.
    private void Settle(Gesture gesture)
    {
        if (!gesture.Released)
        {
            Drag(gesture.Now);
            return;
        }

        _gesture = null;
        if (gesture.Mode == Mode.Text && !IsNear(gesture.Start, gesture.Now))
        {
            _pick.Drag(gesture.Now);
        }
        else if (gesture.Clicked is { } shape && _viewModel.Picked is null)
        {
            _viewModel.SelectItem(gesture.Start.Page, shape, gesture.Toggle);
        }
    }

    private bool IsNear(PagePoint a, PagePoint b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y)) * Scale < DragThreshold;

    private int? CornerAt(PdfRect bounds, PagePoint at)
    {
        var reach = HandleSize / Scale;
        for (var i = 0; i < 4; i++)
        {
            var (x, y) = Corner(bounds, i);
            if (Math.Abs(at.X - x) <= reach && Math.Abs(at.Y - y) <= reach)
            {
                return i;
            }
        }

        return null;
    }

    private static (double X, double Y) Corner(PdfRect bounds, int index) =>
        (index % 2 == 0 ? bounds.X : bounds.Right, index < 2 ? bounds.Y : bounds.Bottom);

    private void Drag(PagePoint at)
    {
        _latest = at;
        if (_gesture is not { } gesture)
        {
            return;
        }

        gesture.Now = at;
        if (gesture.Mode == Mode.Finding)
        {
            return;
        }

        if (!gesture.Dragging && IsNear(gesture.Start, at))
        {
            return;
        }

        gesture.Dragging = true;
        if (DrawsShape)
        {
            PlaceDrawing(gesture);
        }
        else if (gesture.Mode == Mode.Text)
        {
            _pick.Drag(at);
        }
        else if (gesture.Mode == Mode.Marquee)
        {
            PlaceOn(_marquee, gesture.Start.Page, Area(gesture));
        }
        else if (gesture.Selection is not null && _viewModel.CanEdit)
        {
            Place();
        }
    }

    private PdfPoint Inside(PagePoint at)
    {
        var size = PageSize(at.Page);
        return new PdfPoint(Math.Clamp(at.X, 0, size.Width), Math.Clamp(at.Y, 0, size.Height));
    }

    /// <summary>Các điểm của hình đang kéo; đường gần ngang hoặc gần dọc thì nắn cho thẳng.</summary>
    private IReadOnlyList<PdfPoint> Drawn(Gesture gesture)
    {
        var (from, to) = (Inside(gesture.Start), Inside(gesture.Now with { Page = gesture.Start.Page }));
        if (_viewModel.Tool == EditorTool.Pen)
        {
            return [from, .. gesture.Trail];
        }

        if (_viewModel.Tool is EditorTool.Line or EditorTool.Arrow)
        {
            to = Math.Abs(to.Y - from.Y) < 0.04 * Math.Abs(to.X - from.X) ? to with { Y = from.Y } : Math.Abs(to.X - from.X) < 0.04 * Math.Abs(to.Y - from.Y) ? to with { X = from.X } : to;
        }

        return [from, to];
    }

    private void PlaceDrawing(Gesture gesture)
    {
        if (_viewModel.Tool == EditorTool.Pen)
        {
            gesture.Trail.Add(Inside(gesture.Now with { Page = gesture.Start.Page }));
        }

        var points = Drawn(gesture);
        var (a, b) = (points[0], points[^1]);
        IEnumerable<PdfPoint> line = _viewModel.Tool switch
        {
            EditorTool.Rectangle or EditorTool.Table => [a, new PdfPoint(b.X, a.Y), b, new PdfPoint(a.X, b.Y), a],
            EditorTool.Ellipse => Enumerable.Range(0, 49).Select(i => i * Math.PI / 24).Select(t => new PdfPoint((a.X + b.X) / 2 + (b.X - a.X) / 2 * Math.Cos(t), (a.Y + b.Y) / 2 + (b.Y - a.Y) / 2 * Math.Sin(t))),
            _ => points,
        };
        _drawing.Stroke = new SolidColorBrush(_viewModel.StrokeColorView);
        _drawing.StrokeThickness = Math.Max(1, _viewModel.StrokeWidth * Scale);
        _drawing.Points = [.. line.Select(p => new Point(p.X * Scale, p.Y * Scale))];
        var size = PageSize(gesture.Start.Page);
        _viewer.PlaceOverlay(_drawing, gesture.Start.Page, new Rect(0, 0, size.Width * Scale, size.Height * Scale));
    }

    private PdfPageSize PageSize(int page) => _viewModel.Document is { } document && page < document.Pages.Count ? document.Pages[page] : new PdfPageSize(1, 1);

    private PdfRect Area(Gesture gesture)
    {
        var size = PageSize(gesture.Start.Page);
        var (x1, x2) = (Math.Clamp(Math.Min(gesture.Start.X, gesture.Now.X), 0, size.Width), Math.Clamp(Math.Max(gesture.Start.X, gesture.Now.X), 0, size.Width));
        var (y1, y2) = (Math.Clamp(Math.Min(gesture.Start.Y, gesture.Now.Y), 0, size.Height), Math.Clamp(Math.Max(gesture.Start.Y, gesture.Now.Y), 0, size.Height));
        return new PdfRect(x1, y1, x2 - x1, y2 - y1);
    }

    /// <summary>Khung sẽ có nếu nhả chuột lúc này, luôn nằm trong trang (BR07).</summary>
    private PdfRect Target(Gesture gesture)
    {
        var from = gesture.Selection!.Bounds;
        var size = PageSize(gesture.Selection.Page);
        if (gesture.Mode == Mode.Move)
        {
            return @from with { X = Inside(from.X + gesture.Now.X - gesture.Start.X, from.Width, size.Width), Y = Inside(from.Y + gesture.Now.Y - gesture.Start.Y, from.Height, size.Height) };
        }

        // Góc đối diện đứng yên, giữ tỷ lệ.
        var (left, top) = (gesture.Corner % 2 == 0, gesture.Corner < 2);
        var (fixedX, fixedY) = Corner(from, 3 - gesture.Corner);
        var scale = Math.Max((left ? fixedX - gesture.Now.X : gesture.Now.X - fixedX) / from.Width, (top ? fixedY - gesture.Now.Y : gesture.Now.Y - fixedY) / from.Height);
        var most = Math.Min((left ? fixedX : size.Width - fixedX) / from.Width, (top ? fixedY : size.Height - fixedY) / from.Height);
        var least = Math.Max(4 / from.Width, 4 / from.Height);
        scale = Math.Clamp(scale, Math.Min(least, 1), Math.Max(most, Math.Min(least, 1)));
        var (width, height) = (from.Width * scale, from.Height * scale);
        return new PdfRect(left ? fixedX - width : fixedX, top ? fixedY - height : fixedY, width, height);

        static double Inside(double at, double length, double page) => length >= page ? at : Math.Clamp(at, 0, page - length);
    }

    private void Release()
    {
        _released = true;
        if (_gesture is not { } gesture)
        {
            return;
        }

        if (gesture.Mode == Mode.Finding)
        {
            gesture.Released = true;
            return;
        }

        _gesture = null;
        _viewer.RemoveOverlay(_marquee);
        _viewer.RemoveOverlay(_drawing);
        var page = gesture.Start.Page;
        if (DrawsShape)
        {
            if (gesture.Dragging)
            {
                _viewModel.DrawAsync(page, Drawn(gesture)).FireAndForget();
            }

            return;
        }

        if (gesture is { Dragging: false, Clicked: { } shape } && _viewModel.Picked is null)
        {
            _viewModel.SelectItem(page, shape, gesture.Toggle);
            return;
        }

        if (gesture.Mode == Mode.Marquee)
        {
            var area = Area(gesture);
            if (!gesture.Dragging || area.Width < 3 || area.Height < 3)
            {
                return;
            }

            (_viewModel.Tool switch
            {
                EditorTool.Signature => _viewModel.PickSignatureAsync(page, area),
                EditorTool.Cover => _viewModel.BeginCoverAsync(page, area),
                EditorTool.Capture => _viewModel.CopyAreaAsync(page, area),
                _ => _viewModel.SelectAreaAsync(page, area),
            }).FireAndForget();
        }
        else if (gesture is { Dragging: true, Selection: { } selection } && _viewModel.CanEdit)
        {
            FinishAsync(selection, Target(gesture)).FireAndForget();
        }
        else if (gesture is { Selection.Items.Count: > 1, Toggle: false, Mode: Mode.Move })
        {
            PickOneAsync(gesture.Start).FireAndForget(); // bấm vào một mục trong nhóm đang chọn
        }

        async Task FinishAsync(ItemSelection moved, PdfRect to)
        {
            await _viewModel.TransformAsync(moved, to);
            Place(); // không sửa được thì khung về chỗ cũ
        }

        async Task PickOneAsync(PagePoint at)
        {
            if (await _viewModel.FindItemAsync(at.Page, at.X, at.Y) is { } item)
            {
                _viewModel.SelectItem(at.Page, item, toggle: false);
            }
        }
    }

    private void Cancel()
    {
        _gesture = null;
        _viewer.RemoveOverlay(_marquee);
        _viewer.RemoveOverlay(_drawing);
        Place();
    }

    private void Place()
    {
        var selection = _viewModel.Selection;
        var count = selection?.Items.Count ?? 0;
        while (_outlines.Count > (count > 1 ? count : 0))
        {
            _viewer.RemoveOverlay(_outlines[^1]);
            _outlines.RemoveAt(_outlines.Count - 1);
        }

        if (selection is null)
        {
            _viewer.RemoveOverlay(_frame);
            foreach (var handle in _handles)
            {
                _viewer.RemoveOverlay(handle);
            }

            return;
        }

        var from = selection.Bounds;
        var to = _gesture is { Dragging: true, Mode: Mode.Move or Mode.Resize } gesture && ReferenceEquals(gesture.Selection, selection) && _viewModel.CanEdit ? Target(gesture) : from;
        PlaceOn(_frame, selection.Page, to);
        for (var i = 0; i < 4; i++)
        {
            var (x, y) = Corner(to, i);
            _viewer.PlaceOverlay(_handles[i], selection.Page, new Rect(x * Scale - HandleSize / 2, y * Scale - HandleSize / 2, HandleSize, HandleSize));
        }

        if (count > 1)
        {
            while (_outlines.Count < count)
            {
                var outline = Outline(12);
                outline.Opacity = 0.5;
                _outlines.Add(outline);
            }

            var (sx, sy) = (to.Width / from.Width, to.Height / from.Height);
            for (var i = 0; i < count; i++)
            {
                var item = selection.Items[i].Bounds;
                PlaceOn(_outlines[i], selection.Page, new PdfRect(to.X + (item.X - from.X) * sx, to.Y + (item.Y - from.Y) * sy, item.Width * sx, item.Height * sy));
            }
        }
    }

    private void PlaceOn(View view, int page, PdfRect rect) =>
        _viewer.PlaceOverlay(view, page, new Rect(rect.X * Scale - 1, rect.Y * Scale - 1, Math.Max(2, rect.Width * Scale + 2), Math.Max(2, rect.Height * Scale + 2)));
}
