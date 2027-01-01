using System.ComponentModel;
using PdfTricc.Application.Common.Models;
using PdfTricc.Features.Editor.Pages;
using PdfTricc.UI.Controls;
using PdfTricc.UI.Themes;

namespace PdfTricc.Features.Editor.Views;

/// <summary>
/// Lớp sửa chữ nằm trên vùng xem (UC02): khung mờ khi rê chuột qua dòng chữ hoặc đoạn văn, và ô gõ đặt đúng chỗ dòng đang sửa.
/// Ô gõ là TextBox thật của Windows nên Unikey gõ được như ở mọi chương trình khác. Ô gõ ẩn đi,
/// chữ do PDFium vẽ thẳng lên trang; xem phần ở TextEditOverlay.Live.cs.
/// </summary>
internal sealed partial class TextEditOverlay
{
    private const double TopRoom = 16;

    private readonly PdfPagesView _viewer;
    private readonly EditorPageViewModel _viewModel;
    private readonly Border _hover = new() { InputTransparent = true, StrokeThickness = 1, Opacity = 0.7, ZIndex = 10, BackgroundColor = Colors.Transparent };
    private readonly Border _cover = new() { InputTransparent = true, StrokeThickness = 1, ZIndex = 10, BackgroundColor = Colors.White };
    private BareEntry _entry = new();
    private TypingHistory _history = new(string.Empty);
    private IDispatcherTimer? _settle;
    private long _composedAt;
    private bool _composing; // bộ gõ đang ghép một từ
    private readonly Border _box;
    private (int Page, PdfRect Area)? _hovered;
    private PagePoint? _pointer;

    public TextEditOverlay(PdfPagesView viewer, EditorPageViewModel viewModel)
    {
        _viewer = viewer;
        _viewModel = viewModel;
        _hover.SetTokenBrush(Border.StrokeProperty, ShadToken.Primary);
        _cover.SetTokenBrush(Border.StrokeProperty, ShadToken.Primary);
        _box = new Border { StrokeThickness = 1, Padding = 0, ZIndex = 11 };
        _box.SetTokenBrush(Border.StrokeProperty, ShadToken.Primary);
        _viewer.PageHovered += (_, at) => HoverAsync(at).FireAndForget();
        _viewer.PagePressed += (_, at) => PressAsync(at).FireAndForget();
        _viewer.Arranged += (_, _) => PlaceAll();
        HookLive();
        _viewModel.PropertyChanged += OnViewModelChanged;
        _viewModel.SnippetInserted += (_, text) =>
        {
            var (now, at) = (_entry.Text ?? string.Empty, Math.Clamp(_entry.CursorPosition, 0, _entry.Text?.Length ?? 0));
            var rest = Math.Clamp(at + _entry.SelectionLength, at, now.Length);
            _entry.Text = now[..at] + text + now[rest..];
            _entry.Focus();
            _entry.CursorPosition = at + text.Length;
        };
    }

    private double Scale => _viewer.PixelsPerPoint;

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(EditorPageViewModel.Editing):
                Hover(null);
                CloseLive();
                if (_viewModel.Editing is { } editing)
                {
                    Open(editing);
                }
                else
                {
                    _viewer.RemoveOverlay(_box);
                    _viewer.RemoveOverlay(_cover);
                }

                break;

            case nameof(EditorPageViewModel.TextStyle) when _viewModel.Editing is { } current:
                ApplyStyle();
                PlaceBox(current);
                break;

            case nameof(EditorPageViewModel.Tool) or nameof(EditorPageViewModel.ContentVersion) or nameof(EditorPageViewModel.Document):
                Hover(null);
                break;
        }
    }

    private async Task HoverAsync(PagePoint? at)
    {
        _pointer = at;
        if (at is not { } point || _viewModel.Tool != EditorTool.EditText || _viewModel.IsBusy)
        {
            Hover(null);
            return;
        }

        var lines = await _viewModel.FindParagraphAsync(point.Page, point.X, point.Y);
        if (_pointer == at) // chuột chưa đi chỗ khác trong lúc đọc
        {
            var own = _viewModel.Editing is { } editing && editing.Page == point.Page && editing.Draft.Place.Lines.Any(l => lines.Any(o => o.Id == l.Id));
            Hover(lines.Count == 0 || own ? null : (point.Page, lines.Select(l => new PdfRect(l.X, l.Y, l.Width, l.Height)).Aggregate((a, b) => a.Union(b))));
        }
    }

    private void Hover((int Page, PdfRect Area)? target)
    {
        if (_hovered == target)
        {
            return;
        }

        _hovered = target;
        PlaceAll();
        if (target is null)
        {
            _viewer.RemoveOverlay(_hover);
        }
    }

    private async Task PressAsync(PagePoint? at)
    {
        if (_viewModel.IsBusy || (at is { } inside && PressLine(inside)))
        {
            return;
        }

        var wasEditing = _viewModel.Editing is not null;
        if (!await _viewModel.CommitTextAsync() || at is not { } point)
        {
            return;
        }

        // Bấm ra ngoài khi đang thêm chữ chỉ là để chấp nhận, không mở ô mới.
        if (_viewModel.Tool == EditorTool.EditText || (_viewModel.Tool == EditorTool.AddText && !wasEditing))
        {
            await _viewModel.BeginTextAsync(point.Page, point.X, point.Y);
        }
    }

    private void Open(TextEditSession editing)
    {
        // Mỗi lần gõ một ô mới: TextBox bỏ qua thay đổi font, màu nhận được khi đang nằm ngoài cây giao diện.
        var entry = new BareEntry { FontAutoScalingEnabled = false, IsSpellCheckEnabled = false, IsTextPredictionEnabled = false, Text = editing.Draft.Text };
        entry.TextChanged += (_, e) =>
        {
            if (ReferenceEquals(_viewModel.Editing, editing))
            {
                _menu?.Close(); // gõ tiếp thì thanh định dạng tự ẩn, như Word
                editing.Draft.Type(e.NewTextValue ?? string.Empty);
                RememberLater(entry);
                PlaceBox(editing);
                RefreshAsync().FireAndForget();
            }
        };
        entry.Completed += (_, _) => _viewModel.CommitTextAsync().FireAndForget();
        entry.HandlerChanged += (_, _) => StyleNative();
        entry.Loaded += (_, _) =>
        {
            StyleNative();
            entry.Focus();
            entry.CursorPosition = editing.Line is { } line && line.Width > line.Height ? CaretAt(editing.ClickX - line.X) : editing.Draft.Text.Length;
            StandAtClick();
            if (editing.Original is not null)
            {
                Select(0, editing.Draft.Text.Length); // như đang bôi đen trong Word: gõ là thay, chọn phông là đổi cả phần đó
            }
        };
        _history = new TypingHistory(editing.Draft.Text, editing.Draft.Look);
        _composing = false;
        _entry = entry;
        _box.Content = entry;
        ApplyStyle();
        PlaceBox(editing);
        if (editing.Draft.Place.Lines.Count <= 1)
        {
            _viewer.KeepVisible(_box, TopRoom); // cả đoạn thì con trỏ tự cuộn tới
        }

        OpenLive(editing);
    }

    private void PlaceAll()
    {
        if (_hovered is var (page, area))
        {
            _viewer.PlaceOverlay(_hover, page, new Rect(area.X * Scale - 3, area.Y * Scale - 1, area.Width * Scale + 6, area.Height * Scale + 2));
        }

        if (_viewModel.Editing is { } editing)
        {
            ApplyStyle();
            PlaceBox(editing);
            PlaceLive();
            RefreshAsync().FireAndForget(); // phóng to thì vẽ lại cho nét
        }
    }

    // Chữ sáng (đầu bảng nền đậm) cần nền tối mới nhìn thấy khi gõ.
    private void ApplyStyle()
    {
        var style = _viewModel.TextStyle;
        var color = Color.FromRgb(style.Color >> 16 & 255, style.Color >> 8 & 255, style.Color & 255);
        _entry.TextColor = color;
        // Thêm chữ vào chỗ trống thì gõ thẳng lên trang, không khung không nền.
        var bare = _viewModel.Editing is { Draft: { IsNew: true, Place.Cover: null } };
        if (bare)
        {
            _box.SetTransparentBrush(Border.StrokeProperty);
        }
        else
        {
            _box.SetTokenBrush(Border.StrokeProperty, ShadToken.Primary);
        }

        _box.BackgroundColor = bare ? Colors.Transparent : color.GetLuminosity() > 0.75 ? Color.FromRgb(51, 65, 85) : Colors.White;
        _caret.Color = color;
        StyleNative();
    }

#if WINDOWS
    private readonly Microsoft.UI.Xaml.Media.SolidColorBrush _fill = new();
    private Microsoft.UI.Xaml.Controls.TextBox? _hooked;

    // Bộ gõ tiếng Việt đổi chữ nhiều lần trong một từ (duong → dường): chờ gõ xong từ mới ghi thành một bước.
    private void RememberLater(BareEntry entry)
    {
        if (_settle is null)
        {
            _settle = entry.Dispatcher.CreateTimer();
            _settle.Interval = TimeSpan.FromMilliseconds(80);
            _settle.IsRepeating = false;
            _settle.Tick += (_, _) =>
            {
                if (!_composing)
                {
                    Remember(_entry.Text ?? string.Empty);
                }
            };
        }

        _settle.Stop();
        _settle.Start();
    }

    private void Remember(string text)
    {
        if (_viewModel.Editing is { } editing)
        {
            editing.Draft.Type(text); // MAUI có thể báo chữ mới trễ hơn ô gõ
            _history.Change(text, Environment.TickCount64, editing.Draft.Look);
        }
    }

    private static PdfAlign? AlignOf(global::Windows.System.VirtualKey key) => key switch
    {
        global::Windows.System.VirtualKey.L => PdfAlign.Left,
        global::Windows.System.VirtualKey.E => PdfAlign.Center,
        global::Windows.System.VirtualKey.R => PdfAlign.Right,
        global::Windows.System.VirtualKey.J => PdfAlign.Justify,
        _ => null,
    };

    private static bool IsDown(global::Windows.System.VirtualKey key) =>
        Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(global::Windows.UI.Core.CoreVirtualKeyStates.Down);

    private async Task RestoreAsync(Microsoft.UI.Xaml.Controls.TextBox box, bool redo)
    {
        // Bấm Ctrl làm bộ gõ chốt từ đang ghép, và nó còn sửa ô chữ thêm chốc lát. Chờ xong rồi mới đặt lại chữ.
        for (var i = 0; i < 10 && (_composing || Environment.TickCount64 - _composedAt < 100); i++)
        {
            await Task.Delay(30);
        }

        if (!ReferenceEquals(_entry.Handler?.PlatformView, box) || _viewModel.Editing is not { } editing)
        {
            return;
        }

        Remember(box.Text);
        if ((redo ? _history.Redo() : _history.Undo()) is var (text, caret))
        {
            editing.Draft.Restore(text, _history.Look!);
            box.Text = text;
            box.SelectionStart = caret;
            RefreshAsync().FireAndForget();
        }
        else if (!redo)
        {
            _viewModel.CancelText(); // đã về như lúc mới mở ô: đóng ô, bấm tiếp thì hoàn tác trên trang
        }
    }

    private void StyleNative()
    {
        if (_entry.Handler?.PlatformView is not Microsoft.UI.Xaml.Controls.TextBox box)
        {
            return;
        }

        if (!ReferenceEquals(_hooked, box)) // không dùng Tag để đánh dấu: MAUI đã dùng nó
        {
            _hooked = box;
            box.SelectionChanged += (_, _) => PlaceCaret();
            box.ContextFlyout = null; // thay menu có sẵn của Windows bằng thanh định dạng
            box.SelectionFlyout = null;
            box.ContextRequested += (_, e) =>
            {
                if (_viewer.Handler?.PlatformView is Microsoft.UI.Xaml.UIElement viewer)
                {
                    e.Handled = true;
                    var at = e.TryGetPosition(viewer, out var pointer) ? pointer
                        : box.TransformToVisual(viewer).TransformPoint(new global::Windows.Foundation.Point(0, box.ActualHeight)); // mở bằng phím
                    ShowMenu(new Point(at.X, at.Y));
                }
            };
            box.TextCompositionStarted += (_, _) => _composing = true;
            box.TextCompositionEnded += (_, _) =>
            {
                _composing = false;
                _composedAt = Environment.TickCount64;
                RememberLater(_entry);
            };
            box.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == global::Windows.System.VirtualKey.Space)
                {
                    Remember(box.Text); // gõ nhanh vẫn lùi được từng từ
                }

                if (e.Key == global::Windows.System.VirtualKey.Escape)
                {
                    e.Handled = true;
                    _viewModel.Escape();
                }
                else if (e.Key is global::Windows.System.VirtualKey.Up or global::Windows.System.VirtualKey.Down or global::Windows.System.VirtualKey.Home or global::Windows.System.VirtualKey.End
                    && !IsDown(global::Windows.System.VirtualKey.Control))
                {
                    e.Handled = MoveByKey(
                        back: e.Key is global::Windows.System.VirtualKey.Up or global::Windows.System.VirtualKey.Home,
                        edge: e.Key is global::Windows.System.VirtualKey.Home or global::Windows.System.VirtualKey.End,
                        shift: IsDown(global::Windows.System.VirtualKey.Shift));
                }
                else if (IsDown(global::Windows.System.VirtualKey.Control) && !IsDown(global::Windows.System.VirtualKey.Menu) && !IsDown(global::Windows.System.VirtualKey.Shift) && AlignOf(e.Key) is { } align)
                {
                    e.Handled = true;
                    Remember(box.Text);
                    _viewModel.AlignTextCommand.Execute(align);
                }
                else if (IsDown(global::Windows.System.VirtualKey.Control) && !IsDown(global::Windows.System.VirtualKey.Menu) && e.Key is global::Windows.System.VirtualKey.Z or global::Windows.System.VirtualKey.Y)
                {
                    e.Handled = true;
                    RestoreAsync(box, redo: e.Key == global::Windows.System.VirtualKey.Y || IsDown(global::Windows.System.VirtualKey.Shift)).FireAndForget();
                }
            };
        }

        // Dùng một cọ cho mọi trạng thái, đổi màu cọ là đổi nền ngay cả khi ô đang nhận con trỏ.
        var (red, green, blue) = _box.BackgroundColor is { } back ? ((byte)(back.Red * 255), (byte)(back.Green * 255), (byte)(back.Blue * 255)) : ((byte)255, (byte)255, (byte)255);
        _fill.Color = global::Windows.UI.Color.FromArgb((byte)((_box.BackgroundColor?.Alpha ?? 1) * 255), red, green, blue);
        box.Background = _fill;
        foreach (var state in new[] { "", "PointerOver", "Focused", "Disabled" })
        {
            box.Resources["TextControlBackground" + state] = _fill;
        }

        box.MinHeight = 0;
        box.MinWidth = 0;
        box.Padding = new Microsoft.UI.Xaml.Thickness(0);
        box.BorderThickness = new Microsoft.UI.Xaml.Thickness(0);
        box.VerticalContentAlignment = Microsoft.UI.Xaml.VerticalAlignment.Top;
        // Gán font thẳng cho TextBox: font của Windows, MAUI chỉ tìm trong font của app.
        var style = _viewModel.TextStyle;
        box.FontFamily = new Microsoft.UI.Xaml.Media.FontFamily(style.Family);
        box.FontSize = Math.Max(1, style.Size * Scale);
        box.FontWeight = style.Bold ? Microsoft.UI.Text.FontWeights.Bold : Microsoft.UI.Text.FontWeights.Normal;
        box.FontStyle = style.Italic ? global::Windows.UI.Text.FontStyle.Italic : global::Windows.UI.Text.FontStyle.Normal;
    }

    private (double Width, double Height, double Baseline) Measure(string text)
    {
        var style = _viewModel.TextStyle;
        var block = new Microsoft.UI.Xaml.Controls.TextBlock
        {
            Text = text.Replace(' ', '\u00A0'), // dấu cách cuối dòng cũng phải tính
            IsTextScaleFactorEnabled = false,
            FontFamily = new Microsoft.UI.Xaml.Media.FontFamily(style.Family),
            FontSize = Math.Max(1, style.Size * Scale),
            FontWeight = style.Bold ? Microsoft.UI.Text.FontWeights.Bold : Microsoft.UI.Text.FontWeights.Normal,
            FontStyle = style.Italic ? global::Windows.UI.Text.FontStyle.Italic : global::Windows.UI.Text.FontStyle.Normal,
        };
        block.Measure(new global::Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        return (block.DesiredSize.Width, block.DesiredSize.Height, block.BaselineOffset);
    }
#else
    private static void StyleNative()
    {
    }

    private (double Width, double Height, double Baseline) Measure(string text)
    {
        var size = _viewModel.TextStyle.Size * Scale;
        return (text.Length * size / 2, size * 1.3, size);
    }
#endif

    private void PlaceBox(TextEditSession editing)
    {
        var (text, place) = (editing.Draft.Text, editing.Draft.Place);
        if (place.Cover is { } area)
        {
            _viewer.PlaceOverlay(_cover, editing.Page, new Rect(area.X * Scale, area.Y * Scale, area.Width * Scale, area.Height * Scale));
        }

        var (width, height, baseline) = Measure(text.Length == 0 ? " " : text);
        var least = Math.Max(60, editing.Line is { } line && line.Width > line.Height ? line.Width * Scale : 0);
        var x = place.X * Scale - 1;
        // Chữ dài hơn chỗ còn lại thì ô gõ tự cuộn bên trong, không tràn khỏi trang hay cửa sổ.
        var room = Math.Max(80, _viewer.RoomRightOf(editing.Page, x));
        _viewer.PlaceOverlay(_box, editing.Page, new Rect(x, place.Baseline * Scale - baseline - 1, Math.Min(Math.Max(width, least) + 14, room), height + 2));
    }

    /// <summary>Con trỏ đứng ở chỗ vừa bấm.</summary>
    private int CaretAt(double points)
    {
        var text = _entry.Text ?? string.Empty;
        var (low, high) = (0, text.Length);
        while (low < high)
        {
            var middle = (low + high) / 2;
            if ((Measure(text[..middle]).Width + Measure(text[..(middle + 1)]).Width) / 2 < points * Scale)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low;
    }
}
