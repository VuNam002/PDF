using Microsoft.Maui.Controls.Shapes;
using PdfTricc.UI.Controls;
using PdfTricc.UI.Themes;

namespace PdfTricc.Features.Editor.Views;

/// <summary>
/// Màn xếp trang, phủ lên vùng xem: lưới mọi trang của file và khung lệnh bên phải để ghép thêm file hoặc tách ra.
/// Hai việc cùng một cách làm: bấm vào khe giữa hai trang để chọn chỗ chèn, hoặc chỗ cắt.
/// </summary>
internal sealed class OrganizeView : ContentView
{
    private const int MostRows = 60; // danh sách phần tách ra dài hơn thì chỉ ghi còn bao nhiêu
    private const double MarkWidth = 26;

    // Mỗi phần tách ra một màu, lặp lại khi hết màu.
    private static readonly Color[] PartColors =
        [Color.FromArgb("#0265DC"), Color.FromArgb("#C2410C"), Color.FromArgb("#15803D"), Color.FromArgb("#7E22CE"), Color.FromArgb("#BE185D"), Color.FromArgb("#0F766E")];

    private readonly EditorPageViewModel _viewModel;
    private readonly PdfPagesView _pages;
    private readonly Label _count = new() { FontSize = 14, FontFamily = ShadTheme.FontSemibold, VerticalOptions = LayoutOptions.Center };
    private readonly HorizontalStackLayout _pageTools = new() { Spacing = 2 };
    private readonly Image _titleIcon = new() { WidthRequest = 22, HeightRequest = 22, VerticalOptions = LayoutOptions.Center };
    private readonly Label _title = new() { FontSize = 15, FontFamily = ShadTheme.FontSemibold, VerticalOptions = LayoutOptions.Center };
    private readonly View _mergePanel;
    private readonly View _splitPanel;
    private readonly Label _place = new() { FontSize = 13, FontFamily = ShadTheme.FontSemibold, VerticalOptions = LayoutOptions.Center };
    private readonly RibbonButton _toEnd;
    private readonly ShadButton _add;
    private readonly Label _locked = Muted("File này đang ở chế độ chỉ xem nên chưa ghép thêm được. Vẫn tách được.");
    private readonly ShadButton _save;
    private readonly Input _every = new() { WidthRequest = 52, Keyboard = Keyboard.Numeric, HorizontalTextAlignment = TextAlignment.Center, Placeholder = "–" };
    private readonly ShadButton _fewer;
    private readonly ShadButton _more;
    private readonly RibbonButton _clear;
    private readonly ShadButton _split;
    private readonly VerticalStackLayout _parts = new() { Spacing = 6 };
    private readonly Label _oneFileText = Muted(string.Empty);
    private readonly View _oneFile;
    private bool _syncing;
    private readonly Dictionary<int, View> _marks = [];
    private readonly Dictionary<int, View> _tags = [];
    private readonly View _insertMark = Mark(LucideIcons.Plus, PartColors[0]);
    private readonly View _hoverMark;
    private readonly Label _hoverIcon;

    public OrganizeView(EditorPageViewModel viewModel)
    {
        _viewModel = viewModel;
        BindingContext = viewModel;
        _hoverMark = Mark(LucideIcons.Plus, Color.FromArgb("#8A8A8A"), out _hoverIcon);
        _pages = new PdfPagesView { IsThumbnails = true, ThumbnailWidth = 132, CellWidth = 190 };
        _pages.SetBinding(PdfPagesView.CanReorderProperty, new Binding(nameof(EditorPageViewModel.CanEdit)));
        _pages.SetBinding(PdfPagesView.SelectedPagesProperty, new Binding(nameof(EditorPageViewModel.SelectedPages), BindingMode.TwoWay));
        _pages.SetBinding(PdfPagesView.ContentVersionProperty, new Binding(nameof(EditorPageViewModel.ContentVersion)));
        _pages.SetBinding(PdfPagesView.CurrentPageProperty, new Binding(nameof(EditorPageViewModel.CurrentPage), BindingMode.TwoWay));
        _pages.MovePages = viewModel.MovePagesAsync;
        _pages.GapPressed += (_, position) => PressGap(position);
        _pages.GapHovered += (_, position) => HoverGap(position);
        _pages.Arranged += (_, _) => PlaceMarks();
        _pages.VisiblePagesChanged += (_, _) => PlaceMarks();

        _toEnd = Tool(LucideIcons.ArrowRightToLine, "Chèn vào cuối file", () => viewModel.InsertAt = null);
        _add = WithIcon(new ShadButton { Text = "Chọn file", Command = viewModel.MergeCommand, HorizontalOptions = LayoutOptions.Center }, LucideIcons.Plus);
        _save = WithIcon(new ShadButton { Text = "Lưu file", Command = viewModel.SaveCommand }, LucideIcons.Save);
        _fewer = Step(LucideIcons.Minus, "Bớt trang mỗi file", () => viewModel.CutEvery((viewModel.EvenCut ?? 1) - 1));
        _more = Step(LucideIcons.Plus, "Thêm trang mỗi file", () => viewModel.CutEvery((viewModel.EvenCut ?? 0) + 1));
        _clear = Tool(LucideIcons.Eraser, "Bỏ hết chỗ cắt", () => viewModel.CutEvery(0));
        _split = WithIcon(new ShadButton { HeightRequest = 44, CornerRadius = 22, Command = viewModel.SplitCommand }, LucideIcons.Scissors);
        ToolTipProperties.SetText(_split, "Lưu mỗi phần thành một file riêng. File đang mở được giữ nguyên.");
        _oneFile = BuildEmpty();
        _mergePanel = BuildMerge();
        _splitPanel = BuildSplit();
        Content = Build();

        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(EditorPageViewModel.Organize) or nameof(EditorPageViewModel.Document))
            {
                Show();
            }
            else if (IsOpen && e.PropertyName is nameof(EditorPageViewModel.Cuts) or nameof(EditorPageViewModel.InsertAt) or nameof(EditorPageViewModel.ContentVersion)
                or nameof(EditorPageViewModel.SelectedPages) or nameof(EditorPageViewModel.CanEdit) or nameof(EditorPageViewModel.IsBusy) or nameof(EditorPageViewModel.HasUnsavedChanges))
            {
                Refresh(parts: e.PropertyName is nameof(EditorPageViewModel.Cuts) or nameof(EditorPageViewModel.ContentVersion));
            }
        };
        Show();
    }

    private bool IsOpen => _viewModel.IsMerging || _viewModel.IsSplitting;

    // ---- Dựng màn ----

    private Grid Build()
    {
        foreach (var (icon, tip, command) in new (string, string, System.Windows.Input.ICommand)[]
        {
            (LucideIcons.RotateCcw, "Xoay trái các trang đang chọn", _viewModel.RotateLeftCommand),
            (LucideIcons.RotateCw, "Xoay phải các trang đang chọn", _viewModel.RotateRightCommand),
            (LucideIcons.CopyPlus, "Nhân đôi các trang đang chọn", _viewModel.DuplicatePagesCommand),
            (LucideIcons.Trash2, "Xoá các trang đang chọn (Delete)", _viewModel.DeletePagesCommand),
        })
        {
            var button = new RibbonButton { Icon = icon, IconSize = 17, WidthRequest = 34, HeightRequest = 32, Padding = 0, Command = command };
            ToolTipProperties.SetText(button, tip);
            SemanticProperties.SetDescription(button, tip);
            _pageTools.Children.Add(button);
        }

        var top = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 14, Padding = new Thickness(24, 10, 16, 6), HeightRequest = 50 };
        top.Add(_count, 0);
        top.Add(_pageTools, 1);
        var left = new Grid { RowDefinitions = [new(GridLength.Auto), new(GridLength.Star)] };
        left.Add(top, 0, 0);
        left.Add(_pages, 0, 1);

        var close = new RibbonButton { Icon = LucideIcons.X, IconSize = 17, WidthRequest = 32, HeightRequest = 32, Padding = 0 };
        ToolTipProperties.SetText(close, "Quay lại trang đang xem (Esc)");
        close.Clicked += (_, _) => Close();
        var head = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)], Padding = new Thickness(20, 14, 12, 14) };
        head.Add(new HorizontalStackLayout { Spacing = 10, Children = { _titleIcon, _title } }, 0);
        head.Add(close, 1);
        var side = new Grid { WidthRequest = 300, RowDefinitions = [new(GridLength.Auto), new(GridLength.Star)] };
        side.SetToken(BackgroundColorProperty, ShadToken.Card);
        side.Add(head, 0, 0);
        side.Add(_mergePanel, 0, 1);
        side.Add(_splitPanel, 0, 1);
        var line = new BoxView { WidthRequest = ShadTheme.Hairline, HorizontalOptions = LayoutOptions.Start, InputTransparent = true };
        line.SetToken(BoxView.ColorProperty, ShadToken.Border);
        side.Add(line, 0, 0);
        Grid.SetRowSpan(line, 2);

        var grid = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)] };
        grid.SetAppThemeColor(BackgroundColorProperty, ShadcnColors.Secondary, ShadcnColors.DarkMuted); // cùng nền với vùng xem
        grid.Add(left, 0);
        grid.Add(side, 1);
        return grid;
    }

    private Grid BuildMerge()
    {
        var where = new Grid { ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 10 };
        where.Add(Glyph(LucideIcons.BetweenVerticalStart, 18, ShadToken.Primary), 0);
        where.Add(_place, 1);
        where.Add(_toEnd, 2);

        var hint = Muted("hoặc thả file PDF vào đây");
        hint.HorizontalTextAlignment = TextAlignment.Center;
        var drop = new Border
        {
            Padding = new Thickness(16, 28),
            StrokeThickness = 1.5,
            StrokeDashArray = [4, 3],
            StrokeShape = new RoundRectangle { CornerRadius = 12 },
            Content = new VerticalStackLayout { Spacing = 14, Children = { Glyph(LucideIcons.FilePlus2, 38, ShadToken.Primary), _add, hint, _locked } },
        };
        drop.SetTokenBrush(Border.StrokeProperty, ShadToken.Input);
        var body = new VerticalStackLayout { Spacing = 12, Padding = new Thickness(20, 0), Children = { Box(where), drop } };
        var done = WithIcon(new ShadButton { Text = "Xong", Variant = ButtonVariant.Outline }, LucideIcons.Check);
        done.Clicked += (_, _) => Close();
        var foot = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Star)], ColumnSpacing = 8 };
        foot.Add(done, 0);
        foot.Add(_save, 1);
        return WithFoot(body, foot);
    }

    private Grid BuildSplit()
    {
        SemanticProperties.SetDescription(_every, "Số trang mỗi file");
        _every.TextChanged += (_, _) =>
        {
            if (!_syncing && int.TryParse(_every.Text, out var pages) && pages > 0)
            {
                _syncing = true; // đang gõ thì đừng viết đè lên ô
                _viewModel.CutEvery(pages);
                _syncing = false;
            }
        };
        var unit = Muted("trang / file");
        unit.VerticalOptions = LayoutOptions.Center;
        var every = new Grid { ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 4, HeightRequest = 36 };
        every.Add(_fewer, 0);
        every.Add(_every, 1);
        every.Add(_more, 2);
        every.Add(unit, 3);
        every.Add(_clear, 4);
        var body = new Grid { RowDefinitions = [new(GridLength.Auto), new(GridLength.Star)], RowSpacing = 14, Padding = new Thickness(20, 0) };
        body.Add(Box(every), 0, 0);
        body.Add(new ScrollView { Content = _parts }, 0, 1);
        body.Add(_oneFile, 0, 1);
        return WithFoot(body, _split);
    }

    /// <summary>Chưa cắt chỗ nào: hình hai trang có đường cắt ở giữa.</summary>
    private VerticalStackLayout BuildEmpty()
    {
        static Border Sheet()
        {
            var lines = new VerticalStackLayout { Spacing = 6, Padding = new Thickness(9, 12) };
            foreach (var width in new[] { 26, 32, 20 })
            {
                var line = new BoxView { WidthRequest = width, HeightRequest = 3, CornerRadius = 1.5, HorizontalOptions = LayoutOptions.Start };
                line.SetToken(BoxView.ColorProperty, ShadToken.Border);
                lines.Children.Add(line);
            }

            var sheet = new Border { WidthRequest = 52, HeightRequest = 68, StrokeThickness = 1.5, StrokeShape = new RoundRectangle { CornerRadius = 6 }, Content = lines };
            sheet.SetTokenBrush(Border.StrokeProperty, ShadToken.Input);
            return sheet;
        }

        var mark = Mark(LucideIcons.Scissors, PartColors[1]);
        (mark.WidthRequest, mark.HeightRequest) = (26, 88);
        _oneFileText.HorizontalTextAlignment = TextAlignment.Center;
        return new VerticalStackLayout
        {
            Spacing = 14,
            VerticalOptions = LayoutOptions.Center,
            Children = { new HorizontalStackLayout { Spacing = 10, HorizontalOptions = LayoutOptions.Center, Children = { Sheet(), mark, Sheet() } }, _oneFileText },
        };
    }

    private static Grid WithFoot(View body, View foot)
    {
        foot.Margin = new Thickness(20, 14, 20, 18);
        var grid = new Grid { RowDefinitions = [new(GridLength.Star), new(GridLength.Auto)] };
        grid.Add(body, 0, 0);
        grid.Add(foot, 0, 1);
        return grid;
    }

    private static Label Muted(string text)
    {
        var label = new Label { Text = text, FontSize = 13 };
        label.SetToken(Label.TextColorProperty, ShadToken.MutedForeground);
        return label;
    }

    /// <summary>Nút chỉ có biểu tượng, tên nằm ở chú thích khi rê chuột.</summary>
    private static RibbonButton Tool(string icon, string tip, Action run)
    {
        var button = new RibbonButton { Icon = icon, IconSize = 16, WidthRequest = 32, HeightRequest = 32, Padding = 0 };
        ToolTipProperties.SetText(button, tip);
        SemanticProperties.SetDescription(button, tip);
        button.Clicked += (_, _) => run();
        return button;
    }

    /// <summary>Nút cộng, trừ: cùng màu chữ, không tô màu theo loại lệnh như nút trên dải công cụ.</summary>
    private static ShadButton Step(string icon, string tip, Action run)
    {
        var button = new ShadButton { Text = icon, FontFamily = ShadTheme.FontIcon, Size = ButtonSize.Icon, Variant = ButtonVariant.Ghost, FontSize = 16, WidthRequest = 32, HeightRequest = 32 };
        ToolTipProperties.SetText(button, tip);
        SemanticProperties.SetDescription(button, tip);
        button.Clicked += (_, _) => run();
        return button;
    }

    private static ShadButton WithIcon(ShadButton button, string icon)
    {
        var image = new FontImageSource { FontFamily = ShadTheme.FontIcon, Glyph = icon, Size = 16 };
        image.SetToken(FontImageSource.ColorProperty, button.Variant == ButtonVariant.Outline ? ShadToken.Foreground : ShadToken.PrimaryForeground);
        button.ImageSource = image;
        button.ContentLayout = new Button.ButtonContentLayout(Button.ButtonContentLayout.ImagePosition.Left, 8);
        return button;
    }

    private static Label Glyph(string icon, double size, ShadToken color)
    {
        var label = new Label { Text = icon, FontFamily = ShadTheme.FontIcon, FontSize = size, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
        label.SetToken(Label.TextColorProperty, color);
        return label;
    }

    private static Border Box(View content)
    {
        var box = new Border { Padding = new Thickness(10, 8), MinimumHeightRequest = 52, StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 12 }, Content = content };
        box.SetToken(BackgroundColorProperty, ShadToken.Muted);
        return box;
    }

    // ---- Hiện theo trạng thái ----

    private void Close() => _viewModel.Organize = OrganizeMode.None;

    private void Show()
    {
        var opening = IsOpen && !IsVisible;
        IsVisible = IsOpen;
        _pages.Document = IsOpen ? _viewModel.Document : null; // đóng rồi thì không vẽ ngầm các trang nữa
        if (!IsOpen)
        {
            return;
        }

        var merging = _viewModel.IsMerging;
        _titleIcon.Source = merging ? AppIcons.Merge : AppIcons.Split;
        _title.Text = merging ? "Ghép file" : "Tách file";
        (_mergePanel.IsVisible, _splitPanel.IsVisible) = (merging, !merging);
        _hoverIcon.Text = merging ? LucideIcons.Plus : LucideIcons.Scissors;
        Refresh(parts: true);
        if (opening)
        {
            Motion.Enter(this);
        }
    }

    private void Refresh(bool parts)
    {
        if (_viewModel.Document is not { } document)
        {
            return;
        }

        var (total, selected) = (document.Pages.Count, _viewModel.SelectedPages.Count);
        _count.Text = selected > 1 ? $"{total} trang, đang chọn {selected}" : $"{total} trang";
        _pageTools.IsVisible = _viewModel.CanEdit;
        _place.Text = _viewModel.InsertAt switch { null => "Chèn vào cuối file", 0 => "Chèn vào đầu file", { } at => $"Chèn giữa trang {at} và {at + 1}" };
        _toEnd.IsVisible = _viewModel.InsertAt is not null;
        _add.IsEnabled = _viewModel is { CanEdit: true, IsBusy: false };
        _locked.IsVisible = !_viewModel.CanEdit;
        _save.IsEnabled = _viewModel is { HasUnsavedChanges: true, IsBusy: false };
        _clear.IsVisible = _viewModel.Cuts.Count > 0;
        _fewer.IsEnabled = _viewModel.EvenCut is not null;
        _more.IsEnabled = (_viewModel.EvenCut ?? 0) + 1 < total;
        if (!_syncing)
        {
            _syncing = true;
            _every.Text = _viewModel.EvenCut?.ToString() ?? string.Empty;
            _syncing = false;
        }

        _split.IsEnabled = _viewModel is { Cuts.Count: > 0, IsBusy: false };
        _split.Text = _viewModel.Cuts.Count > 0 ? $"Tách {_viewModel.Cuts.Count + 1} file" : "Tách file";
        if (parts)
        {
            ShowParts();
        }

        PlaceMarks();
    }

    private void ShowParts()
    {
        _parts.Children.Clear();
        _oneFile.IsVisible = _viewModel.Cuts.Count == 0;
        _oneFileText.Text = _viewModel.Document is { Pages.Count: 1 } ? "File chỉ có một trang" : "Bấm vào khe giữa hai trang";
        if (_viewModel.Cuts.Count == 0)
        {
            return;
        }

        var parts = _viewModel.Parts;
        for (var i = 0; i < Math.Min(parts.Count, MostRows); i++)
        {
            var (first, count) = parts[i];
            var number = new Border
            {
                BackgroundColor = PartColors[i % PartColors.Length],
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = 7 },
                MinimumWidthRequest = 28,
                HeightRequest = 28,
                Padding = new Thickness(5, 0),
                VerticalOptions = LayoutOptions.Center,
                Content = new Label { Text = $"{i + 1}", FontSize = 12.5, FontFamily = ShadTheme.FontSemibold, TextColor = Colors.White, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center },
            };
            var size = Muted($"{count}");
            size.VerticalOptions = LayoutOptions.Center;
            var line = new Grid { ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto)], ColumnSpacing = 8 };
            line.Add(number, 0);
            line.Add(new Label { Text = count == 1 ? $"Trang {first + 1}" : $"Trang {first + 1}–{first + count}", FontSize = 13, VerticalOptions = LayoutOptions.Center }, 1);
            line.Add(size, 2);
            line.Add(Glyph(LucideIcons.File, 14, ShadToken.MutedForeground), 3);
            var row = new Border { Padding = new Thickness(8, 0, 12, 0), HeightRequest = 44, StrokeThickness = ShadTheme.Hairline, StrokeShape = new RoundRectangle { CornerRadius = 10 }, Content = line };
            row.SetTokenBrush(Border.StrokeProperty, ShadToken.Border);
            _parts.Children.Add(row);
        }

        if (parts.Count > MostRows)
        {
            _parts.Children.Add(Muted($"và {parts.Count - MostRows} file nữa"));
        }
    }

    // ---- Dấu trên lưới trang ----

    private void PressGap(int position)
    {
        if (_viewModel.IsMerging)
        {
            _viewModel.InsertAt = position == _viewModel.Document?.Pages.Count ? null : position;
        }
        else if (CanCut(position))
        {
            _viewModel.ToggleCut(position);
        }

        HoverGap(null);
    }

    private bool CanCut(int position) => position > 0 && position < _viewModel.Document?.Pages.Count;

    private void HoverGap(int? position)
    {
        var free = position is { } at && (_viewModel.IsMerging ? _viewModel.CanEdit && at != InsertPosition : CanCut(at) && !_viewModel.Cuts.Contains(at));
        if (free)
        {
            _pages.PlaceInGap(_hoverMark, position!.Value, MarkWidth);
        }
        else
        {
            _pages.RemoveOverlay(_hoverMark);
        }
    }

    private int InsertPosition => _viewModel.InsertAt ?? _viewModel.Document?.Pages.Count ?? 0;

    private void PlaceMarks()
    {
        if (!IsOpen || _viewModel.Document is not { } document)
        {
            return;
        }

        var visible = _pages.IsReordering ? [] : _pages.VisiblePages; // đang kéo trang thì cất các dấu đi
        if (_viewModel is { IsMerging: true, CanEdit: true } && visible.Contains(Math.Max(0, InsertPosition - 1)))
        {
            _pages.PlaceInGap(_insertMark, InsertPosition, MarkWidth);
        }
        else
        {
            _pages.RemoveOverlay(_insertMark);
        }

        // Chỉ đặt dấu cho các trang đang hiện: file 500 trang cắt từng trang vẫn nhẹ.
        var cuts = _viewModel.IsSplitting ? _viewModel.Cuts : [];
        Sync(_marks, cuts.Where(c => visible.Contains(c - 1)), _ => Mark(LucideIcons.Scissors, PartColors[1]), (mark, at) => _pages.PlaceInGap(mark, at, MarkWidth));
        var starts = cuts.Count == 0 ? [] : cuts.Prepend(0).Select((page, part) => (page, part)).Where(s => visible.Contains(s.page) && s.page < document.Pages.Count).ToDictionary(s => s.page, s => s.part);
        foreach (var page in _tags.Keys.ToList()) // thêm chỗ cắt phía trước thì số thứ tự đổi hết
        {
            _pages.RemoveOverlay(_tags[page]);
            _tags.Remove(page);
        }

        Sync(_tags, starts.Keys, page => Tag(starts[page]), (tag, page) => _pages.PlaceOverlay(tag, page, new Rect(6, 6, 58, 22)));
    }

    private void Sync(Dictionary<int, View> shown, IEnumerable<int> wanted, Func<int, View> make, Action<View, int> place)
    {
        var keys = wanted.ToHashSet();
        foreach (var old in shown.Keys.Where(k => !keys.Contains(k)).ToList())
        {
            _pages.RemoveOverlay(shown[old]);
            shown.Remove(old);
        }

        foreach (var key in keys)
        {
            if (!shown.TryGetValue(key, out var view))
            {
                shown[key] = view = make(key);
            }

            place(view, key);
        }
    }

    private static Border Tag(int part) => new()
    {
        BackgroundColor = PartColors[part % PartColors.Length],
        StrokeThickness = 0,
        StrokeShape = new RoundRectangle { CornerRadius = 6 },
        Padding = new Thickness(6, 0),
        HeightRequest = 22,
        VerticalOptions = LayoutOptions.Center,
        InputTransparent = true,
        ZIndex = 1,
        Content = new Label { Text = $"File {part + 1}", FontSize = 11.5, FontFamily = ShadTheme.FontSemibold, TextColor = Colors.White, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center },
    };

    private static View Mark(string icon, Color color) => Mark(icon, color, out _);

    /// <summary>Vạch dọc có một nút tròn ở giữa.</summary>
    private static View Mark(string icon, Color color, out Label glyph)
    {
        glyph = new Label { Text = icon, FontFamily = ShadTheme.FontIcon, FontSize = 14, TextColor = Colors.White, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
        return new Grid
        {
            InputTransparent = true,
            ZIndex = 1,
            Children =
            {
                new BoxView { Color = color, WidthRequest = 2, HorizontalOptions = LayoutOptions.Center },
                new Border { BackgroundColor = color, StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 13 }, WidthRequest = 26, HeightRequest = 26, VerticalOptions = LayoutOptions.Center, HorizontalOptions = LayoutOptions.Center, Content = glyph },
            },
        };
    }
}
