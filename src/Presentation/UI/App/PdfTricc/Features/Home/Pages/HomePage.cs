using Microsoft.Maui.Controls.Shapes;
using PdfTricc.Features.Editor.Services;
using PdfTricc.Features.Home.Views;
using PdfTricc.UI.Controls;
using PdfTricc.UI.Themes;

namespace PdfTricc.Features.Home.Pages;

/// <summary>Trang hiện ra khi mở phần mềm: mở file, tạo file, các công cụ và file gần đây.</summary>
public sealed class HomePage : BaseView
{
    private const double TileWidth = 112;

    private readonly HomePageViewModel _viewModel;
    private readonly TileGrid _tools = new(TileWidth, 12);
    private readonly VerticalStackLayout _list = new() { Spacing = 0 };
    private readonly VerticalStackLayout _recent = new() { Spacing = 8, Padding = new Thickness(24, 0) };
    private readonly TileGrid _cards = new(168, 12) { IsVisible = false };
    private readonly Label _empty = new() { Text = "Không có file nào tên như vậy.", FontSize = 14, Margin = new Thickness(0, 28), HorizontalOptions = LayoutOptions.Center };
    private readonly Grid _header;
    private readonly Grid _pager = new() { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)], Margin = new Thickness(0, 4, 0, 0) };
    private readonly ShadButton _asList = IconButton(LucideIcons.List, "Dạng danh sách");
    private readonly ShadButton _asCards = IconButton(LucideIcons.LayoutGrid, "Dạng ô");
    public HomePageViewModel ViewModel => _viewModel;

    public HomePage(HomePageViewModel viewModel)
    {
        BindingContext = _viewModel = viewModel;
        _header = Row(HeaderText("Tên file"), HeaderText("Mở lúc"), HeaderText("Dung lượng"), HeaderText(string.Empty));
        _header.Padding = new Thickness(0, 6);

        var page = new Grid { ColumnDefinitions = [new(new GridLength(240)), new(GridLength.Star)], BackgroundColor = Colors.Transparent };
        page.Add(BuildLeft(), 0);
        page.Add(new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = new Thickness(40, 28, 40, 32),
                Spacing = 28,
                Children = { new Label { Text = $"Chào mừng đến với {AppConstants.AppName}", FontFamily = ShadTheme.FontSemibold, FontSize = 28 }, BuildTools(), BuildRecent() },
            },
        }, 1);

        var drop = new DropGestureRecognizer { AllowDrop = true };
        drop.DragOver += (_, e) => FileDrop.Accept(e);
        drop.Drop += (_, e) => FileDrop.OpenAsync(e, viewModel.OpenFilesAsync).FireAndForget();
        page.GestureRecognizers.Add(drop);

        Content = page;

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
    }

    // ---- Cột trái ----

    private View BuildLeft()
    {
        var logo = new Image { Source = "pdf_logo.png", WidthRequest = 40, HeightRequest = 40, Aspect = Aspect.AspectFit };
        var by = Muted("Tác giả", 12);
        var author = new Label { Text = AppConstants.Author, FontFamily = ShadTheme.FontSemibold, FontSize = 13 };
        var names = new VerticalStackLayout
        {
            Spacing = 2,
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                new Label { Text = AppConstants.AppName, FontFamily = ShadTheme.FontSemibold, FontSize = 16 },
                new HorizontalStackLayout { Spacing = 4, Children = { by, author } },
            },
        };
        var brand = new HorizontalStackLayout
        {
            Spacing = 10,
            Margin = new Thickness(4, 0, 0, 28),
            Children = { logo, names },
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
            Children = { LicenseRow(), SideRow(LucideIcons.Settings, "Cài đặt", _viewModel.OpenSettingsCommand), SideRow(LucideIcons.Info, "Giới thiệu", _viewModel.AboutCommand) },
        };
        var grid = new Grid { Padding = new Thickness(16, 28, 16, 20), RowDefinitions = [new(GridLength.Star), new(GridLength.Auto)] };
        grid.Add(top, 0, 0);
        grid.Add(bottom, 0, 1);
        var line = new BoxView { WidthRequest = ShadTheme.Hairline, HorizontalOptions = LayoutOptions.End, InputTransparent = true };
        line.SetToken(BoxView.ColorProperty, ShadToken.Border);
        var left = new Grid { Children = { grid, line } };
        left.SetToken(BackgroundColorProperty, ShadToken.Card);
        return left;
    }

    private View LicenseRow()
    {
        var state = Muted(string.Empty, 12);
        state.SetBinding(Label.TextProperty, nameof(HomePageViewModel.LicenseText));
        var row = Surface(new HorizontalStackLayout
        {
            Spacing = 12,
            Children =
            {
                new ShadIcon { Glyph = LucideIcons.KeyRound, Size = 17 },
                new VerticalStackLayout { Children = { new Label { Text = "Kích hoạt", FontSize = 14 }, state } },
            },
        }, 8, null);
        row.Padding = new Thickness(12, 9);
        row.BindingContext = _viewModel;
        row.SetBinding(IsVisibleProperty, nameof(HomePageViewModel.ShowsLicense));
        OnTap(row, () => _viewModel.ActivateCommand.Execute(null));
        return row;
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

    private View BuildTools()
    {
        var box = new Border
        {
            Padding = new Thickness(24, 20, 24, 24),
            StrokeThickness = ShadTheme.Hairline,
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
            Tool("Sửa PDF", Picture(AppIcons.Pdf, 34), vm.OpenCommand, tip: "Chọn file để sửa chữ, chèn hình, ký, ghép, tách, đánh số trang, hình mờ, in…"),
            WordTool(),
        ];
        tiles.AddRange(vm.Converter.Tools.Select(t => Tool(t.Title, Picture(t.Icon, 34), vm.ConvertCommand, t.Kind, Tip(t.Kind))));
        _tools.SetTiles(tiles);

        static string Tip(ConvertKind kind) => kind switch
        {
            ConvertKind.PdfToWord => "Chuyển nhiều file sang Word sửa được: đoạn văn, hình, bảng",
            ConvertKind.PdfToExcel => "Lấy chữ và số của nhiều file ra .xlsx, mỗi trang một sheet",
            ConvertKind.PdfToImages => "Mỗi trang thành một ảnh PNG hoặc JPG, chuyển được nhiều file",
            ConvertKind.PdfToText => "Lấy phần chữ của nhiều file ra .txt",
            ConvertKind.PicturesToPdf => "Ghép ảnh chụp, ảnh scan thành PDF, đọc luôn chữ trong ảnh để tìm và chép được",
            ConvertKind.PdfToSearchable => "Làm file PDF scan (ảnh) thành PDF đọc được: tìm (Ctrl+F) và chép chữ",
            ConvertKind.PdfToEditable => "Biến PDF scan (ảnh) thành chữ thật sửa được ngay trong PDF. Mất con dấu, chữ ký; bố cục gần đúng",
            ConvertKind.WordToPdf => "Chuyển nhiều file bằng Microsoft Word trên máy",
            ConvertKind.ExcelToPdf => "Chuyển nhiều file bằng Microsoft Excel trên máy",
            _ => "Chuyển nhiều file bằng Microsoft PowerPoint trên máy",
        };
    }

    private Border WordTool()
    {
        var tile = Tile("Word ▾", Picture(AppIcons.Word, 34));
        ToolTipProperties.SetText(tile, "Soạn tài liệu Word mới, hoặc mở file .docx để sửa");
        OnTap(tile, () => ShadMenu.Show(
        [
            Entry("Tài liệu trống", LucideIcons.FilePlus, () => _viewModel.NewWordCommand.Execute(null)),
            Entry("Mở file Word…", LucideIcons.FolderOpen, () => _viewModel.OpenWordCommand.Execute(null)),
        ], new OverlayOptions { Anchor = tile, Placement = OverlayPlacement.Bottom, Offset = 4 }, 210));
        return tile;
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

    private static Image Picture(string icon, double size) => new()
    {
        Source = icon, WidthRequest = size, HeightRequest = size, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center,
    };

    // ---- File gần đây ----

    private View BuildRecent()
    {
        var search = new InputGroup { Placeholder = "Tìm theo tên", WidthRequest = 220, Leading = new ShadIcon { Glyph = LucideIcons.Search, Size = 15 }, VerticalOptions = LayoutOptions.Center };
        search.SetBinding(InputGroup.TextProperty, new Binding(nameof(HomePageViewModel.Search), BindingMode.TwoWay, source: _viewModel));
        var bar = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto)], ColumnSpacing = 12 };
        bar.Add(new Label { Text = "File gần đây", FontFamily = ShadTheme.FontSemibold, FontSize = 18, VerticalOptions = LayoutOptions.Center }, 0);
        search.SetAppThemeColor(BackgroundColorProperty, ShadcnColors.Card, ShadcnColors.DarkBackground); // nền trắng như các ô nhập khác
        bar.Add(search, 1);
        bar.Add(new HorizontalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center, Children = { _asCards, _asList } }, 2);
        _empty.SetToken(Label.TextColorProperty, ShadToken.MutedForeground);
        var range = Muted(string.Empty, 13);
        range.SetBinding(Label.TextProperty, new Binding(nameof(HomePageViewModel.RangeText), source: _viewModel));
        var pages = new Pagination { VerticalOptions = LayoutOptions.Center };
        pages.SetBinding(Pagination.PageCountProperty, new Binding(nameof(HomePageViewModel.PageCount), source: _viewModel));
        pages.SetBinding(Pagination.PageProperty, new Binding(nameof(HomePageViewModel.Page), BindingMode.TwoWay, source: _viewModel));
        _pager.Add(range, 0);
        _pager.Add(pages, 1);
        foreach (var part in new View[] { bar, _header, _list, _cards, _empty, _pager })
        {
            _recent.Children.Add(part);
        }

        return _recent;
    }

    private void ShowAs(bool cards)
    {
        _cards.IsVisible = cards;
        _list.IsVisible = !cards;
        _asCards.Variant = cards ? ButtonVariant.Secondary : ButtonVariant.Ghost;
        _asList.Variant = cards ? ButtonVariant.Ghost : ButtonVariant.Secondary;
        ShowFiles();
    }

    private void ShowFiles()
    {
        // Chỉ dựng kiểu đang xem; kiểu kia để trống cho nhẹ, bấm đổi kiểu mới dựng.
        var files = _viewModel.Files;
        _list.Children.Clear();
        foreach (var file in _list.IsVisible ? files : [])
        {
            _list.Children.Add(FileRow(file));
        }

        _cards.SetTiles(_cards.IsVisible ? [.. files.Select(FileCard)] : []);
        _pager.IsVisible = _viewModel.PageCount > 1;
        _header.IsVisible = _list.IsVisible && files.Count > 0;
        _empty.IsVisible = files.Count == 0;
        _recent.IsVisible = _viewModel.HasRecent; // chưa mở file nào thì không bày ô tìm và các nút chưa dùng được
    }

    private View FileRow(RecentRow file)
    {
        var path = Muted(file.Path, 12);
        path.LineBreakMode = LineBreakMode.MiddleTruncation;
        var texts = new VerticalStackLayout
        {
            Spacing = 1,
            VerticalOptions = LayoutOptions.Center,
            Children = { new Label { Text = file.Name, FontSize = 14, FontFamily = ShadTheme.FontSemibold, LineBreakMode = LineBreakMode.MiddleTruncation }, path },
        };
        var name = new Grid { ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star)], ColumnSpacing = 12, BackgroundColor = Colors.Transparent };
        name.Add(Picture(file.Icon, 30), 0);
        name.Add(texts, 1);

        var (opened, size) = (Muted(file.OpenedText, 13), Muted(file.SizeText, 13));
        foreach (var cell in new View[] { name, opened, size }) // không gắn vào cả hàng: bấm menu không được làm mở file
        {
            OnTap(cell, () => _viewModel.OpenRecentCommand.Execute(file));
        }

        var row = Row(name, opened, size, MoreButton(file));
        row.HeightRequest = 56;
        var line = new BoxView { HeightRequest = ShadTheme.Hairline, VerticalOptions = LayoutOptions.End, InputTransparent = true };
        line.SetToken(BoxView.ColorProperty, ShadToken.Border);
        Grid.SetColumnSpan(line, 4);
        row.Add(line);
        OnHover(row, null);
        return row;
    }

    private View FileCard(RecentRow file)
    {
        var name = new Label { Text = file.Name, FontSize = 13, FontFamily = ShadTheme.FontSemibold, LineBreakMode = LineBreakMode.MiddleTruncation, HorizontalTextAlignment = TextAlignment.Center };
        var info = Muted(file.OpenedText, 12);
        info.HorizontalTextAlignment = TextAlignment.Center;
        var content = new VerticalStackLayout { Spacing = 6, VerticalOptions = LayoutOptions.Center, Children = { Picture(file.Icon, 44), name, info, } };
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
    }

    private static MenuEntry Entry(string text, string icon, Action run)
    {
        var entry = new MenuEntry { Text = text, Icon = icon };
        entry.Clicked += (_, _) => run();
        return entry;
    }

    // ---- Dùng chung ----

    private static Grid Row(View name, View opened, View size, View more)
    {
        var row = new Grid
        {
            ColumnDefinitions = [new(GridLength.Star), new(new GridLength(150)), new(new GridLength(110)), new(new GridLength(56))],
            ColumnSpacing = 8,
        };
        row.Add(name, 0);
        row.Add(opened, 1);
        row.Add(size, 2);
        row.Add(more, 3);
        return row;
    }

    private static Label HeaderText(string text) => new() { Text = text, FontSize = 13, FontFamily = ShadTheme.FontSemibold, VerticalOptions = LayoutOptions.Center };

    private static Label Muted(string text, double size)
    {
        var label = new Label { Text = text, FontSize = size, VerticalTextAlignment = TextAlignment.Center };
        label.SetToken(Label.TextColorProperty, ShadToken.MutedForeground);
        return label;
    }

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
        var border = new Border { Content = content, StrokeThickness = background is null ? 0 : ShadTheme.Hairline, StrokeShape = new RoundRectangle { CornerRadius = radius } };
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
}
