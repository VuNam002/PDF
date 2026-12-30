using Microsoft.Maui.Controls.Shapes;
using PdfTricc.Application.Common.Models;
using PdfTricc.Features.Editor.Services;
using PdfTricc.Features.Editor.Views;
using PdfTricc.UI.Controls;
using PdfTricc.UI.Themes;

namespace PdfTricc.Features.Conversion.Pages;

/// <summary>Màn chuyển đổi hàng loạt: công cụ bên trái, danh sách file ở giữa, loại file ra và nơi lưu ở dưới.</summary>
public sealed class ConvertPage : BaseView
{
    private const double SideWidth = 230;
    private const double RangeWidth = 176;
    private const int Radius = 6; // góc vuông hơi bo như shadcn, khớp với ô nhập và ô chọn
    private const double Roomy = 900; // hẹp hơn thì tự thu thanh bên, nhường chỗ cho danh sách

    private readonly ConvertPageViewModel _viewModel;
    private readonly View _side;
    private readonly ColumnDefinition _sideColumn = new(new GridLength(SideWidth));
    private readonly List<(ConvertTool Tool, SideItem Row)> _tools = [];
    private readonly Label _title = new() { FontSize = 18, FontFamily = ShadTheme.FontSemibold, VerticalOptions = LayoutOptions.Center, LineBreakMode = LineBreakMode.TailTruncation };
    private readonly Label _emptyTitle = new() { FontSize = 16, FontFamily = ShadTheme.FontSemibold, HorizontalOptions = LayoutOptions.Center };
    private readonly Label _emptyHint = Muted(string.Empty, 13);
    private readonly View _empty;
    private readonly View _table;
    private readonly View _topButtons;
    private readonly CollectionView _list = new() { SelectionMode = SelectionMode.None };
    private readonly ShadCheckbox _all = CheckBox();
    private readonly Label _pagesHeader = Header("Số trang");
    private readonly Label _rangeHeader = Header("Khoảng trang");
    private readonly Select _format = new();
    private readonly Select _dpi = FormDialog.Choice(1, "Xem trên màn hình (96 dpi)", "Vừa (150 dpi)", "In ấn (300 dpi)");
    private readonly View _dpiField;
    private readonly Select _ocr = FormDialog.Choice(0, "Tiếng Việt (có lẫn tiếng Anh)", "Chỉ tiếng Anh", "Không nhận dạng");
    private readonly View _ocrField;
    private readonly Select _folder = new();
    private readonly ShadButton _convert = new() { HeightRequest = 36, CornerRadius = Radius, WidthRequest = 150, VerticalOptions = LayoutOptions.End };
    private readonly Label _progress = Muted(string.Empty, 12);
    private bool _isUpdating;
    private bool? _wasRoomy;

    public ConvertPage(ConvertPageViewModel viewModel)
    {
        BindingContext = _viewModel = viewModel;
        _side = BuildSide();
        _empty = BuildEmpty();
        _table = BuildTable();
        _topButtons = BuildTopButtons();
        _dpiField = Field("Độ nét", _dpi);
        _ocrField = Field("Nhận dạng chữ (OCR)", _ocr);
        ToolTipProperties.SetText(_ocr, "Đọc chữ trong ảnh để tìm và chép được trong file PDF.");

        var body = new Grid { RowDefinitions = [new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto)] };
        body.Add(BuildTop(), 0, 0);
        body.Add(_empty, 0, 1);
        body.Add(_table, 0, 1);
        body.Add(BuildBottom(), 0, 2);

        var page = new Grid { ColumnDefinitions = [_sideColumn, new(GridLength.Star)], BackgroundColor = Colors.Transparent };
        page.Add(_side, 0);
        page.Add(body, 1);
        var drop = new DropGestureRecognizer { AllowDrop = true };
        drop.DragOver += (_, e) => FileDrop.Accept(e);
        drop.Drop += (_, e) => FileDrop.OpenAsync(e, viewModel.AddAsync).FireAndForget();
        page.GestureRecognizers.Add(drop);
        Content = page;

        SizeChanged += (_, _) =>
        {
            var roomy = Width >= Roomy;
            if (Width > 0 && roomy != _wasRoomy)
            {
                _wasRoomy = roomy;
                ShowSide(roomy);
            }
        };
        _all.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShadCheckbox.IsChecked) && !_isUpdating)
            {
                viewModel.AllChecked = _all.IsChecked;
            }
        };
        _format.SelectedIndexChanged += (_, _) =>
        {
            if (!_isUpdating && _format.SelectedIndex >= 0)
            {
                viewModel.Tool.Format = viewModel.Tool.Formats[_format.SelectedIndex];
            }
        };
        _dpi.SelectedIndexChanged += (_, _) => viewModel.Dpi = ConvertPageViewModel.Sharpness[Math.Max(0, _dpi.SelectedIndex)];
        _ocr.SelectedIndexChanged += (_, _) => viewModel.Ocr = _ocr.SelectedIndex switch { 1 => OcrLanguage.English, 2 => null, _ => OcrLanguage.Vietnamese };
        _folder.SelectedIndexChanged += (_, _) => PickFolderAsync().FireAndForget();
        _convert.Clicked += (_, _) =>
        {
            if (viewModel.IsBusy)
            {
                viewModel.Stop();
            }
            else
            {
                viewModel.ConvertAsync().FireAndForget();
            }
        };
        viewModel.ListChanged += (_, _) => UpdateList();
        viewModel.PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(ConvertPageViewModel.Tool):
                    ShowTool();
                    break;
                case nameof(ConvertPageViewModel.IsBusy) or nameof(ConvertPageViewModel.Progress):
                    UpdateConvert();
                    break;
            }
        };
        ShowFolders();
        ShowTool();
    }

    // ---- Thanh bên ----

    private View BuildSide()
    {
        var groups = new VerticalStackLayout { Spacing = 16, Padding = new Thickness(10, 14) };
        AddGroup("Chuyển từ PDF", _viewModel.Tools.Where(t => t.IsFromPdf).Select(ToolRow));
        AddGroup("Chuyển sang PDF", _viewModel.Tools.Where(t => !t.IsFromPdf).Select(ToolRow));

        AddGroup("Công cụ khác",
        [
            new SideItem(LucideIcons.Combine, "Ghép PDF", () => _viewModel.EditAsync(OrganizeMode.Merge).FireAndForget(), "Chọn một file, rồi ghép thêm file vào chỗ cần trong màn chỉnh sửa"),
            new SideItem(LucideIcons.Scissors, "Tách PDF", () => _viewModel.EditAsync(OrganizeMode.Split).FireAndForget(), "Chọn một file, rồi bấm vào chỗ cần cắt trong màn chỉnh sửa"),
        ]);

        var line = new BoxView { WidthRequest = ShadTheme.Hairline, HorizontalOptions = LayoutOptions.End, InputTransparent = true };
        line.SetToken(BoxView.ColorProperty, ShadToken.Border);
        var side = new Grid { Children = { new ScrollView { Content = groups }, line } };
        side.SetToken(BackgroundColorProperty, ShadToken.Card);
        return side;

        void AddGroup(string title, IEnumerable<View> rows)
        {
            var list = new VerticalStackLayout { Spacing = 2 };
            foreach (var row in rows)
            {
                list.Children.Add(row);
            }

            var arrow = new ShadIcon { Glyph = LucideIcons.ChevronDown, Size = 14, Token = ShadToken.MutedForeground };
            var name = Muted(title, 12);
            name.FontFamily = ShadTheme.FontSemibold;
            var head = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)], Padding = new Thickness(8, 6), BackgroundColor = Colors.Transparent };
            head.Add(name, 0);
            head.Add(arrow, 1);
            OnTap(head, () =>
            {
                list.IsVisible = !list.IsVisible;
                arrow.Glyph = list.IsVisible ? LucideIcons.ChevronDown : LucideIcons.ChevronRight;
            });
            groups.Children.Add(new VerticalStackLayout { Spacing = 2, Children = { head, list } });
        }
    }

    private View ToolRow(ConvertTool tool)
    {
        var row = new SideItem(Glyph(tool.Kind), tool.Title, () => _viewModel.Tool = tool, null);
        _tools.Add((tool, row));
        return row;
    }

    private static string Glyph(ConvertKind kind) => kind switch
    {
        ConvertKind.PdfToWord or ConvertKind.WordToPdf => LucideIcons.FileText,
        ConvertKind.PdfToExcel or ConvertKind.ExcelToPdf => LucideIcons.FileSpreadsheet,
        ConvertKind.PdfToImages or ConvertKind.PicturesToPdf => LucideIcons.FileImage,
        ConvertKind.PowerPointToPdf => LucideIcons.Presentation,
        ConvertKind.PdfToSearchable or ConvertKind.PdfToEditable => LucideIcons.ScanText,
        _ => LucideIcons.FileType,
    };

    private void ShowSide(bool show)
    {
        _side.IsVisible = show;
        _sideColumn.Width = new GridLength(show ? SideWidth : 0);
    }

    // ---- Hàng trên ----

    private View BuildTop()
    {
        var toggle = IconButton(LucideIcons.PanelLeft, "Ẩn hoặc hiện danh sách công cụ");
        toggle.Clicked += (_, _) => ShowSide(!_side.IsVisible);
        var top = new Grid { ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 8, Padding = new Thickness(20, 14, 24, 14), MinimumHeightRequest = 68 };
        top.Add(toggle, 0);
        top.Add(_title, 1);
        top.Add(_topButtons, 2);
        return top;
    }

    private View BuildTopButtons()
    {
        var clear = TextButton(LucideIcons.ListX, "Xoá danh sách", ButtonVariant.Ghost);
        ToolTipProperties.SetText(clear, "Chỉ bỏ khỏi danh sách, file vẫn còn trên máy");
        clear.Clicked += (_, _) => _viewModel.Clear();
        return new HorizontalStackLayout { Spacing = 8, VerticalOptions = LayoutOptions.Center, Children = { clear, AddFolderButton(), AddFilesButton() } };
    }

    private ShadButton AddFilesButton()
    {
        var button = TextButton(LucideIcons.FilePlus, "Thêm file", ButtonVariant.Default);
        button.Clicked += (_, _) => _viewModel.PickFilesAsync().FireAndForget();
        return button;
    }

    private ShadButton AddFolderButton()
    {
        var button = TextButton(LucideIcons.FolderPlus, "Thêm thư mục", ButtonVariant.Outline);
        ToolTipProperties.SetText(button, "Thêm mọi file phù hợp nằm ngay trong thư mục, không tính thư mục con");
        button.Clicked += (_, _) => _viewModel.PickFolderAsync().FireAndForget();
        return button;
    }

    // ---- Danh sách ----

    private View BuildEmpty()
    {
        var tile = new Border
        {
            WidthRequest = 48, HeightRequest = 48, StrokeThickness = ShadTheme.Hairline, HorizontalOptions = LayoutOptions.Center,
            StrokeShape = new RoundRectangle { CornerRadius = 8 },
            Content = new ShadIcon { Glyph = LucideIcons.Upload, Size = 22, HorizontalOptions = LayoutOptions.Center },
        };
        tile.SetToken(BackgroundColorProperty, ShadToken.Muted);
        tile.SetTokenBrush(Border.StrokeProperty, ShadToken.Border);
        _emptyHint.HorizontalOptions = LayoutOptions.Center;
        var buttons = new HorizontalStackLayout { Spacing = 8, Margin = new Thickness(0, 12, 0, 0), HorizontalOptions = LayoutOptions.Center, Children = { AddFilesButton(), AddFolderButton() } };
        var box = new Border
        {
            Margin = new Thickness(24, 0, 24, 20),
            StrokeThickness = ShadTheme.Hairline,
            StrokeDashArray = [5, 4],
            StrokeShape = new RoundRectangle { CornerRadius = 8 },
            Content = new VerticalStackLayout { Spacing = 8, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center, Children = { tile, _emptyTitle, _emptyHint, buttons } },
        };
        box.SetToken(BackgroundColorProperty, ShadToken.Card);
        box.SetTokenBrush(Border.StrokeProperty, ShadToken.Input);
        return box;
    }

    private View BuildTable()
    {
        _all.TranslationX = 6; // ô của Windows ở đầu bảng nằm lệch trái chừng này so với ô trong danh sách
        var actions = Header("Thao tác");
        (actions.HorizontalOptions, actions.Margin) = (LayoutOptions.End, new Thickness(0, 0, 12, 0));
        var header = Row(_all, Header("Tên file"), _pagesHeader, _rangeHeader, Header("Trạng thái"), actions);
        header.HeightRequest = 40;
        header.Add(RowLine());
        _list.ItemTemplate = new DataTemplate(BuildRow);
        var table = new Grid { RowDefinitions = [new(GridLength.Auto), new(GridLength.Star)] };
        table.Add(header, 0, 0);
        table.Add(_list, 0, 1);
        var box = new Border { Margin = new Thickness(24, 0, 24, 20), StrokeThickness = ShadTheme.Hairline, StrokeShape = new RoundRectangle { CornerRadius = 8 }, Content = table };
        box.SetToken(BackgroundColorProperty, ShadToken.Card);
        box.SetTokenBrush(Border.StrokeProperty, ShadToken.Border);
        return box;
    }

    private View BuildRow()
    {
        var check = CheckBox();
        check.SetBinding(ShadCheckbox.IsCheckedProperty, nameof(ConvertItem.IsChecked), BindingMode.TwoWay);
        check.SetBinding(IsEnabledProperty, nameof(ConvertItem.IsIdle));

        var name = new Label { FontSize = 14, LineBreakMode = LineBreakMode.MiddleTruncation, VerticalOptions = LayoutOptions.Center };
        name.SetBinding(Label.TextProperty, nameof(ConvertItem.Name));
        name.SetBinding(ToolTipProperties.TextProperty, nameof(ConvertItem.Path));

        var pages = new Label { FontSize = 14, VerticalOptions = LayoutOptions.Center };
        pages.SetBinding(Label.TextProperty, nameof(ConvertItem.PagesText));

        var range = new HorizontalStackLayout { Spacing = 6, VerticalOptions = LayoutOptions.Center, Children = { PageInput(nameof(ConvertItem.From), "Từ trang"), Muted("đến", 13), PageInput(nameof(ConvertItem.To), "Đến trang") } };
        range.SetBinding(IsEnabledProperty, nameof(ConvertItem.IsIdle));

        var icon = new Label { FontFamily = ShadTheme.FontIcon, FontSize = 16, Margin = new Thickness(0, 0, 6, 0), VerticalOptions = LayoutOptions.Center };
        icon.SetBinding(Label.TextProperty, nameof(ConvertItem.StatusIcon));
        icon.SetBinding(Label.TextColorProperty, nameof(ConvertItem.StatusColor));
        var text = new Label { FontSize = 13, MaxLines = 2, LineBreakMode = LineBreakMode.TailTruncation, VerticalOptions = LayoutOptions.Center };
        text.SetBinding(Label.TextProperty, nameof(ConvertItem.StatusText));
        text.SetBinding(ToolTipProperties.TextProperty, nameof(ConvertItem.StatusText));
        var status = new Grid { ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star)] };
        status.Add(icon, 0);
        status.Add(text, 1);

        var actions = new HorizontalStackLayout
        {
            HorizontalOptions = LayoutOptions.End,
            Margin = new Thickness(0, 0, 4, 0),
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                Action(LucideIcons.LockKeyhole, "Nhập mật khẩu", nameof(ConvertItem.IsLocked), IsVisibleProperty, i => _viewModel.UnlockAsync(i).FireAndForget()),
                Action(LucideIcons.ExternalLink, "Mở kết quả", nameof(ConvertItem.IsDone), IsVisibleProperty, i => _viewModel.OpenOutputAsync(i).FireAndForget()),
                Action(LucideIcons.FolderOpen, "Mở thư mục chứa kết quả", nameof(ConvertItem.IsDone), IsVisibleProperty, _viewModel.ShowOutput),
                Action(LucideIcons.Trash2, "Bỏ khỏi danh sách", nameof(ConvertItem.IsIdle), IsEnabledProperty, _viewModel.Remove),
            },
        };

        var row = Row(check, name, pages, range, status, actions);
        row.HeightRequest = 52;
        pages.IsVisible = range.IsVisible = _viewModel.Tool.IsFromPdf;
        row.Add(RowLine());
        return row;
    }

    private static BoxView RowLine()
    {
        var line = new BoxView { HeightRequest = ShadTheme.Hairline, VerticalOptions = LayoutOptions.End, InputTransparent = true };
        line.SetToken(BoxView.ColorProperty, ShadToken.Border);
        Grid.SetColumnSpan(line, 6);
        return line;
    }

    private static ShadCheckbox CheckBox() => new() { WidthRequest = 36, HorizontalOptions = LayoutOptions.Center };

    private static Input PageInput(string property, string tip)
    {
        var input = new Input { WidthRequest = 64, HeightRequest = 32, MinimumHeightRequest = 32, FontSize = 13, HorizontalTextAlignment = TextAlignment.Center, Keyboard = Keyboard.Numeric, MaxLength = 6 };
        input.SetBinding(Entry.TextProperty, property, BindingMode.TwoWay);
        ToolTipProperties.SetText(input, tip);
        SemanticProperties.SetDescription(input, tip);
        return input;
    }

    private static ShadButton Action(string icon, string tip, string state, BindableProperty shows, Action<ConvertItem> run)
    {
        var button = IconButton(icon, tip);
        button.SetBinding(shows, state);
        button.Clicked += (_, _) =>
        {
            if (button.BindingContext is ConvertItem item)
            {
                run(item);
            }
        };
        return button;
    }

    private Grid Row(View check, View name, View pages, View range, View status, View actions)
    {
        // Office chỉ chuyển cả file, nên không có số trang và khoảng trang; bỏ hai cột đó đi.
        var fromPdf = _viewModel.Tool.IsFromPdf;
        var row = new Grid
        {
            ColumnDefinitions =
            [
                new(new GridLength(44)), new(new GridLength(3, GridUnitType.Star)), new(new GridLength(fromPdf ? 70 : 0)), new(new GridLength(fromPdf ? RangeWidth : 0)),
                new(new GridLength(2.4, GridUnitType.Star)), new(new GridLength(112)),
            ],
            ColumnSpacing = 8,
        };
        var cells = new[] { check, name, pages, range, status, actions };
        for (var i = 0; i < cells.Length; i++)
        {
            row.Add(cells[i], i);
        }

        return row;
    }

    // ---- Hàng dưới ----

    private View BuildBottom()
    {
        _progress.HorizontalOptions = LayoutOptions.Center;
        var bottom = new Grid
        {
            ColumnDefinitions = [new(GridLength.Star), new(GridLength.Star), new(GridLength.Star), new(GridLength.Auto)],
            ColumnSpacing = 16,
            Padding = new Thickness(24, 16, 24, 20),
        };
        bottom.Add(Field("Lưu thành", _format), 0);
        bottom.Add(Field("Thư mục xuất", _folder), 1);
        bottom.Add(_dpiField, 2);
        bottom.Add(_ocrField, 2);
        bottom.Add(new VerticalStackLayout { Spacing = 4, VerticalOptions = LayoutOptions.End, WidthRequest = 170, Children = { _progress, _convert } }, 3);
        var line = new BoxView { HeightRequest = ShadTheme.Hairline, VerticalOptions = LayoutOptions.Start, InputTransparent = true };
        line.SetToken(BoxView.ColorProperty, ShadToken.Border);
        var box = new Grid { Children = { bottom, line } };
        box.SetToken(BackgroundColorProperty, ShadToken.Card);
        return box;
    }

    private static View Field(string label, View input) => new VerticalStackLayout
    {
        Spacing = 6, VerticalOptions = LayoutOptions.End, Children = { new Label { Text = label, FontSize = 13 }, input },
    };

    private void ShowFolders()
    {
        _isUpdating = true;
        List<string> items = ["Cùng thư mục với file gốc"];
        if (_viewModel.OutputFolder is { } folder)
        {
            items.Add(folder);
        }

        items.Add("Chọn thư mục khác…");
        Fill(_folder, items, items.Count - 2);
        ToolTipProperties.SetText(_folder, items[^2]);
        _isUpdating = false;
    }

    private async Task PickFolderAsync()
    {
        if (_isUpdating || _folder.SelectedIndex < 0)
        {
            return;
        }

        if (_folder.SelectedIndex == 0)
        {
            _viewModel.OutputFolder = null;
        }
        else if (_folder.SelectedIndex == _folder.ItemsSource.Count - 1)
        {
            _viewModel.OutputFolder = await FolderDialog.ShowAsync() ?? _viewModel.OutputFolder;
        }

        Dispatcher.Dispatch(ShowFolders); // đang ở trong sự kiện của ô chọn, chưa thay danh sách của nó được
    }

    // ---- Cập nhật ----

    private void ShowTool()
    {
        var tool = _viewModel.Tool;
        _title.Text = tool.Title;
        _emptyTitle.Text = tool.IsFromPdf ? "Thêm file PDF cần chuyển" : $"Thêm file {tool.Title.Split(' ')[0].Replace("Ảnh", "ảnh")} cần chuyển";
        _emptyHint.Text = $"Kéo thả file hoặc thư mục vào đây ({string.Join(", ", tool.Inputs)})";
        _tools.ForEach(t => t.Row.IsSelected = t.Tool == tool);
        _isUpdating = true;
        Fill(_format, tool.Formats.Select(f => f.Name).ToList(), Array.IndexOf(tool.Formats, tool.Format));
        _isUpdating = false;
        _dpiField.IsVisible = tool.Kind == ConvertKind.PdfToImages;
        _ocrField.IsVisible = tool.Kind is ConvertKind.PicturesToPdf or ConvertKind.PdfToSearchable or ConvertKind.PdfToWord or ConvertKind.PdfToEditable;

        var fromPdf = tool.IsFromPdf;
        _pagesHeader.IsVisible = _rangeHeader.IsVisible = fromPdf;
        var columns = ((Grid)_pagesHeader.Parent).ColumnDefinitions;
        (columns[2].Width, columns[3].Width) = (new GridLength(fromPdf ? 70 : 0), new GridLength(fromPdf ? RangeWidth : 0));
        _list.ItemsSource = null;
        _list.ItemTemplate = new DataTemplate(BuildRow); // số cột đổi theo công cụ
        _list.ItemsSource = tool.Items;
        UpdateList();
    }

    private void UpdateList()
    {
        _isUpdating = true;
        _all.IsChecked = _viewModel.AllChecked;
        _isUpdating = false;
        var any = _viewModel.Items.Count > 0;
        (_table.IsVisible, _topButtons.IsVisible, _empty.IsVisible) = (any, any, !any);
        UpdateConvert();
    }

    private void UpdateConvert()
    {
        var busy = _viewModel.IsBusy;
        _convert.Text = busy ? "Dừng" : "Chuyển đổi";
        _convert.Variant = busy ? ButtonVariant.Outline : ButtonVariant.Default;
        SetIcon(_convert, busy ? LucideIcons.CircleStop : LucideIcons.RefreshCw);
        _convert.IsEnabled = busy || _viewModel.CanConvert;
        _progress.Text = _viewModel.Progress;
        _progress.IsVisible = busy;
    }

    // ---- Dùng chung ----

    private static void Fill(Select select, List<string> items, int selected)
    {
        select.SelectedIndex = -1; // danh sách mới ngắn hơn mà còn giữ chỗ chọn cũ thì ô của Windows làm sập phần mềm
        select.ItemsSource = items;
        select.SelectedIndex = selected;
    }

    private static Label Header(string text)
    {
        var label = Muted(text, 13);
        label.FontFamily = ShadTheme.FontSemibold;
        return label;
    }

    private static Label Muted(string text, double size)
    {
        var label = new Label { Text = text, FontSize = size, VerticalOptions = LayoutOptions.Center };
        label.SetToken(Label.TextColorProperty, ShadToken.MutedForeground);
        return label;
    }

    private static ShadButton TextButton(string icon, string text, ButtonVariant variant)
    {
        var button = new ShadButton { Text = text, Variant = variant, HeightRequest = 36, CornerRadius = Radius, Padding = new Thickness(14, 0) };
        SetIcon(button, icon);
        return button;
    }

    private static void SetIcon(ShadButton button, string icon)
    {
        var image = new FontImageSource { FontFamily = ShadTheme.FontIcon, Glyph = icon, Size = 16 };
        image.SetToken(FontImageSource.ColorProperty, button.Variant == ButtonVariant.Default ? ShadToken.PrimaryForeground : ShadToken.Foreground);
        (button.ImageSource, button.ContentLayout) = (image, new Button.ButtonContentLayout(Button.ButtonContentLayout.ImagePosition.Left, 8));
    }

    private static ShadButton IconButton(string icon, string tip)
    {
        var button = new ShadButton
        {
            Text = icon, FontFamily = ShadTheme.FontIcon, FontSize = 16, Variant = ButtonVariant.Ghost,
            WidthRequest = 34, HeightRequest = 34, MinimumHeightRequest = 34, CornerRadius = Radius, Padding = 0,
        };
        ToolTipProperties.SetText(button, tip);
        SemanticProperties.SetDescription(button, tip);
        return button;
    }

    private static void OnTap(View view, Action action)
    {
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) => action();
        view.GestureRecognizers.Add(tap);
    }

    /// <summary>Một dòng ở thanh bên: biểu tượng nét mảnh, sáng lên khi đang chọn.</summary>
    private sealed class SideItem : Border
    {
        private readonly ShadIcon _icon;
        private readonly Label _text;
        private bool _hover;
        private bool _isSelected;

        public SideItem(string icon, string text, Action action, string? tip)
        {
            _icon = new ShadIcon { Glyph = icon, Size = 16 };
            _text = new Label { Text = text, FontSize = 14, VerticalOptions = LayoutOptions.Center };
            (StrokeThickness, StrokeShape, Padding, HeightRequest) = (0, new RoundRectangle { CornerRadius = Radius }, new Thickness(10, 0), 36);
            Content = new HorizontalStackLayout { Spacing = 10, Children = { _icon, _text } };
            var pointer = new PointerGestureRecognizer();
            pointer.PointerEntered += (_, _) => Hover(true);
            pointer.PointerExited += (_, _) => Hover(false);
            GestureRecognizers.Add(pointer);
            OnTap(this, action);
            if (tip is not null)
            {
                ToolTipProperties.SetText(this, tip);
            }

            Paint();
        }

        public bool IsSelected
        {
            set
            {
                _isSelected = value;
                Paint();
            }
        }

        private void Hover(bool hover)
        {
            _hover = hover;
            Paint();
        }

        private void Paint()
        {
            _icon.Token = _isSelected ? ShadToken.AccentForeground : ShadToken.MutedForeground;
            _text.SetToken(Label.TextColorProperty, _isSelected ? ShadToken.AccentForeground : ShadToken.Foreground);
            _text.FontFamily = _isSelected ? ShadTheme.FontSemibold : ShadTheme.FontRegular;
            if (_isSelected || _hover)
            {
                this.SetToken(BackgroundColorProperty, _isSelected ? ShadToken.Accent : ShadToken.Hover);
            }
            else
            {
                this.SetTransparent(BackgroundColorProperty);
            }
        }
    }
}
