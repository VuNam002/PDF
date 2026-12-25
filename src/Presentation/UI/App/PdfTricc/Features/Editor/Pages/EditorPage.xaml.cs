using Microsoft.Maui.Controls.Shapes;
using PdfTricc.Features.Editor.Services;
using PdfTricc.Features.Editor.Views;
using PdfTricc.UI.Controls;
using PdfTricc.UI.Themes;

namespace PdfTricc.Features.Editor.Pages;

public partial class EditorPage : BaseView
{
    private static readonly int[] TextColors =
    [
        0x000000, 0x404040, 0x808080, 0xFFFFFF, 0xC00000, 0xFF0000,
        0xED7D31, 0xFFC000, 0x00B050, 0x006100, 0x0070C0, 0x002060,
    ];

    private static readonly int[] HighlightColors = [0xFFFF00, 0x92FF92, 0x8EEBFF, 0xFFB3DA, 0xFFD27F, 0xD9D9D9];

    private const string Symbols = "✓✔✗✘☐☑☒•◦▪■□●○★☆→←↑↓↔⇒⇔±×÷≠≤≥≈∞√∑∆π°²³½¼¾‰µΩαβγδφ©®™§¶₫€£¥–—…«»“”";

    private static readonly double[] ZoomChoices = [0.5, 0.75, 1, 1.25, 1.5, 2, 3, 4];

    private static readonly string[] DateFormats = ["dd/MM/yyyy", "'ngày' dd 'tháng' MM 'năm' yyyy", "dddd, dd/MM/yyyy", "dd/MM/yyyy HH:mm"];

    private static readonly System.Globalization.CultureInfo Vietnamese = System.Globalization.CultureInfo.GetCultureInfo("vi-VN");

    private readonly TextEditOverlay _textOverlay;
    private readonly SelectionOverlay _selectionOverlay;
    private readonly DocumentPanel _panel;

    private void OnFontListClosed(object? sender, EventArgs e) => ViewModel.ReturnToText();

    /// <summary>Hàng thẻ ở mép trên cửa sổ; phần bên phải nó dùng để kéo cửa sổ.</summary>
    public View TitleRow => TitleBarRow;

    public EditorPage(EditorPageViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = ViewModel = viewModel;
        Viewer.ZoomRequested += (_, zoomIn) => (zoomIn ? viewModel.ZoomInCommand : viewModel.ZoomOutCommand).Execute(null);
        viewModel.FitRequested += (_, wholePage) => Viewer.FitTo(wholePage);
        Thumbnails.MoveRequested += (_, position) => viewModel.MovePagesAsync(position).FireAndForget();
        _textOverlay = new TextEditOverlay(Viewer, viewModel);
        _selectionOverlay = new SelectionOverlay(Viewer, viewModel);
        _panel = new DocumentPanel(viewModel);
        SideHost.Children.Add(_panel);
        Finder.Attach(Viewer, viewModel);
        ColorPopover.PopoverContent = BuildColors(TextColors, null, value =>
        {
            ColorPopover.Close();
            ViewModel.TextStyle = ViewModel.TextStyle with { Color = value!.Value };
        });
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(EditorPageViewModel.Tool) or nameof(EditorPageViewModel.Editing) or nameof(EditorPageViewModel.Document) or nameof(EditorPageViewModel.Selection) or nameof(EditorPageViewModel.ToolHint))
            {
                HighlightTool();
            }
            else if (e.PropertyName == nameof(EditorPageViewModel.IsFinding) && viewModel.IsFinding)
            {
                Motion.Enter(Finder, fromY: -10);
            }
            else if (e.PropertyName == nameof(EditorPageViewModel.Side))
            {
                ShowSide();
            }
            else if (e.PropertyName == nameof(EditorPageViewModel.PageText) && !PageBox.IsFocused)
            {
                ShowPageNumber();
            }
        };
        Tabs.AddTab("Tệp", FileTab);
        Tabs.AddTab("Trang chủ", HomeTab);
        Tabs.AddTab("Chèn", InsertTab);
        Tabs.AddTab("Bố trí", LayoutTab);
        Tabs.AddTab("Trang", PagesTab);
        Tabs.AddTab("Xem", ViewTab);
        Tabs.Select(HomeTab);
        HighlightTool();
        ShowSide();
        ShowPageNumber();
    }

    private void ShowSide()
    {
        var side = ViewModel.Side;
        (PagesSide.IsActive, OutlineSide.IsActive, NotesSide.IsActive, FilesSide.IsActive) = (side == SidePanel.Pages, side == SidePanel.Outline, side == SidePanel.Notes, side == SidePanel.Files);
        Thumbnails.IsVisible = side == SidePanel.Pages;
        _panel.IsVisible = side is SidePanel.Outline or SidePanel.Notes or SidePanel.Files;
        if (Thumbnails.IsVisible)
        {
            Dispatcher.Dispatch(Thumbnails.ShowCurrent);
        }
    }

    private void ShowPageNumber() => PageBox.Text = $"{ViewModel.CurrentPage + 1}";

    private void OnPageTyped(object? sender, EventArgs e) => GoToTypedAsync().FireAndForget();

    private async Task GoToTypedAsync()
    {
        await ViewModel.GoToTypedAsync(PageBox.Text);
        ShowPageNumber();
        PageBox.Unfocus();
    }

    private void OnPageBoxLeft(object? sender, FocusEventArgs e) => ShowPageNumber();

    private void OnZoomMenu(object? sender, EventArgs e) => OpenMenu(sender,
    [
        ("Vừa bề ngang", () => ViewModel.FitWidthCommand.Execute(null)),
        ("Vừa cả trang", () => ViewModel.FitPageCommand.Execute(null)),
        .. ZoomChoices.Select(z => ($"{z * 100:0}%", (Action)(() => ViewModel.Zoom = z))),
    ]);

    private void OnAutoScroll(object? sender, EventArgs e) => OpenMenu(sender,
        ("Chậm", () => ViewModel.ScrollByItselfAsync(30).FireAndForget()),
        ("Vừa", () => ViewModel.ScrollByItselfAsync(70).FireAndForget()),
        ("Nhanh", () => ViewModel.ScrollByItselfAsync(160).FireAndForget()),
        ("Dừng", () => ViewModel.ScrollByItselfAsync(0).FireAndForget()));

    private void HighlightTool()
    {
        SelectTool.IsActive = ViewModel.Tool == EditorTool.Select && ViewModel.HasDocument;
        EditTextTool.IsActive = ViewModel.Tool == EditorTool.EditText;
        AddTextTool.IsActive = ViewModel.Tool == EditorTool.AddText;
        SignatureTool.IsActive = ViewModel.Tool == EditorTool.Signature;
        CoverTool.IsActive = ViewModel.Tool == EditorTool.Cover;
        RectangleTool.IsActive = ViewModel.Tool == EditorTool.Rectangle;
        EllipseTool.IsActive = ViewModel.Tool == EditorTool.Ellipse;
        PenTool.IsActive = ViewModel.Tool == EditorTool.Pen;
        LineTool.IsActive = ViewModel.Tool == EditorTool.Line;
        ArrowTool.IsActive = ViewModel.Tool == EditorTool.Arrow;
        TableTool.IsActive = ViewModel.Tool == EditorTool.Table;
        NoteTool.IsActive = ViewModel.Tool == EditorTool.Note;
        HandTool.IsActive = Viewer.IsPanning = ViewModel.Tool == EditorTool.Hand;
        CaptureTool.IsActive = ViewModel.Tool == EditorTool.Capture;
        QuickSelect.IsActive = SelectTool.IsActive;
        QuickNote.IsActive = NoteTool.IsActive;
        QuickPen.IsActive = PenTool.IsActive;
        QuickEdit.IsActive = EditTextTool.IsActive;
        QuickText.IsActive = AddTextTool.IsActive;
        QuickSign.IsActive = SignatureTool.IsActive;
        QuickHighlight.IsEnabled = ViewModel.HasSelectedText && ViewModel.CanEdit;
        var hint = ViewModel.ToolHint.Length > 0 && !ViewModel.IsEditingText;
        if (hint && !HintBar.IsVisible)
        {
            Motion.Enter(HintBar, fromY: -10);
        }

        HintBar.IsVisible = hint;

        // Phông chữ chỉ có tác dụng khi đang gõ, đang chọn chữ hoặc sắp gõ chữ mới.
        FontGroup.IsEnabled = ViewModel.CanFormat;
        FontGroup.InputTransparent = !ViewModel.CanFormat;
        FontGroup.Opacity = ViewModel.CanFormat ? 1 : 0.45;
    }

    /// <param name="none">Tên của lựa chọn không màu; null là không có lựa chọn đó.</param>
    private static VerticalStackLayout BuildColors(int[] values, string? none, Action<int?> pick)
    {
        var colors = new FlexLayout { Wrap = Microsoft.Maui.Layouts.FlexWrap.Wrap };
        foreach (var value in values)
        {
            var swatch = new Border
            {
                WidthRequest = 24,
                HeightRequest = 24,
                Margin = 3,
                StrokeThickness = 1,
                Stroke = ShadcnColors.Border,
                StrokeShape = new RoundRectangle { CornerRadius = 4 },
                BackgroundColor = Color.FromRgb(value >> 16 & 255, value >> 8 & 255, value & 255),
            };
            var tap = new TapGestureRecognizer();
            tap.Tapped += (_, _) => pick(value);
            swatch.GestureRecognizers.Add(tap);
            colors.Children.Add(swatch);
        }

        var panel = new VerticalStackLayout { Spacing = 8, Children = { colors } };
        if (none is not null)
        {
            var clear = new ShadButton { Text = none, Variant = ButtonVariant.Outline, Size = ButtonSize.Sm };
            clear.Clicked += (_, _) => pick(null);
            panel.Children.Add(clear);
        }

        return panel;
    }

    /// <summary>Mở một khung nhỏ ngay dưới nút bấm.</summary>
    private static void OpenPanel(object? button, double width, Func<Action, View> build)
    {
        OverlayHandle? handle = null;
        handle = Popover.ShowAt((View)button!, build(() => handle?.Close()), width);
    }

    private static void OpenColors(object? button, int[] values, string? none, Action<int?> pick) => OpenPanel(button, 218, close => BuildColors(values, none, value =>
    {
        close();
        pick(value);
    }));

    private static void OpenMenu(object? button, params (string Text, Action Run)[] items) => ShadMenu.Show(items.Select(i =>
    {
        var entry = new MenuEntry { Text = i.Text };
        entry.Clicked += (_, _) => i.Run();
        return entry;
    }).ToList(), new OverlayOptions { Anchor = (View)button!, Placement = OverlayPlacement.Bottom, Offset = 4 }, 260);

    private void OnHighlight(object? sender, EventArgs e) => OpenColors(sender, HighlightColors, "Bỏ tô sáng", color => ViewModel.HighlightAsync(color).FireAndForget());

    private void OnStrokeColor(object? sender, EventArgs e) => OpenColors(sender, TextColors, null, color => ViewModel.StrokeColor = color!.Value);

    private void OnFillColor(object? sender, EventArgs e) => OpenColors(sender, [.. TextColors, .. HighlightColors], "Không tô nền", color => ViewModel.FillColor = color);

    private void OnCase(object? sender, EventArgs e) => OpenMenu(sender,
        ("CHỮ HOA", () => ViewModel.ChangeCaseCommand.Execute("upper")),
        ("chữ thường", () => ViewModel.ChangeCaseCommand.Execute("lower")),
        ("Hoa đầu câu", () => ViewModel.ChangeCaseCommand.Execute("sentence")),
        ("Hoa Đầu Mỗi Từ", () => ViewModel.ChangeCaseCommand.Execute("title")));

    private void OnDate(object? sender, EventArgs e) => OpenMenu(sender, [.. DateFormats.Select(f => (DateTime.Now.ToString(f, Vietnamese), (Action)(() => ViewModel.InsertDateCommand.Execute(f))))]);

    private void OnSymbol(object? sender, EventArgs e) => OpenPanel(sender, 330, close =>
    {
        var symbols = new FlexLayout { Wrap = Microsoft.Maui.Layouts.FlexWrap.Wrap };
        foreach (var symbol in Symbols)
        {
            var button = new RibbonButton { Text = $"{symbol}", FontSize = 16, WidthRequest = 30, HeightRequest = 30, Padding = 0, FontFamily = "Segoe UI Symbol" }; // font mặc định vẽ ✔ ☑ thành hình màu
            button.Clicked += (_, _) =>
            {
                close();
                ViewModel.Insert($"{symbol}");
            };
            symbols.Children.Add(button);
        }

        return symbols;
    });

    public EditorPageViewModel ViewModel { get; }

    private void OnDragOver(object? sender, DragEventArgs e) => FileDrop.Accept(e);

    private void OnDrop(object? sender, DropEventArgs e) => FileDrop.OpenAsync(e, ViewModel.OpenFileAsync).FireAndForget();
}
