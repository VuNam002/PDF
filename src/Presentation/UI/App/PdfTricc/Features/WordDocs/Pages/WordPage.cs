using System.Globalization;
using Microsoft.Maui.Controls.Shapes;
using PdfTricc.Features.Editor.Services;
using PdfTricc.Features.Editor.Views;
using PdfTricc.Features.WordDocs.Views;
using PdfTricc.UI.Controls;
using PdfTricc.UI.Themes;

namespace PdfTricc.Features.WordDocs.Pages;

/// <summary>Màn soạn tài liệu Word: dải công cụ như màn PDF, giữa là trang giấy, dưới là số trang, số từ và mức phóng.</summary>
public sealed class WordPage : BaseView
{
    private static readonly double[] Sizes = [8, 9, 10, 10.5, 11, 12, 13, 14, 16, 18, 20, 22, 24, 26, 28, 36, 48, 72];
    private static readonly double[] Lines = [1, 1.15, 1.5, 2, 2.5, 3];
    private static readonly double[] Zooms = [0.5, 0.75, 1, 1.25, 1.5, 2];

    /// <summary>Chiều cao thanh số trang ở mép dưới.</summary>
    public const double StatusHeight = 34;

    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");

    private readonly WordPageViewModel _viewModel;
    private readonly List<Action<WordState>> _watchers = []; // mỗi nút tự cập nhật theo chỗ con trỏ
    private readonly Dictionary<string, Action> _commands = []; // cho ô "Cho tôi biết bạn muốn làm gì"
    private bool _isShowing; // đang chép tình trạng ra các ô chọn, không phải người dùng chọn

    public WordPage(WordPageViewModel viewModel)
    {
        BindingContext = _viewModel = viewModel;
        var page = new Grid { RowDefinitions = [new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto)], BackgroundColor = Colors.Transparent };
        page.Add(BuildRibbon(), 0, 0);
        page.Add(new WordEditor(viewModel), 0, 1);
        page.Add(BuildStatus(), 0, 2);
        Content = page;
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(WordPageViewModel.State))
            {
                ShowState();
            }
        };
        ShowState();
    }

    private void ShowState()
    {
        _isShowing = true;
        _watchers.ForEach(w => w(_viewModel.State));
        _isShowing = false;
    }

    // ---- Dải công cụ ----

    // Thứ tự thẻ, nhóm và tên nút theo Microsoft Word bản tiếng Việt.
    private Grid BuildRibbon()
    {
        (string Title, RibbonPanel Panel)[] all =
        [
            ("Tệp", FileTab()), ("Trang đầu", HomeTab()), ("Chèn", InsertTab()), ("Thiết kế", DesignTab()), ("Bố trí", LayoutTab()), ("Tham khảo", ReferencesTab()),
            ("Gửi thư", MailTab()), ("Xem lại", ReviewTab()), ("Xem", ViewTab()), ("Trợ giúp", HelpTab()), ("Bảng", TableTab()),
        ];
        var place = new Grid { HorizontalOptions = LayoutOptions.Start };
        var tabs = new RibbonTabs { VerticalOptions = LayoutOptions.Center };
        foreach (var (title, panel) in all)
        {
            place.Children.Add(panel);
            tabs.AddTab(title, panel);
        }

        tabs.Select(all[1].Panel);

        var save = Command(LucideIcons.Save, "Lưu (Ctrl+S)", _viewModel.SaveCommand);
        save.SetBinding(IsEnabledProperty, nameof(WordPageViewModel.HasUnsavedChanges));
        var share = Button(LucideIcons.Share2, "Chia sẻ tài liệu này", null, "Chia sẻ");
        share.HasMenu = true;
        share.Clicked += (_, _) => Menu(share, 230,
        [
            ("Gửi file cho người khác…", false, () => _viewModel.ShareCommand.Execute(null)),
            ("Xuất ra PDF…", false, () => _viewModel.ExportPdfCommand.Execute(null)),
            ("Mở thư mục chứa file", false, () => _viewModel.ShowFolderCommand.Execute(null)),
        ]);
        var quick = new HorizontalStackLayout
        {
            VerticalOptions = LayoutOptions.Center,
            Padding = new Thickness(0, 4, 8, 0),
            Children =
            {
                save,
                Watch(Button(LucideIcons.Undo2, "Hoàn tác (Ctrl+Z)", () => _viewModel.Run("undo")), (b, s) => b.IsEnabled = s.CanUndo),
                Watch(Button(LucideIcons.Redo2, "Làm lại (Ctrl+Y)", () => _viewModel.Run("redo")), (b, s) => b.IsEnabled = s.CanRedo),
                share,
            },
        };
        foreach (var button in quick.Children.OfType<RibbonButton>())
        {
            button.HeightRequest = 28;
        }

        var top = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)] };
        top.Add(new ScrollView
        {
            Orientation = ScrollOrientation.Horizontal, HorizontalScrollBarVisibility = ScrollBarVisibility.Never,
            Content = new HorizontalStackLayout { Spacing = 8, Padding = new Thickness(8, 4, 8, 0), Children = { tabs, TellMe() } },
        }, 0);
        top.Add(quick, 1);

        var fold = Button(LucideIcons.ChevronUp, "Thu gọn dải công cụ: bấm tên một thẻ để hiện lại", null);
        (fold.VerticalOptions, fold.Margin) = (LayoutOptions.End, new Thickness(0, 0, 6, 0));
        var body = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)], Padding = new Thickness(0, 4, 0, 2) };
        body.Add(new ScrollView { Orientation = ScrollOrientation.Horizontal, HorizontalScrollBarVisibility = ScrollBarVisibility.Never, Content = place }, 0);
        body.Add(fold, 1);
        fold.Clicked += (_, _) => body.IsVisible = false;
        tabs.Picked += (_, _) => body.IsVisible = true;

        var line = new BoxView();
        line.SetToken(BoxView.ColorProperty, ShadToken.Border);
        var ribbon = new Grid { RowDefinitions = [new(GridLength.Auto), new(GridLength.Auto), new(new GridLength(ShadTheme.Hairline))] };
        ribbon.SetToken(BackgroundColorProperty, ShadToken.Card);
        ribbon.Add(top, 0, 0);
        ribbon.Add(body, 0, 1);
        ribbon.Add(line, 0, 2);
        return ribbon;
    }

    /// <summary>Ô "Cho tôi biết bạn muốn làm gì": gõ tên lệnh, chọn là chạy, khỏi tìm nút.</summary>
    private HorizontalStackLayout TellMe()
    {
        const string prompt = "Cho tôi biết bạn muốn làm gì";
        var box = new SearchSelect { WidthRequest = 240, HeightRequest = 28, SearchPlaceholder = "Gõ tên lệnh…", ItemsSource = _commands.Keys.Order(StringComparer.Create(Vietnamese, true)).ToList(), SelectedItem = prompt };
        box.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SearchSelect.SelectedItem) && box.SelectedItem is { } name && _commands.TryGetValue(name, out var run))
            {
                // Đợi danh sách đóng hẳn, nếu không hộp thoại của lệnh vừa mở đã mất bàn phím.
                Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(150), () =>
                {
                    box.SelectedItem = prompt;
                    run();
                });
            }
        };
        return Row(Shad.Icon(LucideIcons.Lightbulb, 15, ShadToken.MutedForeground), box);
    }

    private Grid BuildName()
    {
        var name = new Label { FontSize = 12, FontFamily = ShadTheme.FontSemibold, LineBreakMode = LineBreakMode.TailTruncation, MaxLines = 1 };
        name.SetToken(Label.TextColorProperty, ShadToken.Foreground);
        name.SetBinding(Label.TextProperty, nameof(WordPageViewModel.FileName));
        var folder = Muted();
        folder.LineBreakMode = LineBreakMode.TailTruncation;
        folder.SetBinding(Label.TextProperty, nameof(WordPageViewModel.FolderText));
        var row = new Grid { ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Auto)], VerticalOptions = LayoutOptions.Center, InputTransparent = true };
        row.Add(name, 0);
        row.Add(folder, 1);
        return row;
    }

    private RibbonPanel FileTab() => Panel("WordFileTab",
        Group("Tài liệu", Row(
            Command(LucideIcons.FilePlus, "Mới: tài liệu trống (Ctrl+N)", _viewModel.NewCommand, "Mới"),
            Command(LucideIcons.FolderOpen, "Mở file Word (Ctrl+O)", _viewModel.OpenCommand, "Mở"))),
        Group("Lưu", Row(
            Command(LucideIcons.Save, "Lưu (Ctrl+S)", _viewModel.SaveCommand, "Lưu"),
            Command(LucideIcons.SaveAll, "Lưu dưới dạng file mới (Ctrl+Shift+S)", _viewModel.SaveAsCommand, "Lưu Dưới dạng"))),
        Group("In và xuất", Row(
            Large(LucideIcons.Printer, "In tài liệu (Ctrl+P)", "In", "print"),
            Command(AppIcons.Pdf, "Xuất ra PDF. Máy có Microsoft Word thì dùng Word chuyển cho giống nhất", _viewModel.ExportPdfCommand, "Xuất PDF"),
            Command(LucideIcons.Share2, "Chia sẻ: gửi file cho người khác", _viewModel.ShareCommand, "Chia sẻ"))),
        Group("Đóng", Row(Command(LucideIcons.X, "Đóng tài liệu này (Ctrl+W)", _viewModel.CloseCommand, "Đóng"))));

    private RibbonPanel HomeTab()
    {
        var fonts = Choice(150, "Gõ tên phông…", "Phông chữ: bấm rồi gõ vài chữ để tìm", () => _viewModel.Fonts, s => s.Font, f => _viewModel.Run("font", f));
        var sizes = Choice(78, "Cỡ…", "Cỡ chữ", () => Sizes.Select(Number), s => Number(s.Size), t => _viewModel.Run("size", double.Parse(t, Vietnamese)));
        var paste = Button(LucideIcons.ClipboardPaste, "Dán (Ctrl+V)", () => _viewModel.Press("paste"), "Dán", isLarge: true);
        paste.HeightRequest = 56;
        var pasteMore = Button(LucideIcons.ChevronDown, "Các kiểu dán", null);
        (pasteMore.IconSize, pasteMore.MinimumHeightRequest, pasteMore.HeightRequest, pasteMore.HorizontalOptions) = (10, 18, 18, LayoutOptions.Fill);
        pasteMore.Clicked += (_, _) => Menu(pasteMore, 250, [("Dán, giữ định dạng", false, () => _viewModel.Press("paste")), ("Chỉ dán chữ (Ctrl+Shift+V)", false, () => _viewModel.Press("plain"))]);
        _commands.TryAdd("Chỉ dán chữ", () => _viewModel.Press("plain"));

        return Panel("WordHomeTab",
            Group("Bảng tạm", Row(
                Column(0, paste, pasteMore),
                Column(1,
                    Watch(Button(LucideIcons.Scissors, "Cắt (Ctrl+X)", () => _viewModel.Press("cut")), (b, s) => b.IsEnabled = s.HasChosen),
                    Watch(Button(LucideIcons.Copy, "Sao chép (Ctrl+C)", () => _viewModel.Press("copy")), (b, s) => b.IsEnabled = s.HasChosen),
                    Watch(Button(LucideIcons.Paintbrush, "Chổi định dạng: bấm rồi quét lên chữ muốn đổi (Ctrl+Shift+C)", () => _viewModel.Run("painter")), (b, s) => b.IsActive = s.IsPainting)))),
            Group("Phông chữ", Column(4,
                Row(fonts, sizes,
                    Button(LucideIcons.AArrowUp, "Tăng cỡ chữ (Ctrl+])", () => _viewModel.Run("step", 1)),
                    Button(LucideIcons.AArrowDown, "Giảm cỡ chữ (Ctrl+[)", () => _viewModel.Run("step", -1)),
                    Drop(LucideIcons.CaseSensitive, "Đổi chữ hoa, chữ thường (Shift+F3)", 230,
                        ("Viết hoa đầu câu", "case", "sentence"), ("chữ thường", "case", "lower"), ("CHỮ HOA", "case", "upper"), ("Viết Hoa Đầu Mỗi Từ", "case", "title"), ("Đảo hoa, thường", "case", "toggle"),
                        ("Hiện toàn chữ hoa", "caps", "all"), ("Hiện chữ hoa nhỏ", "caps", "small")),
                    Button(LucideIcons.RemoveFormatting, "Xoá mọi định dạng chữ (Ctrl+dấu cách)", () => _viewModel.Run("clear"))),
                Row(
                    Watch(Letter("B", FontAttributes.Bold, "Đậm (Ctrl+B)", "bold"), (b, s) => b.IsActive = s.Bold),
                    Watch(Letter("I", FontAttributes.Italic, "Nghiêng (Ctrl+I)", "italic"), (b, s) => b.IsActive = s.Italic),
                    Watch(Button(LucideIcons.Underline, "Gạch chân (Ctrl+U)", () => _viewModel.Run("underline")), (b, s) => b.IsActive = s.Underline),
                    Arrow("Kiểu gạch chân", 180, ("Nét đơn", "under", ""), ("Nét đôi", "under", "double"), ("Nét chấm", "under", "dotted"), ("Nét đứt", "under", "dashed"), ("Lượn sóng", "under", "wavy"), ("Bỏ gạch chân", "under", null)),
                    Watch(Button(LucideIcons.Strikethrough, "Gạch ngang chữ", () => _viewModel.Run("strike")), (b, s) => b.IsActive = s.Strike),
                    Watch(Button(LucideIcons.Subscript, "Chỉ số dưới", () => _viewModel.Run("raise", "sub")), (b, s) => b.IsActive = s.Raise == "sub"),
                    Watch(Button(LucideIcons.Superscript, "Chỉ số trên", () => _viewModel.Run("raise", "super")), (b, s) => b.IsActive = s.Raise == "super"),
                    Drop(LucideIcons.WandSparkles, "Hiệu ứng chữ: chèn chữ trang trí", 200, Arts),
                    ColorButton(LucideIcons.Highlighter, "Tô sáng chữ", "Bỏ tô sáng", "highlight"),
                    ColorButton(LucideIcons.Baseline, "Màu chữ", "Tự động", "color"))),
                "Hộp thoại Phông chữ (Ctrl+D)", () => _viewModel.Run("fontDialog")),
            Group("Đoạn văn", Column(4,
                Row(
                    Watch(Button(LucideIcons.List, "Gạch đầu dòng; bấm lại để bỏ (Ctrl+Shift+L)", () => _viewModel.Run("list", "bullet")), (b, s) => b.IsActive = s.List == "bullet"),
                    Arrow("Kiểu dấu đầu dòng", 170, ("•   Chấm tròn", "listAs", Look("bullet", "•")), ("○   Vòng tròn", "listAs", Look("bullet", "○")), ("▪   Vuông", "listAs", Look("bullet", "▪")), ("–   Gạch", "listAs", Look("bullet", "–")), ("✓   Dấu tích", "listAs", Look("bullet", "✓")), ("➢   Mũi tên", "listAs", Look("bullet", "➢"))),
                    Watch(Button(LucideIcons.ListOrdered, "Đánh số; bấm lại để bỏ", () => _viewModel.Run("list", "number")), (b, s) => b.IsActive = s.List == "number"),
                    Arrow("Kiểu số", 190, ("1.  2.  3.", "listAs", Look("decimal", "%1.")), ("1)  2)  3)", "listAs", Look("decimal", "%1)")), ("a)  b)  c)", "listAs", Look("lowerLetter", "%1)")), ("A.  B.  C.", "listAs", Look("upperLetter", "%1.")), ("I.  II.  III.", "listAs", Look("upperRoman", "%1.")), ("Đánh số lại từ 1", "restart", 1)),
                    Drop(LucideIcons.ListTree, "Danh sách nhiều cấp", 220, ("1.  1.1  1.1.1", "listAs", "legal"), ("Xuống một cấp (Tab)", "indent", 1), ("Lên một cấp (Shift+Tab)", "indent", -1)),
                    Button(LucideIcons.IndentDecrease, "Giảm thụt lề, lên một cấp (Shift+Tab)", () => _viewModel.Run("indent", -1)),
                    Button(LucideIcons.IndentIncrease, "Tăng thụt lề, xuống một cấp (Tab)", () => _viewModel.Run("indent", 1)),
                    Button(LucideIcons.ArrowDownAZ, "Sắp xếp các đoạn hoặc các hàng của bảng", () => _viewModel.Run("sort")),
                    Watch(Button(LucideIcons.Pilcrow, "Hiện dấu hết đoạn, chỗ ngắt trang", () => _viewModel.Run("marks")), (b, s) => b.IsActive = s.ShowsMarks)),
                Row(
                    Align(LucideIcons.AlignLeft, "Căn trái (Ctrl+L)", "left"),
                    Align(LucideIcons.AlignCenter, "Căn giữa (Ctrl+E)", "center"),
                    Align(LucideIcons.AlignRight, "Căn phải (Ctrl+R)", "right"),
                    Align(LucideIcons.AlignJustify, "Căn đều hai bên (Ctrl+J)", "justify"),
                    Spacing(),
                    ColorButton(LucideIcons.PaintBucket, "Tô nền đoạn", "Không tô", "shade"),
                    BorderButton("Viền: kẻ các ô nếu con trỏ ở trong bảng, không thì kẻ các đoạn"))),
                "Hộp thoại Đoạn văn: thụt lề, khoảng cách, giãn dòng, ngắt trang", () => _viewModel.Run("paragraph")),
            StylesGroup(),
            Group("Chỉnh sửa", Column(1,
                Button(LucideIcons.Search, "Tìm trong tài liệu (Ctrl+F)", () => _viewModel.Run("find", false), "Tìm"),
                Button(LucideIcons.Replace, "Thay thế (Ctrl+H)", () => _viewModel.Run("find", true), "Thay thế"),
                Button(LucideIcons.TextSelect, "Chọn tất cả (Ctrl+A)", () => _viewModel.Run("all"), "Chọn tất cả"))),
            Group("PDF", Row(Command(AppIcons.Pdf, "Tạo PDF từ tài liệu này. Máy có Microsoft Word thì dùng Word chuyển cho giống nhất", _viewModel.ExportPdfCommand, "Tạo PDF"))),
            Group("Giọng nói", Row(Command(LucideIcons.Mic, "Đọc chính tả: nói vào micro, Windows gõ thành chữ ở chỗ con trỏ (Win+H). Cần có mạng", _viewModel.DictateCommand, "Đọc Chính tả"))),
            Group("Trình soạn thảo", Row(ProofButton())),
            Group("Bổ trợ", Row(Command(LucideIcons.Blocks, "Phần bổ trợ: thêm công cụ cho Trợ lý AI bằng máy chủ MCP", _viewModel.AddInsCommand, "Bổ trợ"))));
    }

    private static (string Text, string Name, object? Value)[] Arts =>
        new[] { ("Chữ đặc", "fill"), ("Chữ viền", "outline"), ("Chữ đổ bóng", "shadow"), ("Chữ chuyển màu", "blend") }.Select(a => (a.Item1, "draw", (object?)Draw("art", "style", a.Item2))).ToArray();

    private static Dictionary<string, string> Draw(string kind, string key, string value) => new() { ["kind"] = kind, [key] = value };

    /// <summary>Các thẻ mẫu "AaBbCc" như Word; mũi tên mở danh sách đủ các kiểu.</summary>
    private RibbonGroup StylesGroup()
    {
        var cards = _viewModel.Styles.Take(3).Select(Card).ToArray<View>();
        foreach (var (id, label) in _viewModel.Styles)
        {
            _commands.TryAdd($"Kiểu: {label}", () => _viewModel.Run("style", id));
        }

        var more = Button(LucideIcons.ChevronDown, "Tất cả các kiểu", null);
        more.Clicked += (_, _) => ShowAll(more);
        RibbonGroup? group = null;
        return group = Group("Kiểu", Row([.. cards, more]), "Tất cả các kiểu", () => ShowAll(group!));

        void ShowAll(View anchor) => Menu(anchor, 230, _viewModel.Styles.Select(s => (s.Label, s.Id == _viewModel.State.Style, (Action)(() => _viewModel.Run("style", s.Id)))));

        View Card((string Id, string Label) style)
        {
            var isHeading = style.Label.StartsWith("Đầu đề", StringComparison.Ordinal);
            var sample = new Label { Text = "AaBbCc", FontSize = isHeading ? 17 : 14, HorizontalOptions = LayoutOptions.Center };
            if (isHeading)
            {
                sample.TextColor = Color.FromArgb("#2E74B5");
            }
            else
            {
                sample.SetToken(Label.TextColorProperty, ShadToken.Foreground);
            }

            var name = new Label { Text = style.Label, FontSize = 11, HorizontalOptions = LayoutOptions.Center, LineBreakMode = LineBreakMode.TailTruncation, MaxLines = 1 };
            name.SetToken(Label.TextColorProperty, ShadToken.MutedForeground);
            var body = new Grid { RowDefinitions = [new(GridLength.Star), new(GridLength.Auto)] };
            sample.VerticalOptions = LayoutOptions.Center;
            body.Add(sample, 0, 0);
            body.Add(name, 0, 1);
            var card = new Border { WidthRequest = 92, HeightRequest = 66, Padding = new Thickness(4, 4), StrokeThickness = ShadTheme.Hairline, StrokeShape = new RoundRectangle { CornerRadius = ShadTheme.FieldRadius }, Content = body };
            Shad.OnHover(card, hover => card.SetToken(BackgroundColorProperty, hover ? ShadToken.Hover : ShadToken.Card));
            Shad.OnTap(card, () => _viewModel.Run("style", style.Id));
            ToolTipProperties.SetText(card, $"Kiểu {style.Label}");
            return Watch(card, (b, s) => b.SetTokenBrush(Border.StrokeProperty, s.Style == style.Id ? ShadToken.Primary : ShadToken.Border));
        }
    }

    private RibbonPanel InsertTab()
    {
        var table = Button(LucideIcons.Table, "Kẻ bảng: rê chuột chọn số hàng, số cột", null, "Bảng", isLarge: true);
        table.HasMenu = true;
        table.Clicked += (_, _) => ShowTablePicker(table);
        _commands.TryAdd("Chèn bảng 3 × 3", () => _viewModel.Run("table", new[] { 3, 3 }));
        return Panel("WordInsertTab",
            Group("Trang", Column(1,
                Plain(LucideIcons.BookImage, "Trang bìa: điền tên tài liệu, người viết, ngày", "Trang Bìa", "cover"),
                Plain(LucideIcons.File, "Thêm một trang trống tại con trỏ", "Trang Trống", "blank"),
                Plain(LucideIcons.SeparatorHorizontal, "Ngắt trang: phần sau con trỏ sang trang mới (Ctrl+Enter)", "Ngắt Trang", "break"))),
            Group("Bảng", Row(table)),
            Group("Hình minh họa", Row(
                Command(LucideIcons.Image, "Chèn ảnh PNG, JPG… từ máy", _viewModel.InsertPictureCommand, "Ảnh"),
                Drop(LucideIcons.Shapes, "Hình dạng", 220, "Hình dạng ▾",
                    ("Chữ nhật", "draw", Draw("shape", "shape", "rect")), ("Chữ nhật bo góc", "draw", Draw("shape", "shape", "round")), ("Hình tròn, bầu dục", "draw", Draw("shape", "shape", "ellipse")), ("Tam giác", "draw", Draw("shape", "shape", "triangle")),
                    ("Hình thoi", "draw", Draw("shape", "shape", "diamond")), ("Lục giác", "draw", Draw("shape", "shape", "hexagon")), ("Ngôi sao", "draw", Draw("shape", "shape", "star")), ("Mũi tên khối", "draw", Draw("shape", "shape", "arrow")),
                    ("Khung lời thoại", "draw", Draw("shape", "shape", "callout")), ("Đường thẳng", "draw", Draw("shape", "shape", "line")), ("Đường có mũi tên", "draw", Draw("shape", "shape", "pointer"))),
                Column(1,
                    Button(LucideIcons.Workflow, "SmartArt: sơ đồ quy trình, tổ chức, kim tự tháp…", () => _viewModel.Run("draw", new Dictionary<string, string> { ["kind"] = "smart" }), "SmartArt"),
                    Button(LucideIcons.ChartColumn, "Biểu đồ cột, thanh, đường, tròn từ số liệu gõ vào", () => _viewModel.Run("draw", new Dictionary<string, string> { ["kind"] = "chart" }), "Biểu đồ"),
                    Button(LucideIcons.Camera, "Ảnh chụp màn hình: quét chọn rồi bấm Ctrl+V", () => _viewModel.ScreenshotCommand.Execute(null), "Ảnh chụp màn hình")))),
            Group("Phương tiện", Row(Large(LucideIcons.Video, "Video trực tuyến: chèn liên kết tới video", "Video Trực tuyến", "video"))),
            Group("Liên kết", Column(1,
                Plain(LucideIcons.Link, "Liên kết: gắn địa chỉ web hoặc email vào chữ đang chọn (Ctrl+K). Ctrl+bấm vào liên kết để mở", "Liên kết", "link"),
                Plain(LucideIcons.Bookmark, "Thẻ đánh dấu một chỗ trong tài liệu để đi tới hoặc dẫn tới", "Thẻ đánh dấu", "bookmark"),
                Plain(LucideIcons.ArrowRightLeft, "Tham chiếu chéo: dẫn tới đầu đề, hình, bảng, thẻ đánh dấu", "Tham chiếu chéo", "cross"))),
            Group("Chú thích", Row(Large(LucideIcons.MessageSquarePlus, "Chú thích vào chữ đang chọn (Ctrl+Alt+M)", "Chú thích", "comment"))),
            Group("Đầu trang & Chân trang", Column(1,
                Button(LucideIcons.PanelTop, "Đầu trang: chữ ở đầu mỗi trang. Bấm đúp vào mép trên của trang cũng được", () => _viewModel.Run("header", "head"), "Đầu trang"),
                Button(LucideIcons.PanelBottom, "Chân trang: chữ ở chân mỗi trang. Bấm đúp vào mép dưới của trang cũng được", () => _viewModel.Run("header", "foot"), "Chân trang"),
                Drop(LucideIcons.Hash, "Số trang", 260, "Số Trang",
                    ("Cuối trang, ở giữa", "number", new[] { "foot", "center", "{PAGE}" }), ("Cuối trang, bên phải", "number", new[] { "foot", "right", "{PAGE}" }), ("Cuối trang: Trang 1 / 5", "number", new[] { "foot", "center", "Trang {PAGE} / {PAGES}" }),
                    ("Đầu trang, ở giữa", "number", new[] { "head", "center", "{PAGE}" }), ("Đầu trang, bên phải", "number", new[] { "head", "right", "{PAGE}" }), ("Bỏ số trang", "number", "none")))),
            Group("Văn bản", Row(
                Large(LucideIcons.TextCursorInput, "Hộp văn bản: khung có viền để gõ chữ", "Hộp Văn bản", "textBox"),
                Column(1,
                    Drop(LucideIcons.Blocks, "Phần nhanh", 270, "Phần Nhanh", ("Quốc hiệu, tiêu ngữ", "part", "motto"), ("Nơi nhận và người ký", "part", "sign"), ("Ký hai bên A – B", "part", "both")),
                    Drop(LucideIcons.WandSparkles, "WordArt", 200, "WordArt", Arts),
                    Drop(LucideIcons.TextInitial, "Chữ to đầu đoạn", 170, "Chữ to Đầu đoạn", ("Cao 2 dòng", "dropCap", 2), ("Cao 3 dòng", "dropCap", 3), ("Cao 4 dòng", "dropCap", 4), ("Không", "dropCap", 0))),
                Column(1,
                    Plain(LucideIcons.Signature, "Dòng chữ ký: chỗ ký, tên, chức vụ", "Dòng Chữ ký", "sign"),
                    Plain(LucideIcons.CalendarDays, "Ngày tháng và giờ hiện tại", "Ngày Tháng & Giờ", "date"),
                    Button(LucideIcons.Paperclip, "Đối tượng: chèn chữ từ file .docx hoặc .txt", () => _viewModel.InsertFileTextCommand.Execute(null), "Đối tượng")))),
            Group("Kí hiệu", Row(
                Large(LucideIcons.Pi, "Phương trình: phân số, căn, tổng, tích phân…", "Phương trình", "math"),
                Large(LucideIcons.Omega, "Ký hiệu không có trên bàn phím: ©, ≤, →, ½…", "Ký hiệu", "symbol"))));
    }

    private RibbonPanel DesignTab()
    {
        return Panel("WordDesignTab",
            Group("Định dạng Tài liệu", Row(
                Drop(LucideIcons.BookOpen, "Chủ đề: phông chữ và màu đầu đề cho cả tài liệu", 280, "Chủ đề ▾",
                    ("Office: Calibri, đầu đề xanh", "theme", Theme("Calibri", "Calibri Light", "2E74B5")), ("Văn bản hành chính: Times New Roman, đen", "theme", Theme("Times New Roman", null, "000000")), ("Hiện đại: Segoe UI, xanh ngọc", "theme", Theme("Segoe UI", "Segoe UI", "00897B")),
                    ("Cổ điển: Cambria, nâu đỏ", "theme", Theme("Cambria", "Cambria", "8B3A2B")), ("Đậm: Arial, đỏ", "theme", Theme("Arial", "Arial", "C00000"))),
                Drop(LucideIcons.Palette, "Màu của các đầu đề", 170, "Màu ▾",
                    ("Xanh dương", "theme", Theme(null, null, "2E74B5")), ("Xanh đậm", "theme", Theme(null, null, "1F3864")), ("Xanh lá", "theme", Theme(null, null, "538135")), ("Đỏ", "theme", Theme(null, null, "C00000")), ("Cam", "theme", Theme(null, null, "C45911")), ("Tím", "theme", Theme(null, null, "7030A0")), ("Đen", "theme", Theme(null, null, "000000"))),
                Drop(LucideIcons.Type, "Phông chữ cho cả tài liệu", 210, "Phông chữ ▾",
                    new[] { "Times New Roman", "Arial", "Calibri", "Cambria", "Segoe UI", "Tahoma", "Verdana" }.Select(f => (f, "theme", (object?)Theme(f, null, null))).ToArray()),
                Drop(LucideIcons.ListChevronsUpDown, "Giãn cách đoạn văn cho cả tài liệu", 220, "Giãn cách ▾",
                    ("Không có khoảng cách", "spaceAll", new[] { 0, 0, 1 }), ("Sát", "spaceAll", new[] { 0, 4, 1 }), ("Gọn", "spaceAll", new[] { 0, 6, 1.15 }), ("Thoáng", "spaceAll", new[] { 0, 10, 1.15 }), ("Rộng: 1,5 dòng", "spaceAll", new[] { 6, 6, 1.5 }), ("Gấp đôi", "spaceAll", new[] { 0, 8, 2.0 })))),
            Group("Nền Trang", Row(
                Large(LucideIcons.Droplets, "Hình mờ: chữ in mờ sau nội dung, như BẢN NHÁP", "Hình mờ", "watermark"),
                Column(1,
                    ColorButton(LucideIcons.Palette, "Màu nền của trang", "Không màu", "pageColor", "Màu Trang"),
                    Drop(LucideIcons.Grid2x2, "Viền trang", 160, "Viền Trang", ("Nét đơn", "pageBorder", "single"), ("Nét đôi", "pageBorder", "double"), ("Nét dày", "pageBorder", "thick"), ("Bỏ viền", "pageBorder", ""))))));

        static Dictionary<string, string> Theme(string? font, string? title, string? color)
        {
            var look = new Dictionary<string, string>();
            foreach (var (key, value) in new[] { ("font", font), ("title", title), ("color", color) })
            {
                if (value is not null)
                {
                    look[key] = value;
                }
            }

            return look;
        }
    }

    private RibbonPanel LayoutTab()
    {
        (string, string, object?)[] Steps(string name, string unit, params double[] values) => [.. values.Select(v => ($"{Number(v)} {unit}", name, (object?)v))];

        return Panel("WordLayoutTab",
            Group("Thiết lập Trang", Row(
                Drop(LucideIcons.Frame, "Lề trang", 270, "Lề ▾", ("Thường: 2,54 cm mọi phía", "margins", "normal"), ("Văn bản hành chính: trái 3, còn lại 2 cm", "margins", "office"), ("Hẹp: 1,27 cm", "margins", "narrow"), ("Rộng: hai bên 5,08 cm", "margins", "wide"), ("Số khác…", "page", null)),
                Drop(LucideIcons.RectangleVertical, "Hướng giấy", 150, "Hướng ▾", ("Dọc", "landscape", false), ("Ngang", "landscape", true)),
                Drop(LucideIcons.FileText, "Khổ giấy", 180, "Kích cỡ ▾", ("A4", "paper", "A4"), ("A3", "paper", "A3"), ("A5", "paper", "A5"), ("B5", "paper", "B5"), ("Letter", "paper", "Letter"), ("Legal", "paper", "Legal"), ("Khổ khác…", "page", null)),
                Drop(LucideIcons.Columns2, "Chia chữ thành nhiều cột", 150, "Cột ▾", ("Một cột", "columns", 1), ("Hai cột", "columns", 2), ("Ba cột", "columns", 3)),
                Drop(LucideIcons.SeparatorHorizontal, "Dấu ngắt", 200, "Ngắt ▾", ("Ngắt trang (Ctrl+Enter)", "break", null), ("Thêm trang trống", "blank", null))),
                "Hộp thoại Thiết lập Trang", () => _viewModel.Run("page")),
            Group("Đoạn văn", Row(
                Column(1,
                    Drop(LucideIcons.IndentIncrease, "Thụt lề trái", 130, "Thụt lề trái", Steps("left", "cm", 0, 0.5, 1, 1.27, 1.5, 2, 3)),
                    Drop(LucideIcons.IndentDecrease, "Thụt lề phải", 130, "Thụt lề phải", Steps("right", "cm", 0, 0.5, 1, 1.27, 1.5, 2, 3))),
                Column(1,
                    Drop(LucideIcons.BetweenHorizontalStart, "Giãn cách trước đoạn", 130, "Cách trước", Steps("before", "pt", 0, 3, 6, 12, 18, 24)),
                    Drop(LucideIcons.BetweenHorizontalEnd, "Giãn cách sau đoạn", 130, "Cách sau", Steps("after", "pt", 0, 3, 6, 8, 12, 18, 24)))),
                "Hộp thoại Đoạn văn", () => _viewModel.Run("paragraph")));
    }

    private RibbonPanel ReferencesTab() => Panel("WordReferencesTab",
        Group("Mục lục", Row(Large(LucideIcons.ListTree, "Mục lục từ các đoạn kiểu Đầu đề 1, 2, 3; đã có thì cập nhật số trang", "Mục lục", "toc"))),
        Group("Cước chú", Row(Large(LucideIcons.Superscript, "Chèn cước chú ở cuối trang (Ctrl+Alt+F). Bấm đúp vào số để sửa", "Chèn Cước chú", "footnote"))),
        Group("Chú thích ảnh, bảng", Row(
            Large(LucideIcons.Captions, "Tên hình, tên bảng tự đánh số: Hình 1, Bảng 2…", "Chèn Tên hình", "caption"),
            Large(LucideIcons.ArrowRightLeft, "Tham chiếu chéo: dẫn tới đầu đề, hình, bảng, thẻ đánh dấu", "Tham chiếu chéo", "cross"))));

    private RibbonPanel MailTab()
    {
        var field = Button(LucideIcons.Tag, "Chèn trường phối: ô sẽ được thay bằng thông tin từng người nhận", null, "Chèn Trường phối", isLarge: true);
        field.HasMenu = true;
        field.Clicked += (_, _) =>
        {
            if (_viewModel.MergeFields.Count == 0)
            {
                _viewModel.PickRecipientsCommand.Execute(null);
            }
            else
            {
                Menu(field, 220, _viewModel.MergeFields.Select(f => (f, false, (Action)(() => _viewModel.Run("insert", $"«{f}»")))));
            }
        };
        return Panel("WordMailTab",
            Group("Bắt đầu Phối Thư", Row(Command(LucideIcons.Users, "Chọn người nhận: danh sách CSV lưu từ Excel, dòng đầu là tên cột", _viewModel.PickRecipientsCommand, "Chọn Người nhận"))),
            Group("Viết & Chèn Trường", Row(field)),
            Group("Kết thúc", Row(Command(LucideIcons.Mails, "Kết thúc và phối: tạo cho mỗi người nhận một file .docx", _viewModel.FinishMergeCommand, "Kết thúc & Phối"))));
    }

    private RibbonButton ProofButton() =>
        Watch(Large(LucideIcons.SpellCheck, "Soát lỗi chữ: viết sai chính tả, thừa thiếu dấu cách, lặp chữ, quên viết hoa. Chạy ngay trên máy", "Soát Lỗi", "proof"), (b, s) => b.IsActive = s.ShowsErrors);

    private RibbonPanel ReviewTab() => Panel("WordReviewTab",
        Group("Soát lỗi", Row(ProofButton(), Large(LucideIcons.WholeWord, "Đếm từ: số từ, ký tự, đoạn, trang (Ctrl+Shift+G)", "Đếm Từ", "count"))),
        Group("Giọng nói", Row(Large(LucideIcons.Volume2, "Đọc to từ con trỏ, hoặc phần đang chọn; bấm lại để dừng", "Đọc To", "speak"))),
        Group("Chú thích", Row(
            Large(LucideIcons.MessageSquarePlus, "Chú thích mới vào chữ đang chọn (Ctrl+Alt+M)", "Chú thích Mới", "comment"),
            Column(1,
                Plain(LucideIcons.MessageSquareX, "Xoá chú thích ở chỗ con trỏ", "Xoá", "commentDrop"),
                Button(LucideIcons.ArrowLeft, "Chú thích trước", () => _viewModel.Run("commentStep", -1), "Trước"),
                Button(LucideIcons.ArrowRight, "Chú thích tiếp theo", () => _viewModel.Run("commentStep", 1), "Tiếp theo")),
            Watch(Large(LucideIcons.MessagesSquare, "Hiện hoặc ẩn các chú thích ở bên phải", "Hiện Chú thích", "talk"), (b, s) => b.IsActive = s.ShowsComments))));

    private RibbonPanel ViewTab() => Panel("WordViewTab",
        Group("Dạng xem", Row(Button(LucideIcons.Expand, "Toàn màn hình (F11)", FullScreen.Toggle, "Toàn màn hình", isLarge: true))),
        Group("Hiển thị", Column(1,
            Watch(Plain(LucideIcons.PanelLeft, "Ngăn dẫn hướng: danh sách đầu đề ở bên trái, bấm để nhảy tới (Ctrl+G)", "Ngăn Dẫn hướng", "nav"), (b, s) => b.IsActive = s.ShowsHeadings),
            Watch(Plain(LucideIcons.Pilcrow, "Hiện dấu hết đoạn, chỗ ngắt trang", "Dấu định dạng", "marks"), (b, s) => b.IsActive = s.ShowsMarks))),
        Group("Thu phóng", Row(
            Large(LucideIcons.ZoomIn, "Phóng to (Ctrl +)", "Phóng to", "zoom", "in"),
            Large(LucideIcons.ZoomOut, "Thu nhỏ (Ctrl -)", "Thu nhỏ", "zoom", "out"),
            Large(LucideIcons.Search, "Cỡ thật 100%", "100%", "zoom", 1),
            Column(1,
                Button(LucideIcons.File, "Một trang vừa cửa sổ", () => _viewModel.Run("zoom", "page"), "Một Trang"),
                Button(LucideIcons.RectangleHorizontal, "Độ rộng trang vừa cửa sổ", () => _viewModel.Run("zoom", "width"), "Độ rộng Trang")))));

    private RibbonPanel HelpTab() => Panel("WordHelpTab",
        Group("Trợ giúp", Row(Large(LucideIcons.Keyboard, "Bảng tra phím tắt", "Phím tắt", "keys"))));

    private RibbonPanel TableTab()
    {
        return Panel("WordTableTab",
            Group("Thêm hàng, cột", Row(
                Column(1, Edit(LucideIcons.BetweenHorizontalStart, "Hàng ở trên", "rowAbove"), Edit(LucideIcons.BetweenHorizontalEnd, "Hàng ở dưới", "rowBelow")),
                Column(1, Edit(LucideIcons.BetweenVerticalStart, "Cột bên trái", "columnLeft"), Edit(LucideIcons.BetweenVerticalEnd, "Cột bên phải", "columnRight")))),
            Group("Xoá", Row(
                Column(1, Edit(LucideIcons.Rows3, "Xoá hàng", "rowDelete"), Edit(LucideIcons.Columns3, "Xoá cột", "columnDelete"), Edit(LucideIcons.Trash2, "Xoá bảng", "tableDelete")))),
            Group("Ô", Row(
                Column(1, Inside(LucideIcons.TableCellsMerge, "Gộp ô", "merge", "Gộp các ô đang chọn"), Inside(LucideIcons.TableCellsSplit, "Tách ô", "split", "Tách ô đã gộp, hoặc chia đôi ô")),
                Column(1,
                    InTable(ColorButton(LucideIcons.PaintBucket, "Tô nền các ô đang chọn", "Không tô", "cellShade", "Tô nền")),
                    InTable(BorderButton("Kẻ viền các ô đang chọn", "Viền")),
                    InTable(Drop(LucideIcons.AlignVerticalSpaceAround, "Chữ nằm trên, giữa hay dưới ô", 150, "Căn dọc", ("Trên", "cellAlign", "top"), ("Giữa", "cellAlign", "center"), ("Dưới", "cellAlign", "bottom")))))),
            Group("Cả bảng", Row(
                InTable(Drop(LucideIcons.Table2, "Kiểu bảng có sẵn", 200, "Mẫu ▾", ("Kẻ ô đen", "tableLook", "grid"), ("Tiêu đề xanh", "tableLook", "blue"), ("Tiêu đề xanh, sọc", "tableLook", "banded"), ("Chỉ kẻ ngang", "tableLook", "lines"), ("Không viền", "tableLook", "plain"))),
                Column(1, Inside(LucideIcons.Columns3, "Cột đều nhau", "even", "Chia đều bề rộng các cột"), Inside(LucideIcons.Repeat, "Lặp tiêu đề", "headRow", "Hàng đầu hiện lại ở mỗi trang"), Inside(LucideIcons.TableProperties, "Thuộc tính…", "tableDialog", "Bề rộng cột, chiều cao hàng, vị trí bảng")),
                Column(1, Inside(LucideIcons.Sigma, "Tính tổng", "sum", "Cộng các số ở trên, hoặc bên trái ô"), Inside(LucideIcons.ArrowDownAZ, "Sắp xếp…", "sort", "Sắp xếp các hàng theo cột đang đứng"), Inside(LucideIcons.Text, "Thành chữ", "toText", "Đổi bảng thành các dòng chữ")),
                Column(1, Button(LucideIcons.Table, "Đổi các dòng chữ đang chọn thành bảng; ô cách nhau bằng tab, chấm phẩy hoặc phẩy", () => _viewModel.Run("toTable"), "Chữ thành bảng")))));

        T InTable<T>(T button)
            where T : View => Watch(button, (b, s) => b.IsEnabled = s.InTable);

        RibbonButton Inside(string icon, string text, string name, string tip) => InTable(Plain(icon, tip, text, name));

        RibbonButton Edit(string icon, string text, string name) =>
            Watch(Button(icon, $"{text}: đặt con trỏ trong bảng trước", () => _viewModel.Run("edit", name), text), (b, s) => b.IsEnabled = s.InTable);
    }

    private void ShowTablePicker(View anchor)
    {
        const int rows = 8, columns = 10;
        OverlayHandle? handle = null;
        var text = new Label { Text = "Chọn cỡ bảng", FontSize = 12 };
        var cells = new Border[rows, columns];
        var grid = new Grid { RowSpacing = 2, ColumnSpacing = 2, HorizontalOptions = LayoutOptions.Start };
        for (var i = 0; i < Math.Max(rows, columns); i++)
        {
            if (i < rows)
            {
                grid.RowDefinitions.Add(new RowDefinition(18));
            }

            if (i < columns)
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition(18));
            }
        }

        for (var r = 0; r < rows; r++)
        {
            for (var c = 0; c < columns; c++)
            {
                var (row, column) = (r + 1, c + 1);
                var cell = cells[r, c] = new Border { StrokeThickness = ShadTheme.Hairline, StrokeShape = new RoundRectangle { CornerRadius = 2 } };
                cell.SetTokenBrush(Border.StrokeProperty, ShadToken.Input);
                cell.SetToken(BackgroundColorProperty, ShadToken.Card);
                Shad.OnHover(cell, hover =>
                {
                    if (hover)
                    {
                        Mark(row, column);
                    }
                });
                Shad.OnTap(cell, () =>
                {
                    handle?.Close();
                    _viewModel.Run("table", new[] { row, column });
                });
                grid.Add(cell, c, r);
            }
        }

        handle = Popover.ShowAt(anchor, new VerticalStackLayout { Spacing = 8, Children = { text, grid } }, (columns * 20) + 30);

        void Mark(int row, int column)
        {
            text.Text = $"{row} hàng × {column} cột";
            for (var r = 0; r < rows; r++)
            {
                for (var c = 0; c < columns; c++)
                {
                    cells[r, c].SetToken(BackgroundColorProperty, r < row && c < column ? ShadToken.Accent : ShadToken.Card);
                }
            }
        }
    }

    // ---- Mép dưới ----

    private Grid BuildStatus()
    {
        var pages = Watch(Muted(), (l, s) => l.Text = $"Trang {s.Page} / {s.Pages}   ·   {s.Words.ToString("N0", Vietnamese)} từ");
        var unsaved = new Label { Text = "Có thay đổi chưa lưu", FontSize = 12, TextColor = ShadcnColors.AccentAmber, VerticalOptions = LayoutOptions.Center };
        unsaved.SetBinding(IsVisibleProperty, nameof(WordPageViewModel.HasUnsavedChanges));
        var level = new ShadButton { FontSize = 12, Variant = ButtonVariant.Ghost, WidthRequest = 64, HeightRequest = 28, MinimumHeightRequest = 28, Padding = 0 };
        ToolTipProperties.SetText(level, "Chọn mức thu phóng");
        level.Clicked += (_, _) => Menu(level, 170, [("Vừa bề rộng", false, () => _viewModel.Run("zoom", "width")),
            .. Zooms.Select(z => ($"{z * 100:0}%", Math.Abs(z - _viewModel.State.Zoom) < 0.005, (Action)(() => _viewModel.Run("zoom", z))))]);
        Watch(level, (b, s) => b.Text = $"{s.Zoom * 100:0}% ▾");
        var bar = new Grid { ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 12, Padding = new Thickness(16, 2, 8, 2), HeightRequest = StatusHeight };
        bar.SetToken(BackgroundColorProperty, ShadToken.Card);
        bar.Add(pages, 0);
        bar.Add(new HorizontalStackLayout { Spacing = 12, HorizontalOptions = LayoutOptions.Center, Children = { BuildName(), unsaved } }, 1);
        bar.Add(Row(
            Small(LucideIcons.Expand, "Toàn màn hình (F11)", FullScreen.Toggle),
            Small(LucideIcons.ZoomOut, "Thu nhỏ (Ctrl -)", () => _viewModel.Run("zoom", "out")),
            level,
            Small(LucideIcons.ZoomIn, "Phóng to (Ctrl +)", () => _viewModel.Run("zoom", "in"))), 2);
        return bar;

        RibbonButton Small(string icon, string tip, Action run)
        {
            var button = Button(icon, tip, run);
            (button.WidthRequest, button.HeightRequest, button.Padding) = (30, 28, 0);
            return button;
        }
    }

    // ---- Dùng chung ----

    private T Watch<T>(T view, Action<T, WordState> show)
        where T : View
    {
        _watchers.Add(s => show(view, s));
        return view;
    }

    private RibbonButton Button(string icon, string tip, Action? run, string text = "", bool isLarge = false)
    {
        var button = new RibbonButton { Icon = icon, Text = text, IsLarge = isLarge };
        ToolTipProperties.SetText(button, tip);
        if (run is not null)
        {
            button.Clicked += (_, _) => run();
            _commands.TryAdd(NameOf(tip), run);
        }

        return button;
    }

    private static string NameOf(string tip) => tip.Split(['(', ':', ';', '.'])[0].Trim();

    /// <summary>Có <paramref name="text"/> thì là nút lớn.</summary>
    private RibbonButton Command(string icon, string tip, System.Windows.Input.ICommand command, string text = "") => Button(icon, tip, () => command.Execute(null), text, text.Length > 0);

    private RibbonButton Letter(string letter, FontAttributes look, string tip, string name)
    {
        var button = Button(string.Empty, tip, () => _viewModel.Run(name), letter);
        (button.FontAttributes, button.FontSize) = (look, 14);
        return button;
    }

    private RibbonButton Align(string icon, string tip, string value) =>
        Watch(Button(icon, tip, () => _viewModel.Run("align", value)), (b, s) => b.IsActive = s.Align == value);

    /// <summary>Nút lớn chạy một lệnh của editor.js.</summary>
    private RibbonButton Large(string icon, string tip, string text, string name, object? value = null) => Button(icon, tip, () => _viewModel.Run(name, value), text, isLarge: true);

    private RibbonButton Plain(string icon, string tip, string text, string name) => Button(icon, tip, () => _viewModel.Run(name), text);

    private RibbonButton Drop(string icon, string tip, double width, params (string Text, string Name, object? Value)[] items) => Drop(icon, tip, width, string.Empty, items);

    /// <summary>Nút mở danh sách lệnh; tên có ▾ là nút lớn.</summary>
    private RibbonButton Drop(string icon, string tip, double width, string text, params (string Text, string Name, object? Value)[] items)
    {
        var button = Button(icon, tip, null, text, text.EndsWith('▾'));
        button.HasMenu = icon != LucideIcons.ChevronDown;
        button.Clicked += (_, _) => Menu(button, width, items.Select(i => (i.Text, false, (Action)(() => _viewModel.Run(i.Name, i.Value)))));
        foreach (var (item, name, value) in items)
        {
            _commands.TryAdd($"{NameOf(tip)}: {item}", () => _viewModel.Run(name, value));
        }

        return button;
    }

    /// <summary>Mũi tên hẹp cạnh một nút, mở danh sách kiểu khác của nút đó.</summary>
    private RibbonButton Arrow(string tip, double width, params (string Text, string Name, object? Value)[] items)
    {
        var button = Drop(LucideIcons.ChevronDown, tip, width, items);
        (button.IconSize, button.MinimumWidthRequest, button.WidthRequest, button.Padding) = (10, 14, 14, 0);
        return button;
    }

    private static Dictionary<string, string> Look(string format, string text) => new() { ["fmt"] = format, ["text"] = text };

    private RibbonButton ColorButton(string icon, string tip, string none, string name, string text = "")
    {
        var button = Button(icon, tip, null, text);
        button.HasMenu = true;
        button.Clicked += (_, _) =>
        {
            OverlayHandle? handle = null;
            handle = Popover.ShowAt(button, ColorPalette.Build(none, color =>
            {
                handle?.Close();
                _viewModel.Run(name, color is { } value ? value.ToString("X6", CultureInfo.InvariantCulture) : null);
            }), ColorPalette.PanelWidth);
        };
        return button;
    }

    /// <summary>Các loại viền theo đúng thứ tự của Word; null là vạch ngăn.</summary>
    private static readonly (string Text, string Kind)?[] BorderKinds =
    [
        ("Viền Dưới", "bottom"), ("Viền Trên", "top"), ("Viền Trái", "left"), ("Viền Phải", "right"), null,
        ("Không Viền", "none"), ("Tất cả Viền", "all"), ("Viền Ngoài", "outside"), ("Viền Trong", "inside"), null,
        ("Viền Ngang Bên trong", "insideH"), ("Viền Dọc Bên trong", "insideV"), ("Viền Chéo Xuống", "tl2br"), ("Viền Chéo Lên", "tr2bl"),
    ];

    private RibbonButton BorderButton(string tip, string text = "")
    {
        var button = Button(LucideIcons.Grid2x2, tip, null, text);
        button.HasMenu = true;
        button.Clicked += (_, _) =>
        {
            var entries = BorderKinds.Select(k => k is { } kind
                ? Entry(kind.Text, () => _viewModel.Run("border", kind.Kind), picture: BorderIcon.Build(kind.Kind), isEnabled: _viewModel.State.InTable || kind.Kind is not ("insideV" or "tl2br" or "tr2bl"))
                : new MenuEntry { Kind = MenuEntryKind.Separator }).ToList();
            entries.AddRange(
            [
                new MenuEntry { Kind = MenuEntryKind.Separator },
                Entry("Đường kẻ Ngang", () => _viewModel.Run("rule"), LucideIcons.Minus),
                new MenuEntry { Kind = MenuEntryKind.Separator },
                Entry("Chèn Bảng…", () => ShowTablePicker(button), LucideIcons.Table),
                Entry("Xem Đường lưới", () => _viewModel.Run("grid"), _viewModel.State.ShowsGrid ? LucideIcons.Check : LucideIcons.Grid3x3),
                Entry("Viền và Tô nền…", () => _viewModel.Run("borderDialog"), LucideIcons.PaintBucket),
            ]);
            ShadMenu.Show(entries, new OverlayOptions { Anchor = button, Placement = OverlayPlacement.Bottom, Offset = 4 }, 236);
        };
        foreach (var kind in BorderKinds.OfType<(string Text, string Kind)>())
        {
            _commands.TryAdd(kind.Text, () => _viewModel.Run("border", kind.Kind));
        }

        _commands.TryAdd("Đường kẻ ngang", () => _viewModel.Run("rule"));
        _commands.TryAdd("Xem đường lưới của bảng", () => _viewModel.Run("grid"));
        _commands.TryAdd("Viền và tô nền", () => _viewModel.Run("borderDialog"));
        return button;

        static MenuEntry Entry(string text, Action run, string icon = "", View? picture = null, bool isEnabled = true)
        {
            var entry = new MenuEntry { Text = text, Icon = icon, Picture = picture, IsEnabled = isEnabled };
            entry.Clicked += (_, _) => run();
            return entry;
        }
    }

    private RibbonButton Spacing()
    {
        var button = Button(LucideIcons.ListChevronsUpDown, "Giãn dòng, khoảng cách giữa các đoạn", null);
        button.HasMenu = true;
        button.Clicked += (_, _) => Menu(button, 240,
        [
            .. Lines.Select(l => (l.ToString("0.0#", Vietnamese), Math.Abs(l - _viewModel.State.Line) < 0.02, (Action)(() => _viewModel.Run("line", $"a{(int)Math.Round(l * 240)}")))),
            ("Thêm khoảng trống trước đoạn", false, () => _viewModel.Run("before", 12)),
            ("Bỏ khoảng trống trước đoạn", false, () => _viewModel.Run("before", 0)),
            ("Thêm khoảng trống sau đoạn", false, () => _viewModel.Run("after", 8)),
            ("Bỏ khoảng trống sau đoạn", false, () => _viewModel.Run("after", 0)),
        ]);
        return button;
    }

    private static void Menu(View anchor, double width, IEnumerable<(string Text, bool IsOn, Action Run)> items) => ShadMenu.Show(items.Select(i =>
    {
        var entry = new MenuEntry { Text = i.Text, Icon = i.IsOn ? LucideIcons.Check : string.Empty };
        entry.Clicked += (_, _) => i.Run();
        return entry;
    }).ToList(), new OverlayOptions { Anchor = anchor, Placement = OverlayPlacement.Bottom, Offset = 4 }, width);

    /// <summary>Ô chọn có tìm kiếm, hiện giá trị ở chỗ con trỏ.</summary>
    private SearchSelect Choice(double width, string placeholder, string tip, Func<IEnumerable<string>> items, Func<WordState, string> read, Action<string> pick)
    {
        var box = new SearchSelect { WidthRequest = width, HeightRequest = 34, SearchPlaceholder = placeholder, ItemsSource = items() };
        ToolTipProperties.SetText(box, tip);
        box.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SearchSelect.SelectedItem) && !_isShowing && box.SelectedItem is { Length: > 0 } item)
            {
                pick(item);
            }
        };
        box.Closed += (_, _) => _viewModel.Editor?.FocusText(); // ô tìm vừa giữ bàn phím
        return Watch(box, (b, s) => b.SelectedItem = read(s));
    }

    private static string Number(double value) => value.ToString("0.#", Vietnamese);

    private static HorizontalStackLayout Row(params View[] views)
    {
        var row = new HorizontalStackLayout { Spacing = 2 };
        foreach (var view in views)
        {
            view.VerticalOptions = LayoutOptions.Center;
            row.Children.Add(view);
        }

        return row;
    }

    private static VerticalStackLayout Column(double spacing, params View[] views)
    {
        var column = new VerticalStackLayout { Spacing = spacing };
        foreach (var view in views)
        {
            column.Children.Add(view);
        }

        return column;
    }

    private static RibbonGroup Group(string title, View body) => new() { Title = title, Body = body };

    private static RibbonGroup Group(string title, View body, string tip, Action open)
    {
        var group = Group(title, body);
        group.AddLauncher(tip, open);
        return group;
    }

    private static RibbonPanel Panel(string id, params RibbonGroup[] groups)
    {
        var panel = new RibbonPanel { StyleId = id };
        foreach (var group in groups)
        {
            panel.Children.Add(group);
        }

        return panel;
    }

    private static Label Muted()
    {
        var label = new Label { FontSize = 12, VerticalOptions = LayoutOptions.Center };
        label.SetToken(Label.TextColorProperty, ShadToken.MutedForeground);
        return label;
    }
}
