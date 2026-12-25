using Microsoft.Maui.Controls.Shapes;
using PdfTricc.Features.Editor.Services;
using PdfTricc.Features.Home.Services;
using PdfTricc.Features.Home.Views;
using PdfTricc.UI.Controls;
using PdfTricc.UI.Themes;

namespace PdfTricc.Features.Home.Pages;

/// <summary>Trang hiện ra khi mở phần mềm: mở file, tạo file, các công cụ và file gần đây.</summary>
public sealed class HomePage : BaseView
{
    private const double TileWidth = 112;

    // Màu quen mắt của từng loại file; ô công cụ khác dùng biểu tượng có màu.
    private static readonly Color Edit = Color.FromArgb("#D7373F");
    private static readonly Color WordBlue = Color.FromArgb("#2B7CD3");
    private static readonly Color ExcelGreen = Color.FromArgb("#12805C");
    private static readonly Color SlideOrange = Color.FromArgb("#D35230");
    private static readonly Color PictureOrange = Color.FromArgb("#F08C3A");
    private static readonly Color Slate = Color.FromArgb("#5B6B82");

    private readonly HomePageViewModel _viewModel;
    private readonly TileGrid _tools = new(TileWidth, 12);
    private readonly VerticalStackLayout _list = new() { Spacing = 0 };
    private readonly TileGrid _cards = new(168, 12) { IsVisible = false };
    private readonly Label _empty = new() { FontSize = 14, Margin = new Thickness(0, 28), HorizontalOptions = LayoutOptions.Center };
    private readonly ShadCheckbox _selectAll = new();
    private readonly Dictionary<string, ShadCheckbox> _checks = new(StringComparer.OrdinalIgnoreCase);
    private readonly Grid _header;
    private readonly ShadButton _clear = new() { Text = "Xoá khỏi danh sách", Variant = ButtonVariant.Outline, Size = ButtonSize.Sm, IsEnabled = false, VerticalOptions = LayoutOptions.Center };
    private readonly ShadButton _asList = IconButton(LucideIcons.List, "Dạng danh sách");
    private readonly ShadButton _asCards = IconButton(LucideIcons.LayoutGrid, "Dạng ô");
    private bool _showAll;
    private bool _syncing;

    public HomePageViewModel ViewModel => _viewModel;

    public HomePage(HomePageViewModel viewModel)
    {
        BindingContext = _viewModel = viewModel;
        _header = Row(_selectAll, HeaderText("Tên file"), HeaderText("Mở lúc"), HeaderText("Dung lượng"), HeaderText(string.Empty));
        _header.Padding = new Thickness(0, 6);

        var page = new Grid { ColumnDefinitions = [new(new GridLength(240)), new(GridLength.Star)], BackgroundColor = Colors.Transparent };
        page.Add(BuildLeft(), 0);
        page.Add(new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = new Thickness(40, 48, 40, 32),
                Spacing = 28,
                Children = { new Label { Text = $"Chào mừng đến {AppConstants.AppName}", FontFamily = ShadTheme.FontSemibold, FontSize = 28 }, BuildTools(), BuildRecent() },
            },
        }, 1);

        var drop = new DropGestureRecognizer { AllowDrop = true };
        drop.DragOver += (_, e) => FileDrop.Accept(e);
        drop.Drop += (_, e) => FileDrop.OpenAsync(e, viewModel.OpenFileAsync).FireAndForget();
        page.GestureRecognizers.Add(drop);

        var busy = BuildBusy();
        Grid.SetColumnSpan(busy, 2);
        page.Add(busy);
        Content = page;

        _selectAll.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShadCheckbox.IsChecked) && !_syncing)
            {
                _syncing = true;
                foreach (var check in _checks.Values)
                {
                    check.IsChecked = _selectAll.IsChecked;
                }

                _syncing = false;
                UpdateSelection();
            }
        };
        _clear.Clicked += (_, _) => viewModel.RemoveRecent(Selected());
        _asList.Clicked += (_, _) => ShowAs(cards: false);
        _asCards.Clicked += (_, _) => ShowAs(cards: true);
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(HomePageViewModel.Files))
            {
                ShowFiles();
            }
        };
        ShowAs(cards: false);
        ShowTools();
        ShowFiles();
    }

    // ---- Cột trái ----

    private View BuildLeft()
    {
        var logo = new Image { WidthRequest = 40, HeightRequest = 32, Aspect = Aspect.AspectFit };
        logo.SetAppTheme<ImageSource>(Image.SourceProperty, ImageSource.FromFile("tricc_logo.png"), ImageSource.FromFile("tricc_logo_dark.png"));
        var brand = new HorizontalStackLayout
        {
            Spacing = 10,
            Margin = new Thickness(4, 0, 0, 28),
            Children = { logo, new Label { Text = AppConstants.AppName, FontFamily = ShadTheme.FontSemibold, FontSize = 16, VerticalOptions = LayoutOptions.Center } },
        };
        var top = new VerticalStackLayout
        {
            Spacing = 16,
            Children =
            {
                brand,
                new ShadButton { Text = "Mở file", HeightRequest = 44, CornerRadius = 22, Command = _viewModel.OpenCommand },
                new ShadButton { Text = "Tạo file mới", HeightRequest = 44, CornerRadius = 22, Variant = ButtonVariant.Outline, Command = _viewModel.NewFileCommand },
            },
        };
        var bottom = new VerticalStackLayout
        {
            Spacing = 4,
            VerticalOptions = LayoutOptions.End,
            Children = { SideRow(LucideIcons.Settings, "Cài đặt", _viewModel.OpenSettingsCommand), SideRow(LucideIcons.Info, "Giới thiệu", _viewModel.AboutCommand) },
        };
        var grid = new Grid { Padding = new Thickness(16, 48, 16, 20), RowDefinitions = [new(GridLength.Star), new(GridLength.Auto)] };
        grid.Add(top, 0, 0);
        grid.Add(bottom, 0, 1);
        var line = new BoxView { WidthRequest = 1, HorizontalOptions = LayoutOptions.End, InputTransparent = true };
        line.SetToken(BoxView.ColorProperty, ShadToken.Border);
        var left = new Grid { Children = { grid, line } };
        left.SetToken(BackgroundColorProperty, ShadToken.Card);
        return left;
    }

    private static View SideRow(string icon, string text, System.Windows.Input.ICommand command)
    {
        var row = Surface(new HorizontalStackLayout
        {
            Spacing = 12,
            Children = { new ShadIcon { Glyph = icon, Size = 17 }, new Label { Text = text, FontSize = 14, VerticalOptions = LayoutOptions.Center } },
        }, 8, null);
        row.Padding = new Thickness(12, 9);
        OnTap(row, () => command.Execute(null));
        return row;
    }

    // ---- Công cụ ----

    private View BuildTools()
    {
        var box = new Border
        {
            Padding = new Thickness(24, 20, 24, 24),
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 16 },
            Content = new VerticalStackLayout
            {
                Spacing = 16,
                Children = { new Label { Text = "Công cụ hay dùng", FontFamily = ShadTheme.FontSemibold, FontSize = 18 }, _tools },
            },
        };
        box.SetToken(BackgroundColorProperty, ShadToken.Muted);
        box.SetTokenBrush(Border.StrokeProperty, ShadToken.Border);
        return box;
    }

    private void ShowTools()
    {
        var vm = _viewModel;
        List<View> tiles =
        [
            Tool("Sửa PDF", Badge(Icon(LucideIcons.SquarePen), Edit), vm.EditPdfCommand, tip: "Sửa chữ, chèn hình, ký, sắp xếp trang…"),
            Tool("PDF sang Word", Badge(Letter("W"), WordBlue), vm.PdfToTextCommand, "docx", "Lấy phần chữ ra file .docx, không có hình và khung bảng"),
            Tool("PDF sang Excel", Badge(Letter("X"), ExcelGreen), vm.PdfToTextCommand, "xlsx", "Lấy chữ và số ra file .xlsx, mỗi trang một sheet"),
            Tool("PDF sang ảnh", Badge(Icon(LucideIcons.Image), PictureOrange), vm.PdfToImagesCommand, tip: "Mỗi trang thành một ảnh PNG hoặc JPG"),
            Tool("Ghép PDF", Badge(Icon(LucideIcons.Combine), Slate), vm.MergeCommand, tip: "Nối nhiều file PDF thành một"),
            Tool("Word sang PDF", Badge(Letter("W"), WordBlue), vm.OfficeToPdfCommand, OfficeApp.Word, "Cần Microsoft Word trên máy"),
            Tool("Excel sang PDF", Badge(Letter("X"), ExcelGreen), vm.OfficeToPdfCommand, OfficeApp.Excel, "Cần Microsoft Excel trên máy"),
            Tool("PPT sang PDF", Badge(Letter("P"), SlideOrange), vm.OfficeToPdfCommand, OfficeApp.PowerPoint, "Cần Microsoft PowerPoint trên máy"),
            Tool("Tách PDF", Badge(Icon(LucideIcons.SquareSplitHorizontal), Slate), vm.SplitCommand, tip: "Chia một file thành nhiều file"),
        ];
        if (_showAll)
        {
            tiles.AddRange(
            [
                Tool("PDF sang chữ", Badge(Icon(LucideIcons.FileType), Slate), vm.PdfToTextCommand, "txt", "Lấy phần chữ ra file .txt"),
                Tool("Chữ ký, con dấu", Badge(Icon(LucideIcons.Stamp), Slate), vm.SignCommand, tip: "Mở file rồi kéo khung quanh chữ ký hoặc con dấu để sao chép"),
                Tool("Đánh số trang", Badge(Icon(LucideIcons.Hash), Slate), vm.PageNumbersCommand),
                Tool("Hình mờ", Badge(Icon(LucideIcons.Droplets), Slate), vm.WatermarkCommand, tip: "Chữ mờ chéo trang, ví dụ BẢN NHÁP"),
                Tool("Tìm, thay thế", Badge(Icon(LucideIcons.Search), Slate), vm.ReplaceTextCommand),
                Tool("In PDF", Badge(Icon(LucideIcons.Printer), Slate), vm.PrintCommand),
            ]);
        }

        var toggle = Tile(_showAll ? "Thu gọn" : "Tất cả công cụ", Badge(Icon(_showAll ? LucideIcons.ChevronUp : LucideIcons.LayoutGrid), Edit));
        OnTap(toggle, () =>
        {
            _showAll = !_showAll;
            ShowTools();
        });
        tiles.Add(toggle);
        _tools.SetTiles(tiles);
    }

    private static View Tool(string text, View icon, System.Windows.Input.ICommand command, object? parameter = null, string? tip = null)
    {
        var tile = Tile(text, icon);
        OnTap(tile, () => command.Execute(parameter));
        if (tip is not null)
        {
            ToolTipProperties.SetText(tile, tip);
        }

        return tile;
    }

    private static Border Tile(string text, View icon)
    {
        var tile = Surface(new VerticalStackLayout
        {
            Spacing = 10,
            VerticalOptions = LayoutOptions.Center,
            Children = { icon, new Label { Text = text, FontSize = 12, FontFamily = ShadTheme.FontSemibold, HorizontalTextAlignment = TextAlignment.Center, LineBreakMode = LineBreakMode.TailTruncation } },
        }, 10, ShadToken.Card);
        tile.WidthRequest = TileWidth;
        tile.HeightRequest = 88;
        tile.Padding = new Thickness(4);
        return tile;
    }

    private static Border Badge(View content, Color color) => new()
    {
        WidthRequest = 32,
        HeightRequest = 32,
        StrokeThickness = 0,
        StrokeShape = new RoundRectangle { CornerRadius = 6 },
        BackgroundColor = color,
        HorizontalOptions = LayoutOptions.Center,
        Content = content,
    };

    private static Label Icon(string glyph) => new()
    {
        Text = glyph, FontFamily = ShadTheme.FontIcon, FontSize = 18, TextColor = Colors.White, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center,
    };

    private static Label Letter(string letter) => new()
    {
        Text = letter, FontFamily = ShadTheme.FontSemibold, FontSize = 18, TextColor = Colors.White, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center,
    };

    // ---- File gần đây ----

    private View BuildRecent()
    {
        var search = new InputGroup { Placeholder = "Tìm theo tên", WidthRequest = 220, Leading = new ShadIcon { Glyph = LucideIcons.Search, Size = 15 }, VerticalOptions = LayoutOptions.Center };
        search.SetBinding(InputGroup.TextProperty, new Binding(nameof(HomePageViewModel.Search), BindingMode.TwoWay, source: _viewModel));
        var bar = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Auto)], ColumnSpacing = 12 };
        bar.Add(new Label { Text = "File gần đây", FontFamily = ShadTheme.FontSemibold, FontSize = 18, VerticalOptions = LayoutOptions.Center }, 0);
        bar.Add(search, 1);
        bar.Add(_clear, 2);
        bar.Add(new HorizontalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center, Children = { _asCards, _asList } }, 3);
        _empty.SetToken(Label.TextColorProperty, ShadToken.MutedForeground);
        return new VerticalStackLayout { Spacing = 8, Padding = new Thickness(24, 0), Children = { bar, _header, _list, _cards, _empty } };
    }

    private void ShowAs(bool cards)
    {
        _cards.IsVisible = cards;
        _list.IsVisible = !cards;
        _asCards.Variant = cards ? ButtonVariant.Secondary : ButtonVariant.Ghost;
        _asList.Variant = cards ? ButtonVariant.Ghost : ButtonVariant.Secondary;
        _header.IsVisible = !cards && _viewModel.Files.Count > 0;
        _clear.IsVisible = !cards; // dạng ô không có ô chọn, dùng menu của từng file
    }

    private void ShowFiles()
    {
        var files = _viewModel.Files;
        _checks.Clear();
        _list.Children.Clear();
        foreach (var file in files)
        {
            _list.Children.Add(FileRow(file));
        }

        _cards.SetTiles([.. files.Select(FileCard)]);
        _header.IsVisible = _list.IsVisible && files.Count > 0;
        _empty.IsVisible = files.Count == 0;
        _empty.Text = _viewModel.HasRecent && _viewModel.Search.Length > 0 ? "Không có file nào tên như vậy." : "Chưa mở file nào. Bấm “Mở file”, hoặc kéo file PDF vào đây.";
        UpdateSelection();
    }

    private View FileRow(RecentRow file)
    {
        var check = new ShadCheckbox();
        _checks[file.Path] = check;
        check.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShadCheckbox.IsChecked) && !_syncing)
            {
                UpdateSelection();
            }
        };

        var path = Muted(file.Path, 12);
        path.LineBreakMode = LineBreakMode.MiddleTruncation;
        var texts = new VerticalStackLayout
        {
            Spacing = 1,
            VerticalOptions = LayoutOptions.Center,
            Children = { new Label { Text = file.Name, FontSize = 14, FontFamily = ShadTheme.FontSemibold, LineBreakMode = LineBreakMode.MiddleTruncation }, path },
        };
        var name = new Grid { ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star)], ColumnSpacing = 12, BackgroundColor = Colors.Transparent };
        name.Add(FileIcon(24), 0);
        name.Add(texts, 1);

        var (opened, size) = (Muted(file.OpenedText, 13), Muted(file.SizeText, 13));
        foreach (var cell in new View[] { name, opened, size }) // không gắn vào cả hàng: bấm ô chọn hay menu không được làm mở file
        {
            OnTap(cell, () => _viewModel.OpenRecentCommand.Execute(file));
        }

        var row = Row(check, name, opened, size, MoreButton(file));
        row.HeightRequest = 56;
        var line = new BoxView { HeightRequest = 1, VerticalOptions = LayoutOptions.End, InputTransparent = true };
        line.SetToken(BoxView.ColorProperty, ShadToken.Border);
        Grid.SetColumnSpan(line, 5);
        row.Add(line);
        OnHover(row, null);
        return row;
    }

    private View FileCard(RecentRow file)
    {
        var name = new Label { Text = file.Name, FontSize = 13, FontFamily = ShadTheme.FontSemibold, LineBreakMode = LineBreakMode.MiddleTruncation, HorizontalTextAlignment = TextAlignment.Center };
        var info = Muted(file.OpenedText, 12);
        info.HorizontalTextAlignment = TextAlignment.Center;
        var content = new VerticalStackLayout { Spacing = 6, VerticalOptions = LayoutOptions.Center, Children = { FileIcon(40), name, info, } };
        var card = Surface(content, 10, ShadToken.Card);
        card.WidthRequest = 168;
        card.HeightRequest = 132;
        card.Padding = new Thickness(10);
        ToolTipProperties.SetText(card, file.Path);
        OnTap(card, () => _viewModel.OpenRecentCommand.Execute(file));
        var more = MoreButton(file);
        (more.HorizontalOptions, more.VerticalOptions, more.Margin) = (LayoutOptions.End, LayoutOptions.Start, 4);
        return new Grid { Children = { card, more } };
    }

    private ShadButton MoreButton(RecentRow file)
    {
        var button = IconButton(LucideIcons.EllipsisVertical, "Thêm");
        button.HorizontalOptions = button.VerticalOptions = LayoutOptions.Center;
        button.Clicked += (_, _) => ShadMenu.Show(
        [
            Entry("Mở để sửa", LucideIcons.SquarePen, () => _viewModel.OpenRecentCommand.Execute(file)),
            Entry("Mở thư mục chứa file", LucideIcons.FolderOpen, () => PdfExporter.ShowInFolder(file.Path)),
            Entry("Bỏ khỏi danh sách", LucideIcons.X, () => _viewModel.RemoveRecent([file.Path])),
        ], new OverlayOptions { Anchor = button, Placement = OverlayPlacement.Bottom, AlignEnd = true }, 230);
        return button;

        static MenuEntry Entry(string text, string icon, Action run)
        {
            var entry = new MenuEntry { Text = text, Icon = icon };
            entry.Clicked += (_, _) => run();
            return entry;
        }
    }

    private List<string> Selected() => [.. _checks.Where(c => c.Value.IsChecked).Select(c => c.Key)];

    private void UpdateSelection()
    {
        var count = Selected().Count;
        _clear.IsEnabled = count > 0;
        _syncing = true;
        _selectAll.IsChecked = count > 0 && count == _checks.Count;
        _syncing = false;
    }

    // ---- Dùng chung ----

    private static View BuildBusy()
    {
        var text = new Label { FontSize = 14, HorizontalOptions = LayoutOptions.Center };
        text.SetBinding(Label.TextProperty, nameof(HomePageViewModel.BusyText));
        var spinner = new ActivityIndicator { WidthRequest = 36, HeightRequest = 36, HorizontalOptions = LayoutOptions.Center };
        spinner.SetBinding(ActivityIndicator.IsRunningProperty, nameof(HomePageViewModel.IsBusy));
        var panel = Surface(new VerticalStackLayout { Spacing = 14, Children = { spinner, text } }, 12, ShadToken.Card);
        panel.Padding = new Thickness(32, 24);
        panel.HorizontalOptions = panel.VerticalOptions = LayoutOptions.Center;
        var cover = new Grid { BackgroundColor = Color.FromRgba(0, 0, 0, 0.25), IsVisible = false, Children = { panel } };
        cover.SetBinding(IsVisibleProperty, new Binding(nameof(HomePageViewModel.BusyText), converter: NotEmpty.Instance));
        return cover;
    }

    private static Grid Row(View check, View name, View opened, View size, View more)
    {
        var row = new Grid
        {
            ColumnDefinitions = [new(new GridLength(40)), new(GridLength.Star), new(new GridLength(150)), new(new GridLength(110)), new(new GridLength(56))],
            ColumnSpacing = 8,
        };
        row.Add(check, 0);
        row.Add(name, 1);
        row.Add(opened, 2);
        row.Add(size, 3);
        row.Add(more, 4);
        check.VerticalOptions = LayoutOptions.Center;
        return row;
    }

    private static Label HeaderText(string text) => new() { Text = text, FontSize = 13, FontFamily = ShadTheme.FontSemibold, VerticalOptions = LayoutOptions.Center };

    private static Label Muted(string text, double size)
    {
        var label = new Label { Text = text, FontSize = size, VerticalTextAlignment = TextAlignment.Center };
        label.SetToken(Label.TextColorProperty, ShadToken.MutedForeground);
        return label;
    }

    private static Label FileIcon(double size) => new()
    {
        Text = LucideIcons.FileText, FontFamily = ShadTheme.FontIcon, FontSize = size, TextColor = Edit, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center,
    };

    private static ShadButton IconButton(string icon, string tip)
    {
        var button = new ShadButton
        {
            Text = icon, FontFamily = ShadTheme.FontIcon, FontSize = 16, Variant = ButtonVariant.Ghost,
            WidthRequest = 34, HeightRequest = 34, MinimumHeightRequest = 34, Padding = 0,
        };
        ToolTipProperties.SetText(button, tip);
        return button;
    }

    /// <param name="background">Nền lúc thường, có viền mảnh; null là trong suốt, không viền.</param>
    private static Border Surface(View content, double radius, ShadToken? background)
    {
        var border = new Border { Content = content, StrokeThickness = background is null ? 0 : 1, StrokeShape = new RoundRectangle { CornerRadius = radius } };
        border.SetTokenBrush(Border.StrokeProperty, ShadToken.Border);
        OnHover(border, background);
        return border;
    }

    private static void OnHover(View view, ShadToken? normal)
    {
        void Paint(bool hover)
        {
            if (hover || normal is not null)
            {
                view.SetToken(BackgroundColorProperty, hover ? ShadToken.Hover : normal!.Value);
            }
            else
            {
                view.SetTransparent(BackgroundColorProperty);
            }
        }

        Paint(false);
        var pointer = new PointerGestureRecognizer();
        pointer.PointerEntered += (_, _) => Paint(true);
        pointer.PointerExited += (_, _) => Paint(false);
        view.GestureRecognizers.Add(pointer);
    }

    private static void OnTap(View view, Action action)
    {
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => action();
        view.GestureRecognizers.Add(tap);
    }

    private sealed class NotEmpty : IValueConverter
    {
        public static readonly NotEmpty Instance = new();

        public object Convert(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture) => value is string { Length: > 0 };

        public object ConvertBack(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture) => throw new NotSupportedException();
    }
}
