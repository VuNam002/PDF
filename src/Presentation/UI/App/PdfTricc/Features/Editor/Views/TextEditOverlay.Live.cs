using PdfTricc.Application.Common.Models;
using PdfTricc.Features.Editor.Pages;
using PdfTricc.UI.Controls;
using PdfTricc.UI.Themes;

namespace PdfTricc.Features.Editor.Views;

/// <summary>
/// Gõ thẳng trên trang như Word: PDFium vẽ chữ đang gõ bằng đúng font sẽ ghi vào file, ở đây vẽ con trỏ và vùng bôi đen, có thể qua nhiều dòng.
/// Ô gõ vẫn nhận phím nhưng ẩn đi. Chỗ nào không vẽ trước được (chữ xoay…) thì hiện ô gõ như thường.
/// </summary>
internal sealed partial class TextEditOverlay
{
    private const int DoubleClick = 450; // mili giây

    private readonly BoxView _caret = new() { InputTransparent = true, ZIndex = 13 };
    private readonly List<BoxView> _marked = []; // mỗi dòng bôi đen một mảng
    private Image? _tail; // phần còn lại của dòng trong ảnh scan, dời theo chữ đang gõ
    private readonly List<(int Page, Image Picture)> _leaving = []; // chữ vừa nhận, chờ trang vẽ lại xong mới gỡ để không nháy chữ cũ
    private IDispatcherTimer? _blink;
    private Image _picture = new();
    private int _livePage;
    private PdfTextPreview? _shown;
    private bool _refreshing;
    private bool _stale;
    private PagePoint? _click; // chỗ bấm để mở, đặt con trỏ khi đã biết vị trí từng chữ
    private int? _anchor; // đầu cố định của vùng đang kéo chọn
    private int _pivot; // đầu cố định của vùng đang chọn bằng Shift và phím mũi tên
    private (int Index, double X)? _goal; // hoành độ cần giữ khi bấm ↑ ↓ liên tiếp
    private PdfCaret? _followed; // chỗ con trỏ đã cuộn tới
    private (PagePoint At, long Time, int Count) _lastPress;
    private OverlayHandle? _menu;

    private void HookLive()
    {
        _viewer.PageDragged += (_, at) =>
        {
            if (_anchor is { } anchor && _shown is not null && _viewModel.IsEditingText)
            {
                Select(anchor, Nearest(at.X, at.Y));
            }
        };
        _viewer.PageReleased += (_, _) =>
        {
            _anchor = null;
            FocusLine();
        };
        _viewer.DragCancelled += (_, _) => _anchor = null;
        _viewer.PageDrawn += (_, page) =>
        {
            // Hình mới của trang còn mất một chút để giải mã.
            var done = _leaving.Where(l => l.Page == page).ToList();
            if (done.Count > 0)
            {
                _leaving.RemoveAll(done.Contains);
                _viewer.Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(120), () => done.ForEach(l => _viewer.RemoveOverlay(l.Picture)));
            }
        };
        _viewer.MenuRequested += (_, e) => OpenMenuAsync(e.At, e.Position).FireAndForget();
        _viewModel.TextFocusRequested += (_, _) => FocusLine();
        _viewModel.TextFormatted += (_, _) =>
        {
            if (_viewModel.Editing is { } editing)
            {
                _history.Change(editing.Draft.Text, Environment.TickCount64, editing.Draft.Look);
                ShowText(editing.Draft.Text);
                _entry.Focus();
                RefreshAsync().FireAndForget();
            }
        };
    }

    /// <summary>Thêm bớt dấu đầu dòng làm đổi chữ: đưa vào ô gõ, con trỏ và phần bôi đen vẫn ở chữ cũ.</summary>
    private void ShowText(string text)
    {
#if WINDOWS
        if (_entry.Handler?.PlatformView is Microsoft.UI.Xaml.Controls.TextBox box && box.Text != text)
        {
            var (start, length) = (box.SelectionStart, box.SelectionLength);
            var by = text.Length - box.Text.Length;
            box.Text = text;
            var from = Math.Clamp(start + by, 0, text.Length);
            box.Select(from, Math.Min(length, text.Length - from));
        }
#endif
    }

    private void OpenLive(TextEditSession editing)
    {
        var isNew = editing.Draft.IsNew && editing.Original is null;
        _cover.BackgroundColor = editing.Original is null ? _cover.BackgroundColor : Colors.Transparent;
        _tail = editing.Tail is null ? null : new Image { InputTransparent = true, ZIndex = 11, Aspect = Aspect.Fill };
        _picture = new Image { InputTransparent = true, ZIndex = 11, Aspect = Aspect.Fill };
        _livePage = editing.Page;
        _box.InputTransparent = !isNew;
        _box.Opacity = isNew ? 1 : 0;
        _click = editing.Draft.IsNew ? null : new PagePoint(editing.Page, editing.ClickX, editing.ClickY);
        if (_blink is null)
        {
            _blink = _viewer.Dispatcher.CreateTimer();
            _blink.Interval = TimeSpan.FromMilliseconds(530);
            _blink.Tick += (_, _) => _caret.Opacity = _caret.Opacity > 0 ? 0 : 1;
        }

        RefreshAsync().FireAndForget();
    }

    private void CloseLive()
    {
        _menu?.Close();
        _blink?.Stop();
        _viewer.RemoveOverlay(_caret);
        _marked.ForEach(_viewer.RemoveOverlay);
        if (_shown is not null)
        {
            // Nhận chữ thì nội dung file đổi ngay sau đây; bỏ (Esc) thì không đổi, gỡ luôn.
            var (picture, page, version) = (_picture, _livePage, _viewModel.ContentVersion);
            _leaving.Add((page, picture));
            if (_tail is { } tail)
            {
                _leaving.Add((page, tail));
            }

            _viewer.Dispatcher.Dispatch(() =>
            {
                if (_viewModel.ContentVersion == version)
                {
                    _leaving.Where(l => l.Page == page).ToList().ForEach(l => _viewer.RemoveOverlay(l.Picture));
                    _leaving.RemoveAll(l => l.Page == page);
                }
            });
        }

        (_shown, _tail, _click, _anchor, _goal, _followed, _lastPress) = (null, null, null, null, null, null, default);
    }

    /// <summary>Vẽ lại chữ đang gõ. Gõ nhanh hơn vẽ thì bỏ qua các lần giữa, chỉ vẽ lần mới nhất.</summary>
    private async Task RefreshAsync()
    {
        _stale = true;
        if (_refreshing)
        {
            return;
        }

        _refreshing = true;
        try
        {
            while (_stale && !_viewModel.IsBusy && _viewModel.Editing is { } editing)
            {
                _stale = false;
                var preview = await _viewModel.PreviewTextAsync(editing, await FitAsync(editing.Page));
                if (ReferenceEquals(_viewModel.Editing, editing) && !_viewModel.IsBusy)
                {
                    if (preview is not null && !_stale)
                    {
                        editing.Draft.Learn(preview.Styles);
                    }

                    Show(editing, preview);
                }
            }
        }
        finally
        {
            _refreshing = false;
        }
    }

    // Thiếu bộ nhớ thì vẽ còn một nửa, một phần tư: bề rộng không đổi theo từng phím nên hình không chớp.
    private async Task<int> FitAsync(int page)
    {
        var pixels = _viewer.PagePixels(page);
        if (pixels > 0 && _viewModel.Document?.Pages.ElementAtOrDefault(page) is { Width: > 0 } size)
        {
            var fit = await MemoryGuard.FitAsync(pixels, size.Height / size.Width, isQuiet: true);
            while (pixels > fit)
            {
                pixels /= 2;
            }
        }

        return pixels;
    }

    private void Show(TextEditSession editing, PdfTextPreview? preview)
    {
        if (preview is null && _shown is not null && editing.Draft.Place.Lines.Count > 1)
        {
            return; // gõ phải ký tự không font nào có: giữ hình cũ, ô gõ một dòng không hiện nổi cả đoạn
        }

        _shown = preview;
        _box.Opacity = preview is null ? 1 : 0;
        _box.InputTransparent = preview is not null;
        _cover.BackgroundColor = preview is null ? Colors.White : Colors.Transparent; // hình vẽ trước đã có mảng che
        if (preview is null)
        {
            _blink?.Stop();
            _viewer.RemoveOverlay(_picture);
            _viewer.RemoveOverlay(_caret);
            _marked.ForEach(_viewer.RemoveOverlay);
            if (_tail is { } hidden)
            {
                _viewer.RemoveOverlay(hidden);
            }

            return;
        }

        PlaceLive();
        Paint(_picture, preview.Pixels, preview.PixelWidth, preview.PixelHeight);
        if (_tail is { } tail && editing.Tail is { Picture: var rest })
        {
            Paint(tail, rest.Pixels, rest.Width, rest.Height);
        }

        StandAtClick();
        PlaceCaret();
    }

    private void PlaceLive()
    {
        if (_shown is { } shown)
        {
            _viewer.PlaceBand(_picture, _livePage, shown.Top, shown.Height);
            if (_tail is { } tail && _viewModel.Editing?.Tail is { } rest)
            {
                var at = rest.Picture.Bounds;
                _viewer.PlaceOverlay(tail, _livePage, new Rect((at.X + shown.Carets[^1].X - rest.After) * Scale, at.Y * Scale, at.Width * Scale, at.Height * Scale));
            }

            PlaceCaret();
        }
    }

    // Đưa thẳng điểm ảnh vào hình của Windows: không phải nén rồi giải mã lại ở mỗi phím gõ.
    private static void Paint(Image picture, byte[] content, int width, int height)
    {
#if WINDOWS
        if (picture.Handler?.PlatformView is Microsoft.UI.Xaml.Controls.Image image)
        {
            var bitmap = new Microsoft.UI.Xaml.Media.Imaging.WriteableBitmap(width, height);
            using (var pixels = System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.AsStream(bitmap.PixelBuffer))
            {
                pixels.Write(content, 0, content.Length);
            }

            bitmap.Invalidate();
            image.Stretch = Microsoft.UI.Xaml.Media.Stretch.Fill;
            image.Source = bitmap;
        }
#endif
    }

    /// <summary>Phần đang bôi đen trong ô gõ; dài 0 là chỉ có con trỏ.</summary>
    private (int Start, int Length) Range()
    {
#if WINDOWS
        if (_entry.Handler?.PlatformView is Microsoft.UI.Xaml.Controls.TextBox box) // MAUI nhận vị trí mới trễ hơn
        {
            return (box.SelectionStart, box.SelectionLength);
        }
#endif
        return (_entry.CursorPosition, _entry.SelectionLength);
    }

    private void PlaceCaret()
    {
        if (_shown is not { } shown || _viewModel.Editing is null)
        {
            return;
        }

        var (start, length) = Range();
        if (_click is null)
        {
            _viewModel.MoveCaret(start, length);
        }

        var last = shown.Carets.Count - 1;
        var from = Math.Clamp(start, 0, last);
        var to = Math.Clamp(start + length, from, last);
        if (to > from)
        {
            _blink?.Stop();
            _viewer.RemoveOverlay(_caret);
            Mark(shown.Carets, from, to);
            return;
        }

        _marked.ForEach(_viewer.RemoveOverlay);
        var caret = shown.Carets[from];
        _viewer.PlaceOverlay(_caret, _livePage, new Rect(caret.X * Scale, caret.Top * Scale, 1.5, (caret.Bottom - caret.Top) * Scale));
        _caret.Opacity = 1;
        _blink?.Stop();
        _blink?.Start(); // vừa di chuyển thì con trỏ hiện rõ rồi mới nháy tiếp
        if (_anchor is null && _click is null && caret != _followed)
        {
            _followed = caret;
            _viewer.KeepVisibleAcross(_caret);
            _viewer.KeepVisible(_caret, TopRoom);
        }
    }

    /// <summary>Tô phần bôi đen, mỗi dòng một mảng.</summary>
    private void Mark(IReadOnlyList<PdfCaret> carets, int from, int to)
    {
        var used = 0;
        for (var i = from; i < to;)
        {
            var end = i;
            var (top, bottom) = (carets[i].Top, carets[i].Bottom);
            while (end < to && carets[end + 1].Line == carets[i].Line)
            {
                end++;
                (top, bottom) = (Math.Min(top, carets[end].Top), Math.Max(bottom, carets[end].Bottom));
            }

            if (end > i)
            {
                if (used == _marked.Count)
                {
                    var box = new BoxView { InputTransparent = true, ZIndex = 12, Opacity = 0.3 };
                    box.SetToken(BoxView.ColorProperty, ShadToken.Primary);
                    _marked.Add(box);
                }

                _viewer.PlaceOverlay(_marked[used++], _livePage, new Rect(carets[i].X * Scale, top * Scale, Math.Max(1, (carets[end].X - carets[i].X) * Scale), (bottom - top) * Scale));
            }

            i = end + 1;
        }

        _marked.Skip(used).ToList().ForEach(_viewer.RemoveOverlay);
    }

    private void StandAtClick()
    {
        if (_click is { } click && _shown is not null && _entry.IsLoaded)
        {
            _click = null;
            var at = Nearest(click.X, click.Y);
            Select(at, at);
        }
    }

    /// <summary>Chỗ con trỏ gần điểm này nhất: chọn dòng trước, rồi chọn chữ trên dòng đó.</summary>
    private int Nearest(double x, double y)
    {
        static double Away(PdfCaret c, double y) => Math.Max(0, Math.Max(c.Top - y, y - c.Bottom)) + 0.01 * Math.Abs((c.Top + c.Bottom) / 2 - y);
        return NearestOn(_shown!.Carets.MinBy(c => Away(c, y))!.Line, x);
    }

    private int NearestOn(int line, double x)
    {
        var carets = _shown!.Carets;
        return Enumerable.Range(0, carets.Count).Where(i => carets[i].Line == line).MinBy(i => Math.Abs(carets[i].X - x));
    }

    private void Select(int from, int to)
    {
        var length = (_entry.Text ?? string.Empty).Length;
        (from, to) = (Math.Clamp(Math.Min(from, to), 0, length), Math.Clamp(Math.Max(from, to), 0, length));
#if WINDOWS
        if (_entry.Handler?.PlatformView is Microsoft.UI.Xaml.Controls.TextBox box)
        {
            box.Select(from, to - from);
        }
#endif
    }

    /// <summary>↑ ↓ Home End theo đúng các dòng nhìn thấy trên trang; ô gõ ẩn chỉ có một dòng nên không tự biết. Giữ Shift thì bôi đen.</summary>
    /// <param name="edge">Home hoặc End; không thì là ↑ hoặc ↓.</param>
    /// <returns>false là để ô gõ tự xử lý.</returns>
    private bool MoveByKey(bool back, bool edge, bool shift)
    {
        if (_shown is not { } shown || _composing)
        {
            return false;
        }

        var carets = shown.Carets;
        var (start, length) = Range();
        var end = start + length;
        var rest = length > 0 && _pivot == end ? end : start;
        var active = length > 0 && shift ? (rest == end ? start : end) : back ? start : end;
        active = Math.Clamp(active, 0, carets.Count - 1);
        var line = carets[active].Line;
        int target;
        if (edge)
        {
            var on = Enumerable.Range(0, carets.Count).Where(i => carets[i].Line == line);
            target = back ? on.First() : on.Last();
        }
        else
        {
            var x = _goal is { } goal && goal.Index == active ? goal.X : carets[active].X;
            var next = line + (back ? -1 : 1);
            if (!carets.Any(c => c.Line == next))
            {
                if (!shift)
                {
                    _viewModel.MoveLineAsync(back, x).FireAndForget();
                }

                return true;
            }

            target = NearestOn(next, x);
            _goal = (target, x);
        }

        if (shift)
        {
            _pivot = rest;
            Select(rest, target);
        }
        else
        {
            Select(target, target);
        }

        return true;
    }

    // Bấm chuột làm vùng cuộn giành con trỏ: trả lại cho ô gõ.
    private void FocusLine()
    {
#if WINDOWS
        if (_viewModel.IsEditingText && _entry.Handler?.PlatformView is Microsoft.UI.Xaml.Controls.TextBox box)
        {
            box.DispatcherQueue.TryEnqueue(() => box.Focus(Microsoft.UI.Xaml.FocusState.Programmatic));
        }
#endif
    }

    private bool IsInside(PagePoint at)
    {
        if (_shown is not { } shown || _viewModel.Editing is null || at.Page != _livePage)
        {
            return false;
        }

        var carets = shown.Carets;
        return at.Y >= carets.Min(c => c.Top) - 1 && at.Y <= carets.Max(c => c.Bottom) + 1 && at.X >= carets.Min(c => c.X) - 8 && at.X <= carets.Max(c => c.X) + 12;
    }

    /// <summary>Bấm vào chính chỗ đang gõ: đặt con trỏ, giữ Shift để bôi thêm, bấm đúp chọn từ, bấm ba lần chọn tất cả.</summary>
    private bool PressLine(PagePoint at)
    {
        if (!IsInside(at))
        {
            return false;
        }

        var text = _entry.Text ?? string.Empty;
        var index = Math.Min(Nearest(at.X, at.Y), text.Length);
        var now = Environment.TickCount64;
        var again = now - _lastPress.Time < DoubleClick && (Math.Abs(_lastPress.At.X - at.X) + Math.Abs(_lastPress.At.Y - at.Y)) * Scale < 5;
        var count = again ? _lastPress.Count % 3 + 1 : 1;
        _lastPress = (at, now, count);
        _anchor = null;
        if (count == 3)
        {
            Select(0, text.Length);
        }
        else if (count == 2)
        {
            var (from, to) = (index, index);
            while (from > 0 && text[from - 1] != ' ')
            {
                from--;
            }

            while (to < text.Length && text[to] != ' ')
            {
                to++;
            }

            Select(from, to);
        }
        else
        {
            var start = index;
#if WINDOWS
            if (IsDown(global::Windows.System.VirtualKey.Shift))
            {
                var (from, length) = Range();
                start = index < from + length ? from + length : from;
            }
#endif
            _anchor = start;
            Select(start, index);
        }

        FocusLine();
        return true;
    }

    // ---- Bấm chuột phải ----

    private async Task OpenMenuAsync(PagePoint? at, Point position)
    {
        if (_viewModel.IsBusy || at is not { } point)
        {
            return;
        }

        if (_viewModel.Editing is not null)
        {
            if (!IsInside(point))
            {
                return;
            }

            // Bấm trúng phần đang bôi đen thì giữ nguyên, bấm chỗ khác thì con trỏ nhảy tới đó.
            var (start, length) = Range();
            var index = Nearest(point.X, point.Y);
            if (length == 0 || index < start || index > start + length)
            {
                Select(index, index);
            }
        }
        else if (_viewModel.Tool == EditorTool.EditText)
        {
            await _viewModel.BeginTextAsync(point.Page, point.X, point.Y);
            if (_viewModel.Editing is null)
            {
                return;
            }
        }
        else if (_viewModel.Tool == EditorTool.Select && await _viewModel.PickAtAsync(point.Page, point.X, point.Y))
        {
            _viewModel.LearnPickedAsync().FireAndForget(); // menu mở ngay, phông và cỡ hiện ra khi dò xong
        }
        else if (_viewModel.Tool != EditorTool.Select || !await _viewModel.SelectAtAsync(point.Page, point.X, point.Y))
        {
            return;
        }

        ShowMenu(position);
    }

    private void ShowMenu(Point position)
    {
        _menu?.Close();
        var selected = Range().Length > 0;
        MenuEntry[] commands = _viewModel.IsEditingText
            ?
            [
                Item("Cắt", LucideIcons.Scissors, "Ctrl+X", selected, () => Run("cut")),
                Item("Sao chép", LucideIcons.Copy, "Ctrl+C", selected, () => Run("copy")),
                Item("Dán", LucideIcons.ClipboardPaste, "Ctrl+V", true, () => Run("paste")),
                new MenuEntry { Kind = MenuEntryKind.Separator },
                Item("Chọn tất cả", LucideIcons.BoxSelect, "Ctrl+A", true, () => Run("all")),
            ]
            : _viewModel.Picked is not null ?
            [
                Item("Sửa chữ", LucideIcons.SquarePen, "F2", _viewModel.CanEdit, () => _viewModel.EditPickedTextCommand.Execute(null)),
                Item("Sao chép", LucideIcons.Copy, "Ctrl+C", true, () => _viewModel.CopyItemsCommand.Execute(null)),
                new MenuEntry { Kind = MenuEntryKind.Separator },
                Item("Tô sáng", LucideIcons.Highlighter, "Ctrl+Shift+H", _viewModel.CanMark, () => _viewModel.HighlightAsync(0xFFFF00).FireAndForget()),
                Item("Bỏ tô sáng", LucideIcons.Eraser, string.Empty, _viewModel.CanMark, () => _viewModel.HighlightAsync(null).FireAndForget()),
                Item("Gạch chân", LucideIcons.Underline, "Ctrl+U", _viewModel.CanMark, () => _viewModel.UnderlineCommand.Execute(null)),
                Item("Gạch ngang", LucideIcons.Strikethrough, string.Empty, _viewModel.CanMark, () => _viewModel.StrikeCommand.Execute(null)),
            ]
            :
            [
                Item("Cắt", LucideIcons.Scissors, "Ctrl+X", _viewModel.CanCut, () => _viewModel.CutItemsCommand.Execute(null)),
                Item("Sao chép", LucideIcons.Copy, "Ctrl+C", _viewModel.HasSelection, () => _viewModel.CopyItemsCommand.Execute(null)),
                Item("Dán", LucideIcons.ClipboardPaste, "Ctrl+V", _viewModel.CanEdit, () => _viewModel.PasteCommand.Execute(null)),
                new MenuEntry { Kind = MenuEntryKind.Separator },
                Item("Xoá", LucideIcons.Trash2, "Delete", _viewModel.CanCut, () => _viewModel.DeleteItemsCommand.Execute(null)),
            ];
        _menu = TextMenu.Show(_viewer, position, _viewModel, _viewModel.CanFormat, commands);
        if (_menu is not { } menu)
        {
            return;
        }

        _viewModel.CloseMenu = menu.Close;
        menu.Closed += (_, _) =>
        {
            if (ReferenceEquals(_menu, menu))
            {
                _menu = null;
                _viewModel.CloseMenu = null;
            }

            FocusLine();
        };
    }

    private static MenuEntry Item(string text, string icon, string shortcut, bool enabled, Action run)
    {
        var entry = new MenuEntry { Text = text, Icon = icon, Shortcut = shortcut, IsEnabled = enabled };
        entry.Clicked += (_, _) => run();
        return entry;
    }

    private void Run(string command)
    {
#if WINDOWS
        if (_entry.Handler?.PlatformView is not Microsoft.UI.Xaml.Controls.TextBox box)
        {
            return;
        }

        switch (command)
        {
            case "cut":
                box.CutSelectionToClipboard();
                break;
            case "copy":
                box.CopySelectionToClipboard();
                break;
            case "paste":
                box.PasteFromClipboard();
                break;
            default:
                box.SelectAll();
                break;
        }
#endif
    }
}
