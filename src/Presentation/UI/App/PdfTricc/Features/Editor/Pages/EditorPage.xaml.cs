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
    private readonly PdfTricc.Features.AiChat.Views.ChatPanel _chatPanel;
    private const string QuickBarKey = "thu-gon-thanh-nhanh";
    private const double QuickCircle = 48; // một nút tròn cùng lề và viền của thanh

    private bool _isQuickBarFolded = Preferences.Default.Get(QuickBarKey, false);
    private View? _shownSide; // khung bên trái đang mở, null là đang đóng

    private void OnFontListClosed(object? sender, EventArgs e) => ViewModel.ReturnToText();

    public EditorPage(EditorPageViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = ViewModel = viewModel;
        Viewer.ZoomRequested += (_, zoomIn) => (zoomIn ? viewModel.ZoomInCommand : viewModel.ZoomOutCommand).Execute(null);
        viewModel.FitRequested += (_, wholePage) => Viewer.FitTo(wholePage);
        Thumbnails.MovePages = viewModel.MovePagesAsync;
        _textOverlay = new TextEditOverlay(Viewer, viewModel);
        _selectionOverlay = new SelectionOverlay(Viewer, viewModel);
        _panel = new DocumentPanel(viewModel);
        SideHost.Children.Add(_panel);
        _chatPanel = new PdfTricc.Features.AiChat.Views.ChatPanel(viewModel.Chat);
        _chatPanel.CloseRequested += (_, _) => CollapseChat();
        _chatPanel.CollapseRequested += (_, _) => CollapseChat();
        ChatFloat.Content = _chatPanel;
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
            else if (e.PropertyName == nameof(EditorPageViewModel.Organize))
            {
                ShowOrganize();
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
        QuickRail.IsVisible = !_isQuickBarFolded;
        QuickBar.HeightRequest = _isQuickBarFolded ? QuickCircle : -1;
        Viewer.SizeChanged += (_, _) => PlaceQuickBar();
        HookQuickDrag();
        ShowSide();
        ShowPageNumber();
    }

    private OrganizeView? _organize;
    private WordView? _word;

    private T AddOver<T>(T view) where T : View
    {
        OrganizeHost.Children.Add(view);
        return view;
    }

    private void ShowOrganize()
    {
        var open = ViewModel.Organize != OrganizeMode.None;
        if (ViewModel.IsConvertingWord)
        {
            _word ??= AddOver(new WordView(ViewModel));
            Tabs.Select(FileTab);
        }
        else if (open)
        {
            _organize ??= AddOver(new OrganizeView(ViewModel));
            Tabs.Select(PagesTab); // các nút xoay, xoá, nhân đôi trang nằm ở đây
        }

        OrganizeHost.IsVisible = open;
    }

    private double QuickBarFull => QuickCircle + 2 + QuickRail.Measure(double.PositiveInfinity, double.PositiveInfinity).Request.Height;

    private async Task FoldQuickBarAsync(bool fold)
    {
        _isQuickBarFolded = fold;
        Preferences.Default.Set(QuickBarKey, fold);
        ShowQuickToggle();
        var from = QuickBar.Height;
        QuickRail.IsVisible = true;
        var full = QuickBarFull;
        var top = QuickBar.Margin.Top + QuickBar.TranslationY;
        PlaceQuickBar();
        Motion.SettleAsync(QuickBar, 0, top - QuickBar.Margin.Top).FireAndForget(); // ô tròn ở gần đáy thì thanh mở ra phải nhích lên
        Motion.Fade(QuickRail, show: !fold);
        if (await Motion.ResizeAsync(QuickBar, from, fold ? QuickCircle : full))
        {
            QuickRail.IsVisible = !fold; // phần bị che vẫn nhận chuột nên phải ẩn hẳn
        }
    }

    private void ShowQuickToggle()
    {
        RibbonButton[] tools = [QuickSelect, QuickNote, QuickPen, QuickEdit, QuickText, QuickSign];
        QuickToggle.Icon = _isQuickBarFolded ? tools.FirstOrDefault(t => t.IsActive)?.Icon ?? LucideIcons.ChevronDown : LucideIcons.ChevronUp;
        QuickToggle.IsActive = _isQuickBarFolded;
        ToolTipProperties.SetText(QuickToggle, _isQuickBarFolded ? "Bấm để mở thanh công cụ, giữ và kéo để di chuyển" : "Thu gọn");
    }

    private void ShowSide()
    {
        var side = ViewModel.Side;
        (PagesSide.IsActive, OutlineSide.IsActive, NotesSide.IsActive, FilesSide.IsActive) = (side == SidePanel.Pages, side == SidePanel.Outline, side == SidePanel.Notes, side == SidePanel.Files);
        SlideSideAsync(side switch { SidePanel.Pages => Thumbnails, SidePanel.None or SidePanel.Chat => null, _ => _panel }).FireAndForget();
        if (side == SidePanel.Pages)
        {
            Dispatcher.Dispatch(Thumbnails.ShowCurrent);
        }
    }

    // Chat AI là cửa sổ nổi riêng bên phải; nút tròn là trạng thái thu gọn.
    private void OnOpenChat(object? sender, EventArgs e) => OpenChat();

    private void OpenChat()
    {
        ChatBubble.IsVisible = false;
        ChatDock.IsVisible = true;
        Motion.Enter(ChatDock, fromX: 24);
        ViewModel.Chat.RefreshReadyAsync().FireAndForget();
        ViewModel.Chat.RestoreAsync().FireAndForget();
    }

    private void CollapseChat()
    {
        ChatDock.IsVisible = false;
        ChatBubble.IsVisible = true;
    }

    /// <summary>
    /// Khung bên trái trượt ra, vào từ sau cột nút. Bố cục đổi ngay một lần tới chỗ cuối rồi mọi thứ mới trượt từ chỗ cũ tới,
    /// nên không phải dàn lại trang ở từng khung hình.
    /// </summary>
    private async Task SlideSideAsync(View? next)
    {
        var (old, first) = (_shownSide, !SideHost.IsLoaded);
        if (next == old && !first)
        {
            return;
        }

        _shownSide = next;
        var change = (next?.WidthRequest ?? 0) - (old?.WidthRequest ?? 0);
        if (next is null)
        {
            Grid.SetColumn(SideHost, 2); // nhường chỗ cho trang, còn khung nằm đè lên trong lúc trượt đi
        }
        else
        {
            var isClosing = Grid.GetColumn(SideHost) == 2;
            Grid.SetColumn(SideHost, 1);
            (Thumbnails.IsVisible, _panel.IsVisible) = (next == Thumbnails, next == _panel);
            if (old is null && !isClosing)
            {
                SideHost.TranslationX = -change;
            }
            else if (old is not null)
            {
                SideHost.TranslationX = Math.Min(0, SideHost.TranslationX - change);
                Motion.Enter(next);
            }
        }

        if (first)
        {
            SideHost.TranslationX = 0;
            return;
        }

        Motion.SlideAsync(Viewer, Viewer.TranslationX - change / 2).FireAndForget(); // trang nằm giữa vùng xem nên chỉ lệch một nửa
        Motion.SlideAsync(QuickBar, QuickBar.TranslationX - change * (1 - Math.Max(0, _quickSpot.X))).FireAndForget();
        if (await Motion.SlideAsync(SideHost, SideHost.TranslationX, next is null ? change : 0) && next is null && _shownSide is null)
        {
            Thumbnails.IsVisible = _panel.IsVisible = false;
            Grid.SetColumn(SideHost, 1);
            SideHost.TranslationX = 0;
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
        SignatureTool.IsActive = ViewModel.Tool is EditorTool.Signature or EditorTool.Stamp;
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
        ShowQuickToggle();
        QuickHighlight.IsEnabled = ViewModel.HasSelectedText && ViewModel.CanEdit;
        var hint = ViewModel.ToolHint.Length > 0 && !ViewModel.IsEditingText;
        if (hint && !HintBar.IsVisible)
        {
            Motion.Enter(HintBar, fromY: -10);
        }

        HintBar.IsVisible = hint;

        // Phông chữ chỉ có tác dụng khi đang gõ, đang chọn chữ hoặc sắp gõ chữ mới.
        foreach (var group in new[] { FontGroup, ParagraphGroup })
        {
            group.IsEnabled = ViewModel.CanFormat;
            group.InputTransparent = !ViewModel.CanFormat;
            group.Opacity = ViewModel.CanFormat ? 1 : 0.45;
        }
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

    private void OnStamp(object? sender, EventArgs e) => StampMenu.Show((View)sender!, ViewModel);

    private void OnHighlight(object? sender, EventArgs e) => OpenColors(sender, HighlightColors, "Bỏ tô sáng", color => ViewModel.HighlightAsync(color).FireAndForget());

    private void OnStrokeColor(object? sender, EventArgs e) => OpenColors(sender, TextColors, null, color => ViewModel.StrokeColor = color!.Value);

    private void OnFillColor(object? sender, EventArgs e) => OpenColors(sender, [.. TextColors, .. HighlightColors], "Không tô nền", color => ViewModel.FillColor = color);

    private void OnCase(object? sender, EventArgs e) => OpenMenu(sender,
        ("CHỮ HOA", () => ViewModel.ChangeCaseCommand.Execute("upper")),
        ("chữ thường", () => ViewModel.ChangeCaseCommand.Execute("lower")),
        ("Hoa đầu câu", () => ViewModel.ChangeCaseCommand.Execute("sentence")),
        ("Hoa Đầu Mỗi Từ", () => ViewModel.ChangeCaseCommand.Execute("title")));

    private void OnSpacing(object? sender, EventArgs e) => ShadMenu.Show(ViewModel.SpacingChoices.Select(s =>
    {
        var entry = new MenuEntry { Text = s.ToString("0.0#", Vietnamese), Icon = Math.Abs((ViewModel.Paragraph.Spacing ?? 0) - s) < 0.06 ? LucideIcons.Check : string.Empty };
        entry.Clicked += (_, _) => ViewModel.SpaceLinesCommand.Execute(s);
        return entry;
    }).ToList(), new OverlayOptions { Anchor = (View)sender!, Placement = OverlayPlacement.Bottom, Offset = 4 }, 120);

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

    // Đang ở màn ghép thì file thả vào được ghép luôn, không mở tab mới.
    private void OnDrop(object? sender, DropEventArgs e) => FileDrop.OpenAsync(e, ViewModel.IsMerging ? ViewModel.MergeFilesAsync : ViewModel.OpenDroppedAsync).FireAndForget();
}
