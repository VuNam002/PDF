using PdfTricc.UI.Themes;

namespace PdfTricc.UI.Controls;

/// <summary>
/// Hộp Tìm kiếm (Ctrl+F) kiểu Excel cho <see cref="ExcelGrid"/>: một ô "Tìm gì",
/// "Tìm tiếp" / "Trước" nhảy tới ô kế tiếp (có vòng lại), "Tìm tất cả" liệt kê mọi ô để bấm nhảy tới.
/// Tìm rộng nhất: không phân biệt hoa/thường và dấu tiếng Việt, chữ nằm ở đâu trong ô cũng khớp, không có tuỳ chọn nào cần chọn.
/// Enter = Tìm tiếp, F3 / Shift+F3 = tiếp / trước, Esc = đóng.
/// </summary>
public static class ExcelFinder
{
    private const int MaxListed = 300;

    private static OverlayHandle? _handle;
    private static ExcelGrid? _grid;
    private static Input? _input;
    private static Label? _status;
    private static VerticalStackLayout? _list;
    private static ScrollView? _listScroll;
    private static List<GridFindHit>? _hits;
    private static string _lastText = string.Empty;

    public static bool IsOpen => _handle is { IsOpen: true };

    /// <summary>Mở hộp tìm cho bảng; đang mở thì chỉ đưa con trỏ về ô nhập và bôi đen chữ cũ (như Excel).</summary>
    public static bool Open(ExcelGrid grid)
    {
        if (!grid.HasData)
        {
            return false;
        }

        if (IsOpen && ReferenceEquals(_grid, grid))
        {
            FocusInput();
            return true;
        }

        Close();
        _grid = grid;
        grid.SheetChanged += OnSheetChanged;
        _hits = null;

        _input = new Input { Placeholder = "Tìm kiếm…", Text = _lastText, FontSize = 13, HeightRequest = 34, MinimumHeightRequest = 34 };
        _input.Completed += (_, _) => Next(false);
        _input.TextChanged += (_, _) =>
        {
            _hits = null;
            SetStatus(string.Empty, false);
        };

        _status = Shad.Text(string.Empty, 12, false, ShadToken.MutedForeground);
        _status.LineBreakMode = LineBreakMode.TailTruncation;

        var close = new ShadButton
        {
            Text = LucideIcons.X,
            FontFamily = ShadTheme.FontIcon,
            Variant = ButtonVariant.Ghost,
            Size = ButtonSize.Sm,
            WidthRequest = 30,
            HeightRequest = 30,
            MinimumHeightRequest = 30,
            Padding = new Thickness(0),
        };
        close.Clicked += (_, _) => Close();

        var title = new Grid { ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) } };
        title.Add(Shad.Text("Tìm kiếm ", 14, true), 0);
        title.Add(close, 1);

        var buttons = new HorizontalStackLayout { Spacing = 8 };
        var all = IconButton(LucideIcons.List, ButtonVariant.Outline, "Tìm tất cả");
        var prev = IconButton(LucideIcons.ChevronLeft, ButtonVariant.Outline, "Tìm lùi lại (Shift+F3)");
        var next = IconButton(LucideIcons.ChevronRight, ButtonVariant.Default, "Tìm tiếp (Enter hoặc F3)");
        all.Clicked += (_, _) => ShowAll();
        prev.Clicked += (_, _) => Next(true);
        next.Clicked += (_, _) => Next(false);
        buttons.Children.Add(all);
        buttons.Children.Add(prev);
        buttons.Children.Add(next);

        _list = new VerticalStackLayout { Spacing = 0 };
        _listScroll = new ScrollView { Content = _list, HeightRequest = 190, IsVisible = false };

        var body = new VerticalStackLayout { Spacing = 10 };
        body.Children.Add(title);
        body.Children.Add(_input);
        body.Children.Add(buttons);
        body.Children.Add(_status);
        body.Children.Add(_listScroll);

        var panel = Shad.Surface(body, ShadToken.Popover, 8, new Thickness(14, 10, 14, 12));
        panel.WidthRequest = 360;
        panel.Margin = new Thickness(0, 96, 24, 0);

        _handle = ShadOverlay.Show(panel, new OverlayOptions { Placement = OverlayPlacement.TopRight, BlockInput = false });
        if (_handle is null)
        {
            Cleanup();
            return false;
        }

        _handle.Closed += (_, _) => Cleanup();
        FocusInput();
        return true;
    }

    private static ShadButton IconButton(string glyph, ButtonVariant variant, string tooltip)
    {
        var button = new ShadButton
        {
            Text = glyph,
            FontFamily = ShadTheme.FontIcon,
            FontSize = 16,
            Variant = variant,
            Size = ButtonSize.Sm,
            WidthRequest = 40,
            HeightRequest = 32,
            MinimumHeightRequest = 32,
            Padding = new Thickness(0),
        };
        ToolTipProperties.SetText(button, tooltip);
        return button;
    }

    public static void Close() => _handle?.Close();

    /// <summary>F3 / Shift+F3 và nút Tìm tiếp / Trước: nhảy tới ô khớp kế tiếp hoặc trước đó, vòng lại ở hai đầu.</summary>
    public static void Next(bool backward)
    {
        var grid = _grid;
        var text = _input?.Text ?? string.Empty;
        if (grid is null || text.Length == 0)
        {
            return;
        }

        _lastText = text;
        var hits = EnsureHits();
        if (hits.Count == 0)
        {
            SetStatus("Không tìm thấy dữ liệu cần tìm.", true);
            return;
        }

        var index = PickIndex(hits, grid.ActiveCell, backward);
        var hit = hits[index];
        grid.GoTo(hit.Row, hit.Col);
        SetStatus($"{index + 1} / {hits.Count} ô · {hit.Address}", false);
    }

    private static List<GridFindHit> EnsureHits()
    {
        if (_hits is not null)
        {
            return _hits;
        }

        _hits = _grid!.Find(_input!.Text ?? string.Empty);
        return _hits;
    }

    private static int PickIndex(List<GridFindHit> hits, (int Row, int Col)? active, bool backward)
    {
        if (active is not { } a)
        {
            return backward ? hits.Count - 1 : 0;
        }

        if (!backward)
        {
            for (var i = 0; i < hits.Count; i++)
            {
                if (hits[i].Row > a.Row || (hits[i].Row == a.Row && hits[i].Col > a.Col))
                {
                    return i;
                }
            }

            return 0;
        }

        for (var i = hits.Count - 1; i >= 0; i--)
        {
            if (hits[i].Row < a.Row || (hits[i].Row == a.Row && hits[i].Col < a.Col))
            {
                return i;
            }
        }

        return hits.Count - 1;
    }

    private static void ShowAll()
    {
        var grid = _grid;
        var text = _input?.Text ?? string.Empty;
        if (grid is null || _list is null || _listScroll is null)
        {
            return;
        }

        // Bấm lần nữa khi danh sách đang mở thì thu gọn về như lúc đầu.
        if (_listScroll.IsVisible)
        {
            HideList();
            return;
        }

        if (text.Length == 0)
        {
            return;
        }

        _lastText = text;
        var hits = EnsureHits();
        _list.Children.Clear();
        if (hits.Count == 0)
        {
            _listScroll.IsVisible = false;
            SetStatus("Không tìm thấy dữ liệu cần tìm.", true);
            return;
        }

        var header = new Grid { ColumnDefinitions = { new ColumnDefinition(110), new ColumnDefinition(GridLength.Star) }, Padding = new Thickness(6, 4) };
        header.Add(Shad.Text("Ô", 12, true, ShadToken.MutedForeground), 0);
        header.Add(Shad.Text("Giá trị", 12, true, ShadToken.MutedForeground), 1);
        OnDoubleTap(header, HideList);
        _list.Children.Add(header);

        foreach (var hit in hits.Take(MaxListed))
        {
            var row = new Grid { ColumnDefinitions = { new ColumnDefinition(110), new ColumnDefinition(GridLength.Star) }, Padding = new Thickness(6, 5), BackgroundColor = Colors.Transparent };
            var address = Shad.Text(hit.Address, 12);
            address.LineBreakMode = LineBreakMode.TailTruncation;
            var value = Shad.Text(hit.Text, 12);
            value.LineBreakMode = LineBreakMode.TailTruncation;
            row.Add(address, 0);
            row.Add(value, 1);
            Shad.OnHover(row, over =>
            {
                if (over)
                {
                    row.SetToken(VisualElement.BackgroundColorProperty, ShadToken.Accent);
                }
                else
                {
                    row.BackgroundColor = Colors.Transparent;
                }
            });
            var captured = hit;
            Shad.OnTap(row, () =>
            {
                grid.GoTo(captured.Row, captured.Col);
                SetStatus($"{hits.IndexOf(captured) + 1} / {hits.Count} ô · {captured.Address}", false);
            });
            OnDoubleTap(row, HideList);
            _list.Children.Add(row);
        }

        _listScroll.IsVisible = true;
        SetStatus(hits.Count > MaxListed ? $"Tìm thấy {hits.Count:N0} ô (liệt kê {MaxListed} ô đầu)." : $"Tìm thấy {hits.Count:N0} ô.", false);
    }

    /// <summary>Thu danh sách kết quả lại, hộp Tìm nhỏ về như lúc mới mở (nút danh sách bấm lần nữa, hoặc bấm đúp vào danh sách).</summary>
    private static void HideList()
    {
        _list?.Children.Clear();
        if (_listScroll is not null)
        {
            _listScroll.IsVisible = false;
        }
    }

    private static void OnDoubleTap(View view, Action action)
    {
        var tap = new TapGestureRecognizer { NumberOfTapsRequired = 2 };
        tap.Tapped += (_, _) => action();
        view.GestureRecognizers.Add(tap);
    }

    private static void OnSheetChanged(object? sender, EventArgs e)
    {
        // Đổi tab hoặc tính lại: danh sách cũ không còn đúng; xoá danh sách đang liệt kê.
        _hits = null;
        _list?.Children.Clear();
        if (_listScroll is not null)
        {
            _listScroll.IsVisible = false;
        }

        SetStatus(string.Empty, false);
    }

    private static void SetStatus(string text, bool warning)
    {
        if (_status is null)
        {
            return;
        }

        _status.Text = text;
        _status.SetToken(Label.TextColorProperty, warning ? ShadToken.Destructive : ShadToken.MutedForeground);
    }

    private static void FocusInput()
    {
        var input = _input;
        if (input is null)
        {
            return;
        }

        // Chờ một nhịp để ô đã được dựng xong trên màn hình rồi mới focus.
        input.Dispatcher.Dispatch(() =>
        {
            input.Focus();
            input.CursorPosition = 0;
            input.SelectionLength = input.Text?.Length ?? 0;
        });
    }

    private static void Cleanup()
    {
        if (_grid is not null)
        {
            _grid.SheetChanged -= OnSheetChanged;
        }

        _grid = null;
        _handle = null;
        _input = null;
        _status = null;
        _list = null;
        _listScroll = null;
        _hits = null;
    }
}
