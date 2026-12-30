using Microsoft.Maui.Controls.Shapes;
using PdfTricc.Application.Common.Interfaces;
using PdfTricc.Application.Common.Models;
using PdfTricc.Application.Common.Word;
using PdfTricc.Features.Editor.Services;
using PdfTricc.UI.Controls;
using PdfTricc.UI.Themes;

namespace PdfTricc.Features.Editor.Views;

/// <summary>
/// Màn chuyển sang Word, phủ lên vùng xem: bên trái là trang gốc có đánh dấu những gì app nhận ra (bấm vào để sửa), hoặc bản Word sẽ tạo ra;
/// bên phải là các lựa chọn.
/// </summary>
internal sealed class WordView : ContentView
{
    private const double ChipSize = 30;
    private const string Source = "Bản gốc";
    private const string Result = "Bản Word";

    private static readonly Color HeadingColor = Color.FromArgb("#7E22CE");
    private static readonly Color TableColor = Color.FromArgb("#15803D");
    private static readonly Color PictureColor = Color.FromArgb("#C2410C");
    private static readonly Color EdgeColor = Color.FromArgb("#64748B");
    private static readonly Color TextColor = Color.FromArgb("#0265DC");

    private readonly EditorPageViewModel _viewModel;
    private readonly PdfPagesView _pages = new();
    private readonly PdfPagesView _result = new() { IsVisible = false };
    private readonly SegmentedControl _tabs = new() { ItemsSource = new[] { Source, Result }, SelectedItem = Source };
    private readonly Label _count = Muted(string.Empty);
    private readonly Border _waiting;
    private readonly Label _waitingText = new() { FontSize = 13, VerticalOptions = LayoutOptions.Center };
    private readonly Border _flow;
    private readonly Border _exact;
    private readonly Row _headings = new(LucideIcons.Heading, "Tiêu đề", HeadingColor, "Để Word tự làm mục lục và khung dẫn hướng");
    private readonly Row _tables = new(LucideIcons.Table, "Bảng", TableColor, "Tắt thì bảng thành chữ thường, các cột cách nhau bằng tab");
    private readonly Row _pictures = new(LucideIcons.Image, "Hình", PictureColor, "Tắt thì chỉ lấy chữ");
    private readonly Row _edges = new(LucideIcons.PanelTopBottomDashed, "Đầu và chân trang", EdgeColor, "Phần lặp lại ở mọi trang, cả số trang");
    private readonly Input _pagesBox = new() { Placeholder = "Mọi trang" };
    private readonly Border _scan;
    private readonly Label _scanText = Muted(string.Empty);
    private readonly ShadButton _convert;
    private readonly Dictionary<int, Marks> _marks = [];
    private readonly Dictionary<int, Border> _chips = [];

    private WordDraft? _draft;
    private IPdfDocument? _read; // file và lần sửa mà _draft đọc từ đó
    private int _readVersion;
    private CancellationTokenSource? _reading;
    private CancellationTokenSource? _previewing;
    private bool _resultStale = true;
    private bool _syncing;
    private bool _following;

    public WordView(EditorPageViewModel viewModel)
    {
        _viewModel = viewModel;
        BindingContext = viewModel;
        _pages.SetBinding(PdfPagesView.ContentVersionProperty, new Binding(nameof(EditorPageViewModel.ContentVersion)));
        _pages.SetBinding(PdfPagesView.CurrentPageProperty, new Binding(nameof(EditorPageViewModel.CurrentPage), BindingMode.TwoWay));
        _pages.Arranged += (_, _) => PlaceMarks();
        _pages.VisiblePagesChanged += (_, _) => PlaceMarks();
        _pages.PageHovered += (_, at) => Hover(at);
        _pages.PagePressed += (_, at) => Press(at);
        _result.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PdfPagesView.CurrentPage) && _result.IsVisible && !_following && Kept() is { Count: > 0 } kept)
            {
                _following = true;
                viewModel.CurrentPage = kept[Math.Min(_result.CurrentPage, kept.Count - 1)];
                _following = false;
            }
        };
        foreach (var view in new[] { _pages, _result })
        {
            view.SetBinding(PdfPagesView.ZoomProperty, new Binding(nameof(EditorPageViewModel.Zoom), BindingMode.TwoWay)); // thanh phóng to ở đáy dùng chung
            view.ZoomRequested += (_, larger) => (larger ? viewModel.ZoomInCommand : viewModel.ZoomOutCommand).Execute(null);
        }

        _tabs.IsVisible = EditorPageViewModel.CanPreviewWord;
        _tabs.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SegmentedControl.SelectedItem))
            {
                ShowTab();
            }
        };
        _waiting = Box(new HorizontalStackLayout { Spacing = 12, Padding = new Thickness(8, 6), Children = { new Spinner { VerticalOptions = LayoutOptions.Center }, _waitingText } });
        _waiting.SetToken(BackgroundColorProperty, ShadToken.Popover);
        (_waiting.HorizontalOptions, _waiting.VerticalOptions, _waiting.IsVisible) = (LayoutOptions.Center, LayoutOptions.Center, false);

        _flow = Choice(LucideIcons.WrapText, "Dễ sửa", "Chữ chảy tự nhiên qua các trang như file tự gõ", WordLayout.Flow);
        _exact = Choice(LucideIcons.LayoutTemplate, "Giống bản gốc", "Mọi thứ đứng đúng chỗ như trên trang PDF, sửa nhiều sẽ khó hơn", WordLayout.Exact);
        foreach (var row in new[] { _headings, _tables, _pictures, _edges })
        {
            row.Changed += (_, _) => ReadOptions();
        }

        SemanticProperties.SetDescription(_pagesBox, "Các trang đưa sang Word");
        ToolTipProperties.SetText(_pagesBox, "Ví dụ 2-5, 8");
        _pagesBox.TextChanged += (_, _) => TypePages();
        _scan = Box(new HorizontalStackLayout { Spacing = 10, Children = { Glyph(LucideIcons.ScanText, 18, ShadToken.MutedForeground), _scanText } });
        _convert = new ShadButton { Text = "Chuyển sang Word", HeightRequest = 44, CornerRadius = 22 };
        var icon = new FontImageSource { FontFamily = ShadTheme.FontIcon, Glyph = LucideIcons.FileOutput, Size = 16 };
        icon.SetToken(FontImageSource.ColorProperty, ShadToken.PrimaryForeground);
        (_convert.ImageSource, _convert.ContentLayout) = (icon, new Button.ButtonContentLayout(Button.ButtonContentLayout.ImagePosition.Left, 8));
        _convert.Clicked += (_, _) => ConvertAsync().FireAndForget();
        Content = Build();

        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(EditorPageViewModel.Organize) or nameof(EditorPageViewModel.Document))
            {
                Show();
            }
            else if (e.PropertyName is nameof(EditorPageViewModel.ContentVersion) && viewModel.IsConvertingWord)
            {
                ReadAsync().FireAndForget();
            }
            else if (e.PropertyName is nameof(EditorPageViewModel.CurrentPage))
            {
                FollowPage();
            }
            else if (e.PropertyName is nameof(EditorPageViewModel.IsBusy))
            {
                Refresh();
            }
        };
        Show();
    }

    // ---- Dựng màn ----

    private Grid Build()
    {
        var top = new Grid { ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star)], ColumnSpacing = 14, Padding = new Thickness(24, 8, 16, 6), HeightRequest = 50 };
        _count.VerticalOptions = LayoutOptions.Center;
        top.Add(_tabs, 0);
        top.Add(_count, 1);
        var left = new Grid { RowDefinitions = [new(GridLength.Auto), new(GridLength.Star)] };
        left.Add(top, 0, 0);
        left.Add(_pages, 0, 1);
        left.Add(_result, 0, 1);
        left.Add(_waiting, 0, 1);

        var close = new RibbonButton { Icon = LucideIcons.X, IconSize = 17, WidthRequest = 32, HeightRequest = 32, Padding = 0 };
        ToolTipProperties.SetText(close, "Quay lại trang đang xem (Esc)");
        SemanticProperties.SetDescription(close, "Đóng");
        close.Clicked += (_, _) => _viewModel.Organize = OrganizeMode.None;
        var head = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)], Padding = new Thickness(20, 14, 12, 14) };
        head.Add(new HorizontalStackLayout
        {
            Spacing = 10,
            Children =
            {
                new Image { Source = AppIcons.Word, WidthRequest = 22, HeightRequest = 22, VerticalOptions = LayoutOptions.Center },
                new Label { Text = "PDF sang Word", FontSize = 15, FontFamily = ShadTheme.FontSemibold, VerticalOptions = LayoutOptions.Center },
            },
        }, 0);
        head.Add(close, 1);

        var kinds = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Star)], ColumnSpacing = 10 };
        kinds.Add(_flow, 0);
        kinds.Add(_exact, 1);
        var pages = new Grid { ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star)], ColumnSpacing = 10 };
        pages.Add(Glyph(LucideIcons.Files, 18, ShadToken.MutedForeground), 0);
        pages.Add(_pagesBox, 1);
        var body = new VerticalStackLayout { Spacing = 14, Padding = new Thickness(20, 0), Children = { kinds, Box(new VerticalStackLayout { Children = { _headings, _tables, _pictures, _edges } }), pages, _scan } };
        _convert.Margin = new Thickness(20, 14, 20, 18);

        var side = new Grid { WidthRequest = 300, RowDefinitions = [new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto)] };
        side.SetToken(BackgroundColorProperty, ShadToken.Card);
        side.Add(head, 0, 0);
        var scroll = new ScrollView { Content = body };
#if WINDOWS
        // Không có dòng này thì bấm chỗ nào trong bảng, Windows cũng đưa con trỏ vào ô nhập trang.
        scroll.HandlerChanged += (_, _) =>
        {
            if (scroll.Handler?.PlatformView is Microsoft.UI.Xaml.Controls.ScrollViewer native)
            {
                (native.IsTabStop, native.UseSystemFocusVisuals) = (true, false);
            }
        };
#endif
        side.Add(scroll, 0, 1);
        side.Add(_convert, 0, 2);
        var line = new BoxView { WidthRequest = ShadTheme.Hairline, HorizontalOptions = LayoutOptions.Start, InputTransparent = true };
        line.SetToken(BoxView.ColorProperty, ShadToken.Border);
        side.Add(line, 0, 0);
        Grid.SetRowSpan(line, 3);

        var grid = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)] };
        grid.SetAppThemeColor(BackgroundColorProperty, ShadcnColors.Secondary, ShadcnColors.DarkMuted); // cùng nền với vùng xem
        grid.Add(left, 0);
        grid.Add(side, 1);
        return grid;
    }

    private Border Choice(string icon, string name, string tip, WordLayout layout)
    {
        var card = new Border
        {
            HeightRequest = 84,
            StrokeShape = new RoundRectangle { CornerRadius = 12 },
            Content = new VerticalStackLayout
            {
                Spacing = 8,
                VerticalOptions = LayoutOptions.Center,
                Children = { Glyph(icon, 24, ShadToken.Primary), new Label { Text = name, FontSize = 13, FontFamily = ShadTheme.FontSemibold, HorizontalOptions = LayoutOptions.Center } },
            },
        };
        ToolTipProperties.SetText(card, tip);
        SemanticProperties.SetDescription(card, name);
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, _) =>
        {
            if (_draft is { } draft && draft.Options.Layout != layout)
            {
                draft.Options = draft.Options with { Layout = layout };
                Changed();
            }
        };
        card.GestureRecognizers.Add(tap);
        return card;
    }

    private static Label Muted(string text)
    {
        var label = new Label { Text = text, FontSize = 13 };
        label.SetToken(Label.TextColorProperty, ShadToken.MutedForeground);
        return label;
    }

    private static Label Glyph(string icon, double size, ShadToken color)
    {
        var label = new Label { Text = icon, FontFamily = ShadTheme.FontIcon, FontSize = size, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
        label.SetToken(Label.TextColorProperty, color);
        return label;
    }

    private static Border Box(View content)
    {
        var box = new Border { Padding = new Thickness(12, 8), StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 12 }, Content = content };
        box.SetToken(BackgroundColorProperty, ShadToken.Muted);
        return box;
    }

    /// <summary>Một dòng bật tắt; biểu tượng mang màu của dấu trên trang nên không cần chú thích riêng.</summary>
    private sealed class Row : Grid
    {
        private readonly ShadSwitch _switch = new() { IsToggled = true, OnText = string.Empty, OffText = string.Empty, HorizontalOptions = LayoutOptions.End, VerticalOptions = LayoutOptions.Center };
        private readonly Label _count = Muted(string.Empty);

        public Row(string icon, string name, Color color, string tip)
        {
            (HeightRequest, ColumnSpacing) = (40, 10);
            ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto)];
            this.Add(new Label { Text = icon, FontFamily = ShadTheme.FontIcon, FontSize = 17, TextColor = color, VerticalOptions = LayoutOptions.Center }, 0);
            this.Add(new Label { Text = name, FontSize = 13, VerticalOptions = LayoutOptions.Center }, 1);
            _count.VerticalOptions = LayoutOptions.Center;
            this.Add(_count, 2);
            this.Add(_switch, 3);
            ToolTipProperties.SetText(this, tip);
            SemanticProperties.SetDescription(_switch, name);
            _switch.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(ShadSwitch.IsToggled))
                {
                    Changed?.Invoke(this, EventArgs.Empty);
                }
            };
        }

        public event EventHandler? Changed;

        public bool IsOn
        {
            get => _switch.IsToggled;
            set => _switch.IsToggled = value;
        }

        public int Found
        {
            set
            {
                _count.Text = value > 0 ? $"{value}" : string.Empty;
                (Opacity, InputTransparent) = value > 0 ? (1, false) : (0.45, true); // file không có thứ này
            }
        }
    }

    // ---- Đọc file ----

    private void Show()
    {
        var open = _viewModel.IsConvertingWord && _viewModel.Document is not null;
        var opening = open && !IsVisible;
        IsVisible = open;
        _pages.Document = open ? _viewModel.Document : null;
        if (!open)
        {
            _reading?.Cancel();
            _previewing?.Cancel();
            CloseResult();
            _syncing = true;
            _tabs.SelectedItem = Source;
            _syncing = false;
            (_pages.IsVisible, _result.IsVisible) = (true, false);
            if (_viewModel.Document is null || !ReferenceEquals(_viewModel.Document, _read))
            {
                (_draft, _read) = (null, null);
            }

            return;
        }

        if (opening)
        {
            Motion.Enter(this);
        }

        ReadAsync().FireAndForget();
    }

    private async Task ReadAsync()
    {
        if (_viewModel.Document is not { } document || (_draft is not null && ReferenceEquals(_read, document) && _readVersion == _viewModel.ContentVersion))
        {
            Refresh();
            PlaceMarks();
            return;
        }

        var before = ReferenceEquals(_read, document) ? _draft : null;
        _reading?.Cancel();
        var cancel = _reading = new CancellationTokenSource();
        (_draft, _read, _readVersion, _resultStale) = (null, document, _viewModel.ContentVersion, true);
        Refresh();
        ClearMarks();
        var total = document.Pages.Count;
        Wait($"Đang đọc trang 1/{total}…");
        try
        {
            var draft = await WordDraft.ReadAsync(document, done => _waitingText.Text = $"Đang đọc trang {Math.Min(done + 1, total)}/{total}…", cancel.Token);
            if (cancel.IsCancellationRequested)
            {
                return;
            }

            if (before is not null)
            {
                (draft.Options, draft.Tables) = (before.Options, before.Tables); // vừa sửa trang: giữ các lựa chọn chung
            }

            _draft = draft;
            Wait(null);
            _syncing = true;
            _pagesBox.Text = string.Empty;
            _syncing = false;
            Refresh();
            PlaceMarks();
            if (_result.IsVisible)
            {
                PreviewAsync().FireAndForget();
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException || cancel.IsCancellationRequested)
        {
            // Đã đóng màn hoặc file vừa đổi: lần đọc sau lo tiếp.
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Không đọc được bố cục để chuyển sang Word");
            Wait(null);
            _count.Text = "Không đọc được file này";
        }
    }

    private void Wait(string? text)
    {
        _waiting.IsVisible = text is not null;
        _waitingText.Text = text ?? string.Empty;
    }

    // ---- Lựa chọn ----

    private void ReadOptions()
    {
        if (_syncing || _draft is not { } draft)
        {
            return;
        }

        draft.Options = draft.Options with { Headings = _headings.IsOn, Pictures = _pictures.IsOn, Headers = _edges.IsOn };
        draft.Tables = _tables.IsOn;
        Changed();
    }

    private void TypePages()
    {
        if (_syncing || _draft is not { } draft)
        {
            return;
        }

        var total = draft.Content.Pages.Count;
        var kept = string.IsNullOrWhiteSpace(_pagesBox.Text) ? [.. Enumerable.Range(0, total)] : PageList.Parse(_pagesBox.Text, total);
        if (kept is null)
        {
            return; // đang gõ dở; lúc bấm chuyển mới báo sai
        }

        draft.Skipped.Clear();
        draft.Skipped.UnionWith(Enumerable.Range(0, total).Except(kept));
        Changed();
    }

    private void TogglePage(int page)
    {
        if (_draft is not { } draft)
        {
            return;
        }

        if (!draft.Skipped.Remove(page))
        {
            draft.Skipped.Add(page);
        }

        _syncing = true;
        _pagesBox.Text = draft.Skipped.Count == 0 ? string.Empty : Ranges([.. Enumerable.Range(0, draft.Content.Pages.Count).Where(p => !draft.Skipped.Contains(p))]);
        _syncing = false;
        Changed();
    }

    private static string Ranges(List<int> pages)
    {
        var parts = new List<string>();
        for (var i = 0; i < pages.Count; i++)
        {
            var from = i;
            while (i + 1 < pages.Count && pages[i + 1] == pages[i] + 1)
            {
                i++;
            }

            parts.Add(from == i ? $"{pages[from] + 1}" : $"{pages[from] + 1}-{pages[i] + 1}");
        }

        return string.Join(", ", parts);
    }

    private void Changed()
    {
        _resultStale = true;
        Refresh();
        PlaceMarks();
        if (_result.IsVisible)
        {
            PreviewAsync().FireAndForget();
        }
    }

    private void Refresh()
    {
        var draft = _draft;
        _convert.IsEnabled = draft is { PageCount: > 0 } && !_viewModel.IsBusy;
        foreach (var (card, layout) in new[] { (_flow, WordLayout.Flow), (_exact, WordLayout.Exact) })
        {
            var chosen = (draft?.Options.Layout ?? WordLayout.Flow) == layout;
            card.StrokeThickness = chosen ? 2 : ShadTheme.Hairline;
            card.SetTokenBrush(Border.StrokeProperty, chosen ? ShadToken.Primary : ShadToken.Border);
        }

        _scan.IsVisible = false;
        if (draft is null)
        {
            _count.Text = string.Empty;
            return;
        }

        var blocks = draft.Content.Pages.Where(p => !draft.Skipped.Contains(p.Index)).SelectMany(p => WordEdits.Blocks(p).Select(b => Look(p.Index, b))).ToList();
        _syncing = true;
        (_headings.IsOn, _pictures.IsOn, _edges.IsOn, _tables.IsOn) = (draft.Options.Headings, draft.Options.Pictures, draft.Options.Headers, draft.Tables);
        _syncing = false;
        _headings.Found = blocks.Count(b => b is Kind.Heading);
        _tables.Found = blocks.Count(b => b is Kind.Table);
        _pictures.Found = blocks.Count(b => b is Kind.Picture);
        _edges.Found = draft.Content.Pages.Count(p => p.Header.Count + p.Footer.Count > 0);
        var total = draft.Content.Pages.Count;
        _count.Text = draft.Skipped.Count == 0 ? $"{total} trang" : $"{draft.PageCount}/{total} trang";
        var scans = draft.Content.Pages.Count(p => p.IsScan && !draft.Skipped.Contains(p.Index));
        _scan.IsVisible = scans > 0;
        _scanText.Text = scans == total ? "File chụp ảnh, không có chữ để sửa" : $"{scans} trang chụp ảnh, giữ là hình";
    }

    // ---- Dấu trên trang ----

    private enum Kind
    {
        Text,
        Heading,
        Table,
        Picture,
        Edge,
        Dropped,
    }

    /// <summary>Khối này sẽ thành gì, đã tính cả lựa chọn riêng. Chưa kể các công tắc chung.</summary>
    private Kind Look(int page, WordBlock block)
    {
        WordChoice? choice = _draft!.Choices.TryGetValue((page, block.Bounds), out var chosen) ? chosen : null;
        return choice switch
        {
            WordChoice.Drop => Kind.Dropped,
            WordChoice.Picture => Kind.Picture,
            WordChoice.Text or WordChoice.Normal => Kind.Text,
            WordChoice.Heading1 or WordChoice.Heading2 or WordChoice.Heading3 => Kind.Heading,
            _ => block switch
            {
                WordParagraph { Heading: > 0 } => Kind.Heading,
                WordTable { HasLines: true } => Kind.Table,
                WordPicture => Kind.Picture,
                _ => Kind.Text,
            },
        };
    }

    /// <summary>Công tắc chung đang tắt nên khối này sang Word như chữ thường: không đánh dấu, để khỏi tưởng là bị bỏ.</summary>
    private bool BecomesText(int page, WordBlock block, Kind kind) => kind switch
    {
        Kind.Heading => !_draft!.Options.Headings,
        Kind.Table => !_draft!.Tables && !_draft.Choices.ContainsKey((page, block.Bounds)),
        _ => false,
    };

    private void ClearMarks()
    {
        foreach (var view in _marks.Values.Cast<View>().Concat(_chips.Values))
        {
            _pages.RemoveOverlay(view);
        }

        _marks.Clear();
        _chips.Clear();
    }

    private void PlaceMarks()
    {
        if (_draft is not { } draft || !IsVisible || !ReferenceEquals(_read, _viewModel.Document))
        {
            return;
        }

        var visible = _pages.VisiblePages.Where(p => p < draft.Content.Pages.Count).ToHashSet();
        foreach (var page in _marks.Keys.Where(p => !visible.Contains(p)).ToList())
        {
            _pages.RemoveOverlay(_marks[page]);
            _pages.RemoveOverlay(_chips[page]);
            _marks.Remove(page);
            _chips.Remove(page);
        }

        var scale = _pages.PixelsPerPoint;
        foreach (var page in visible)
        {
            if (!_marks.TryGetValue(page, out var marks))
            {
                _marks[page] = marks = new Marks();
                _chips[page] = Chip();
            }

            var (content, skipped) = (draft.Content.Pages[page], draft.Skipped.Contains(page));
            marks.Show(scale, skipped,
            [
                .. content.Header.Concat(content.Footer).Select(b => (b.Bounds, ColorOf(Kind.Edge), !draft.Options.Headers)),
                .. WordEdits.Blocks(content).Select(b => (Block: b, Kind: Look(page, b))).Where(b => b.Kind != Kind.Text && !BecomesText(page, b.Block, b.Kind))
                    .Select(b => (b.Block.Bounds, ColorOf(b.Kind), b.Kind == Kind.Dropped || (b.Kind == Kind.Picture && b.Block is WordPicture && !draft.Options.Pictures))),
            ]);
            _pages.PlaceOverlay(marks, page, new Rect(0, 0, content.Size.Width * scale, content.Size.Height * scale));
            var chip = _chips[page];
            ((Label)chip.Content!).Text = skipped ? string.Empty : LucideIcons.Check;
            if (skipped)
            {
                chip.BackgroundColor = Colors.White; // trang luôn trắng, cả ở nền tối
            }
            else
            {
                chip.SetToken(BackgroundColorProperty, ShadToken.Primary);
            }

            chip.SetTokenBrush(Border.StrokeProperty, skipped ? ShadToken.Input : ShadToken.Primary);
            _pages.PlaceOverlay(chip, page, ChipPlace(content.Size.Width * scale));
        }
    }

    private static Color ColorOf(Kind kind) => kind switch
    {
        Kind.Heading => HeadingColor,
        Kind.Table => TableColor,
        Kind.Picture => PictureColor,
        Kind.Text => TextColor,
        _ => EdgeColor,
    };

    private static Rect ChipPlace(double width) => new(width - ChipSize - 12, 12, ChipSize, ChipSize);

    private static Border Chip() => new()
    {
        InputTransparent = true, // bấm được xử lý chung với bấm trang, xem Press
        StrokeThickness = 1.5,
        StrokeShape = new RoundRectangle { CornerRadius = ChipSize / 2 },
        Content = new Label { FontFamily = ShadTheme.FontIcon, FontSize = 16, TextColor = Colors.White, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center },
    };

    private bool IsOnChip(PagePoint at) => _draft is { } draft && at.Page < draft.Content.Pages.Count && _pages.PixelsPerPoint is var scale
        && ChipPlace(draft.Content.Pages[at.Page].Size.Width * scale).Inflate(4, 4).Contains(at.X * scale, at.Y * scale);

    private WordBlock? BlockAt(PagePoint at)
    {
        if (_draft is not { } draft || at.Page >= draft.Content.Pages.Count || draft.Skipped.Contains(at.Page) || IsOnChip(at))
        {
            return null;
        }

        // Hình nền phủ cả trang thì chữ nằm trên nó phải được chọn trước.
        return WordEdits.Blocks(draft.Content.Pages[at.Page]).Where(b => b.Bounds.X - 3 <= at.X && b.Bounds.Right + 3 >= at.X && b.Bounds.Y - 3 <= at.Y && b.Bounds.Bottom + 3 >= at.Y)
            .MinBy(b => b.Bounds.Width * b.Bounds.Height);
    }

    private void Hover(PagePoint? at)
    {
        var block = at is { } point ? BlockAt(point) : null;
        foreach (var (page, marks) in _marks)
        {
            marks.Point(page == at?.Page && block is not null ? (block.Bounds, ColorOf(Look(page, block))) : null);
        }
    }

    private void Press(PagePoint? at)
    {
        if (at is not { } point)
        {
            return;
        }

        if (IsOnChip(point))
        {
            TogglePage(point.Page);
        }
        else if (BlockAt(point) is { } block)
        {
            OpenMenu(point, block);
        }
    }

    private void OpenMenu(PagePoint at, WordBlock block)
    {
        var key = (at.Page, block.Bounds);
        WordChoice? now = _draft!.Choices.TryGetValue(key, out var chosen) ? chosen : null;
        var level = now switch
        {
            WordChoice.Heading1 => 1,
            WordChoice.Heading2 => 2,
            WordChoice.Heading3 => 3,
            null => (block as WordParagraph)?.Heading ?? 0,
            _ => 0,
        };
        List<MenuEntry> entries = block switch
        {
            WordParagraph =>
            [
                Entry("Chữ thường", now is null or WordChoice.Normal && level == 0, WordChoice.Normal),
                Entry("Tiêu đề 1", level == 1, WordChoice.Heading1),
                Entry("Tiêu đề 2", level == 2, WordChoice.Heading2),
                Entry("Tiêu đề 3", level == 3, WordChoice.Heading3),
                Entry("Giữ thành hình", now == WordChoice.Picture, WordChoice.Picture),
            ],
            WordTable { HasLines: true } =>
            [
                Entry("Bảng", now == WordChoice.Table || (now is null && _draft.Tables), WordChoice.Table),
                Entry("Chuyển thành chữ", now == WordChoice.Text || (now is null && !_draft.Tables), WordChoice.Text),
                Entry("Giữ thành hình", now == WordChoice.Picture, WordChoice.Picture),
            ],
            WordTable =>
            [
                Entry("Chữ thường", now is null, null),
                Entry("Giữ thành hình", now == WordChoice.Picture, WordChoice.Picture),
            ],
            _ => [Entry("Giữ lại", now is null, null)],
        };
        entries.Add(new MenuEntry { Kind = MenuEntryKind.Separator });
        entries.Add(Entry("Không đưa sang Word", now == WordChoice.Drop, WordChoice.Drop));
        if (ShadMenu.ShowContext(_pages, _pages.PositionOf(at), null, entries, 210) is { } menu)
        {
            Action close = menu.Close;
            _viewModel.CloseMenu = close; // Esc đóng menu trước, chưa đóng màn này
            menu.Closed += (_, _) =>
            {
                if (_viewModel.CloseMenu == close)
                {
                    _viewModel.CloseMenu = null;
                }
            };
        }

        MenuEntry Entry(string text, bool isNow, WordChoice? choice)
        {
            var entry = new MenuEntry { Text = text, Kind = MenuEntryKind.Checkbox, IsChecked = isNow };
            entry.Clicked += (_, _) =>
            {
                if (_draft is not { } draft)
                {
                    return;
                }

                if (choice is { } value)
                {
                    draft.Choices[key] = value;
                }
                else
                {
                    draft.Choices.Remove(key);
                }

                Changed();
            };
            return entry;
        }
    }

    /// <summary>Lớp vẽ dấu của một trang.</summary>
    private sealed class Marks : GraphicsView, IDrawable
    {
        private IReadOnlyList<(PdfRect Area, Color Color, bool IsOff)> _items = [];
        private (PdfRect Area, Color Color)? _pointed;
        private double _scale = 1;
        private bool _skipped;

        public Marks()
        {
            (InputTransparent, Drawable) = (true, this);
        }

        public void Show(double scale, bool skipped, IReadOnlyList<(PdfRect, Color, bool)> items)
        {
            (_scale, _skipped, _items) = (scale, skipped, items);
            Invalidate();
        }

        public void Point((PdfRect Area, Color Color)? at)
        {
            if (_pointed != at)
            {
                _pointed = at;
                Invalidate();
            }
        }

        public void Draw(ICanvas canvas, RectF dirtyRect)
        {
            if (_skipped)
            {
                canvas.FillColor = Color.FromRgba(128, 128, 128, 150);
                canvas.FillRectangle(dirtyRect);
                return;
            }

            canvas.StrokeSize = 1.5f;
            foreach (var (area, color, isOff) in _items)
            {
                var box = Box(area);
                canvas.StrokeColor = isOff ? EdgeColor.WithAlpha(0.7f) : color.WithAlpha(0.85f);
                canvas.StrokeDashPattern = isOff ? [4, 3] : null;
                canvas.FillColor = isOff ? Color.FromRgba(255, 255, 255, 165) : color.WithAlpha(0.07f);
                canvas.FillRoundedRectangle(box, 4);
                canvas.DrawRoundedRectangle(box, 4);
            }

            if (_pointed is { } pointed)
            {
                canvas.StrokeDashPattern = null;
                canvas.StrokeColor = pointed.Color;
                canvas.FillColor = pointed.Color.WithAlpha(0.12f);
                canvas.FillRoundedRectangle(Box(pointed.Area), 4);
                canvas.DrawRoundedRectangle(Box(pointed.Area), 4);
            }
        }

        private RectF Box(PdfRect a) => new((float)(a.X * _scale) - 3, (float)(a.Y * _scale) - 2, (float)(a.Width * _scale) + 6, (float)(a.Height * _scale) + 4);
    }

    // ---- Xem trước bản Word ----

    private void ShowTab()
    {
        if (_syncing)
        {
            return;
        }

        var result = Equals(_tabs.SelectedItem, Result);
        (_pages.IsVisible, _result.IsVisible) = (!result, result);
        if (!result)
        {
            _previewing?.Cancel();
            if (_draft is not null)
            {
                Wait(null);
            }

            PlaceMarks();
        }
        else if (_resultStale || _result.Document is null)
        {
            PreviewAsync().FireAndForget();
        }
        else
        {
            FollowPage();
        }
    }

    /// <summary>Các trang gốc có mặt trong bản Word, theo thứ tự.</summary>
    private List<int> Kept() => _draft is { } draft ? [.. draft.Content.Pages.Select(p => p.Index).Where(p => !draft.Skipped.Contains(p))] : [];

    /// <summary>Bản Word đứng ở cùng trang với bản gốc. Chữ có thể dồn sang trang khác nên chỉ gần đúng.</summary>
    private void FollowPage()
    {
        if (_following || !_result.IsVisible || _result.Document is not { } made)
        {
            return;
        }

        _following = true;
        _result.CurrentPage = Math.Min(Kept().Count(p => p < _viewModel.CurrentPage), made.Pages.Count - 1);
        _following = false;
    }

    private async Task PreviewAsync()
    {
        if (_draft is not { } draft)
        {
            return; // đọc xong sẽ tự gọi lại
        }

        _previewing?.Cancel();
        var cancel = _previewing = new CancellationTokenSource();
        if (draft.PageCount == 0)
        {
            CloseResult();
            Wait(null);
            return;
        }

        Wait("Word đang dàn trang…");
        try
        {
            await Task.Delay(350, cancel.Token); // bật tắt liền mấy cái thì chỉ làm một lần
            _resultStale = false;
            var made = await _viewModel.PreviewWordAsync(draft, cancel.Token);
            if (cancel.IsCancellationRequested || made is null)
            {
                _resultStale = true;
                if (made is not null)
                {
                    await made.DisposeAsync();
                }

                return;
            }

            var old = _result.Document;
            _result.Document = made;
            FollowPage();
            if (old is not null)
            {
                await old.DisposeAsync();
            }

            Wait(null);
        }
        catch (OperationCanceledException)
        {
            _resultStale = true;
        }
        catch (Exception ex)
        {
            _resultStale = true;
            Log.Error(ex, "Không xem trước được bản Word");
            if (!cancel.IsCancellationRequested)
            {
                Wait(null);
                _syncing = true;
                _tabs.SelectedItem = Source;
                _syncing = false;
                (_pages.IsVisible, _result.IsVisible) = (true, false);
                _viewModel.WarnNoPreview();
            }
        }
    }

    private void CloseResult()
    {
        _resultStale = true;
        if (_result.Document is { } old)
        {
            _result.Document = null;
            old.DisposeAsync().AsTask().FireAndForget();
        }
    }

    private async Task ConvertAsync()
    {
        if (_draft is not { PageCount: > 0 } draft || _viewModel.IsBusy)
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(_pagesBox.Text) && PageList.Parse(_pagesBox.Text, draft.Content.Pages.Count) is null)
        {
            _viewModel.WarnPages(draft.Content.Pages.Count);
            return;
        }

        await _viewModel.SaveWordAsync(draft);
    }
}
