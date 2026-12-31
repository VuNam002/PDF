using System.Collections.Specialized;
using Microsoft.Maui.Controls.Shapes;
using PdfTricc.Application.Common.Ai;
using PdfTricc.Features.AiChat.Pages;
using PdfTricc.Features.AiChat.Services;
using PdfTricc.Features.Editor.Services;
using PdfTricc.Infrastructure.Ai;
using PdfTricc.UI.Controls;
using PdfTricc.UI.Themes;

namespace PdfTricc.Features.AiChat.Views;

/// <summary>Khung chat AI bên phải, kiểu VS Code: hỏi đáp về file PDF đang mở.</summary>
internal sealed class ChatPanel : ContentView
{
    private readonly ChatViewModel _viewModel;
    private readonly VerticalStackLayout _list = new() { Spacing = 10, Padding = new Thickness(10, 10, 10, 14) };
    private readonly ScrollView _scroll;
    private readonly Dictionary<ChatTurn, View> _views = [];
    private readonly Label _provider = new() { FontSize = 12, VerticalOptions = LayoutOptions.Center, LineBreakMode = LineBreakMode.TailTruncation, MaxLines = 1 };
    private readonly Border _picker = new() { Padding = new Thickness(8, 5), StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 8 }, HorizontalOptions = LayoutOptions.Start, VerticalOptions = LayoutOptions.Center };

    private readonly ProgressRing _ring = new() { WidthRequest = 20, HeightRequest = 20, Thickness = 3.5, InputTransparent = true, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
    private readonly Border _quota = new() { WidthRequest = 30, HeightRequest = 30, Padding = 0, StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 8 }, BackgroundColor = Colors.Transparent, VerticalOptions = LayoutOptions.Center, IsVisible = false };

    public ChatPanel(ChatViewModel viewModel)
    {
        _viewModel = viewModel;
        BindingContext = viewModel;
        WidthRequest = 340;

        _scroll = new ScrollView { Content = _list, VerticalOptions = LayoutOptions.Fill };

        var grid = new Grid { RowDefinitions = [new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto)] };
        grid.Add(Header(), 0, 0);
        grid.Add(Body(), 0, 1);
        grid.Add(Composer(), 0, 2);
        Content = grid;

        viewModel.Messages.CollectionChanged += OnMessagesChanged;
        viewModel.Scrolled += (_, _) => Dispatcher.Dispatch(() =>
        {
            UpdateSteps(); // vừa có bước mới hoặc chữ mới
            ScrollToEnd();
        });
        AiSettings.Changed += () => Dispatcher.Dispatch(() =>
        {
            UpdateProvider();
            UpdateQuota();
            AiQuota.RefreshAsync().FireAndForget();
        });
        AiQuota.Changed += () => Dispatcher.Dispatch(UpdateQuota);
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ChatViewModel.IsBusy))
            {
                Dispatcher.Dispatch(UpdateSteps);
            }

            if (e.PropertyName == nameof(ChatViewModel.IsBusy) && !viewModel.IsBusy)
            {
                AiQuota.RefreshAsync(force: true).FireAndForget(); // vừa hỏi xong, số đã đổi
            }
        };
    }

    /// <summary>Người dùng bấm đóng khung.</summary>
    public event EventHandler? CloseRequested;

    /// <summary>Người dùng bấm thu gọn khung chat về nút tròn.</summary>
    public event EventHandler? CollapseRequested;

    private View Header()
    {
        var title = new Label { Text = "Trợ lý AI", FontSize = 14, FontFamily = ShadTheme.FontSemibold, VerticalOptions = LayoutOptions.Center };
        var collapse = IconButton(LucideIcons.Minimize2, "Thu gọn về nút tròn", () => CollapseRequested?.Invoke(this, EventArgs.Empty));
        var fresh = IconButton(LucideIcons.SquarePen, "Hội thoại mới", () => _viewModel.NewCommand.Execute(null));
        var history = IconButton(LucideIcons.History, "Lịch sử trò chuyện", () => new ChatHistoryDialog(_viewModel).ShowAsync().FireAndForget());
        var clear = IconButton(LucideIcons.Trash2, "Xoá hội thoại", () => _viewModel.ClearCommand.Execute(null));
        var settings = IconButton(LucideIcons.Settings, "Cài đặt trợ lý AI", () => _viewModel.OpenSettingsCommand.Execute(null));
        var close = IconButton(LucideIcons.X, "Đóng khung này", () => CloseRequested?.Invoke(this, EventArgs.Empty));
        var top = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Auto)], Padding = new Thickness(14, 8, 6, 4), HeightRequest = 44 };
        top.Add(title, 0);
        top.Add(fresh, 1);
        top.Add(history, 2);
        top.Add(clear, 3);
        top.Add(settings, 4);
        top.Add(collapse, 5);
        top.Add(close, 6);
        var box = new Grid { RowDefinitions = [new(GridLength.Auto), new(GridLength.Auto)] };
        box.Add(top, 0, 0);
        box.Add(Line(), 0, 1);
        return box;
    }

    private View Body()
    {
        var host = new Grid();

        var hint = new Image
        {
            Source = "chat_robot.png", WidthRequest = 96, HeightRequest = 96, Aspect = Aspect.AspectFit,
            HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center,
        };
        SemanticProperties.SetDescription(hint, "Trợ lý AI");
        hint.SetBinding(IsVisibleProperty, new Binding(nameof(ChatViewModel.ShowsHint)));

        var setupButton = new ShadButton { Text = "Mở Cài đặt", Size = ButtonSize.Sm };
        setupButton.Clicked += (_, _) => _viewModel.OpenSettingsCommand.Execute(null);
        var setup = new VerticalStackLayout
        {
            Spacing = 10, Margin = new Thickness(24, 0), VerticalOptions = LayoutOptions.Center,
            Children =
            {
                new Label { Text = "Chưa cấu hình AI", FontFamily = ShadTheme.FontSemibold, FontSize = 15, HorizontalTextAlignment = TextAlignment.Center },
                Muted("Chọn nhà cung cấp và nhập khóa API trong Cài đặt để bắt đầu trò chuyện."),
                setupButton,
            },
        };
        setup.SetBinding(IsVisibleProperty, new Binding(nameof(ChatViewModel.NeedsSetup)));

        _scroll.SetBinding(IsVisibleProperty, new Binding(nameof(ChatViewModel.NeedsSetup), converter: Not)); // ba phần nằm chung một chỗ, mỗi lúc chỉ hiện một
        host.Add(_scroll);
        host.Add(hint);
        host.Add(setup);
        return host;
    }

    private View Composer()
    {
        var input = new BareTextarea { Placeholder = _viewModel.Placeholder, MinimumHeightRequest = 24, MaximumHeightRequest = 140, FontSize = 14, Margin = 0 };
        input.SetToken(BackgroundColorProperty, ShadToken.Card);
        input.SetBinding(Microsoft.Maui.Controls.InputView.TextProperty, new Binding(nameof(ChatViewModel.Input), BindingMode.TwoWay));

        // Ctrl+V: hình và file thì đính kèm, chữ thì để ô nhập tự dán.
        input.HandlerChanged += (_, _) =>
        {
            if (input.Handler?.PlatformView is Microsoft.UI.Xaml.Controls.TextBox box)
            {
                box.PreviewKeyDown -= OnInputKey;
                box.PreviewKeyDown += OnInputKey;
            }
        };

        // Kéo file từ Windows thả vào khung chat là đính kèm, không mở tab mới.
        var drop = new DropGestureRecognizer { AllowDrop = true };
        drop.DragOver += (_, e) => FileDrop.Accept(e);
        drop.Drop += (_, e) => FileDrop.OpenAsync(e, _viewModel.AttachAsync).FireAndForget();
        GestureRecognizers.Add(drop);

        var attach = AddChip();
        var files = new FlexLayout { Wrap = Microsoft.Maui.Layouts.FlexWrap.Wrap, AlignItems = Microsoft.Maui.Layouts.FlexAlignItems.Center };
        void ShowFiles()
        {
            files.Children.Clear();
            foreach (var file in _viewModel.Attached)
            {
                files.Children.Add(FileChip(file, () => _viewModel.Attached.Remove(file)));
            }

            if (_viewModel.IsAttaching)
            {
                files.Children.Add(Shad.Text("Đang đọc file…", 12, false, ShadToken.MutedForeground));
            }
            else
            {
                files.Children.Add(attach);
            }
        }

        ShowFiles();

        _viewModel.Attached.CollectionChanged += (_, _) => ShowFiles();
        _viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ChatViewModel.IsAttaching))
            {
                ShowFiles();
            }
        };

        _provider.SetToken(Label.TextColorProperty, ShadToken.MutedForeground);
        var arrow = new Label { Text = LucideIcons.ChevronDown, FontFamily = ShadTheme.FontIcon, FontSize = 13, VerticalOptions = LayoutOptions.Center };
        arrow.SetToken(Label.TextColorProperty, ShadToken.MutedForeground);
        var name = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)], ColumnSpacing = 5 };
        name.Add(_provider, 0);
        name.Add(arrow, 1);
        _picker.Content = name;
        _picker.SetToken(BackgroundColorProperty, ShadToken.Muted);
        Shad.OnTap(_picker, () => ShowModelsAsync().FireAndForget());
        Shad.OnHover(_picker, over => _picker.Opacity = over ? 0.75 : 1);
        ToolTipProperties.SetText(_picker, "Đổi mô hình AI");
        _quota.Content = _ring;
        Shad.OnTap(_quota, () => ShowQuota());
        Shad.OnHover(_quota, over => _quota.BackgroundColor = over ? ShadTheme.Current(ShadToken.Hover) : Colors.Transparent);
        Loaded += (_, _) =>
        {
            AiSettings.LoadGeminiModelsAsync().FireAndForget();
            AiQuota.RefreshAsync().FireAndForget();
            UpdateQuota();
        };
        UpdateProvider();

        var send = new ShadButton { Text = LucideIcons.ArrowUp, FontFamily = ShadTheme.FontIcon, FontSize = 16, WidthRequest = 34, HeightRequest = 34, Padding = 0 };
        send.SetBinding(IsVisibleProperty, new Binding(nameof(ChatViewModel.IsBusy), converter: Not));
        send.Clicked += (_, _) => _viewModel.SendCommand.Execute(null);
        ToolTipProperties.SetText(send, "Gửi");

        var stop = new ShadButton { Text = LucideIcons.Square, FontFamily = ShadTheme.FontIcon, FontSize = 13, WidthRequest = 34, HeightRequest = 34, Padding = 0, Variant = ButtonVariant.Destructive };
        stop.SetBinding(IsVisibleProperty, new Binding(nameof(ChatViewModel.IsBusy)));
        stop.Clicked += (_, _) => _viewModel.StopCommand.Execute(null);
        ToolTipProperties.SetText(stop, "Dừng");

        var action = new Grid { HorizontalOptions = LayoutOptions.End };
        action.Add(send);
        action.Add(stop);

        var bottom = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto)], ColumnSpacing = 6, VerticalOptions = LayoutOptions.End };
        bottom.Add(_picker, 0);
        bottom.Add(_quota, 1);
        bottom.Add(action, 2);

        var inner = new Grid { RowDefinitions = [new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Auto)], RowSpacing = 6 };
        inner.Add(files, 0, 0);
        inner.Add(input, 0, 1);
        inner.Add(bottom, 0, 2);

        var box = new Border
        {
            Content = inner,
            Padding = new Thickness(12, 10),
            StrokeThickness = ShadTheme.Hairline,
            StrokeShape = new RoundRectangle { CornerRadius = 14 },
        };
        box.SetToken(BackgroundColorProperty, ShadToken.Card);
        box.SetTokenBrush(Border.StrokeProperty, ShadToken.Input);

        return new Grid { Padding = new Thickness(10, 8, 10, 12), Children = { box } };
    }

    private void OnInputKey(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        var ctrl = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(global::Windows.System.VirtualKey.Control).HasFlag(global::Windows.UI.Core.CoreVirtualKeyStates.Down);
        if (e.Key == global::Windows.System.VirtualKey.V && ctrl && SystemClipboard.HasPictureOrFiles())
        {
            e.Handled = true;
            _viewModel.PasteAsync().FireAndForget();
        }
    }

    private async Task PickFilesAsync()
    {
        var types = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>> { [DevicePlatform.WinUI] = ChatFiles.Extensions });
        await _viewModel.AttachAsync(await PdfOpener.PickManyAsync(new PickOptions { PickerTitle = "Chọn ảnh hoặc file để hỏi", FileTypes = types }));
    }

    private Border AddChip()
    {
        var icon = Shad.Icon(LucideIcons.Plus, 16, ShadToken.MutedForeground);
        icon.HorizontalOptions = icon.VerticalOptions = LayoutOptions.Center;
        var chip = Chip(icon);
        chip.Padding = 0;
        chip.WidthRequest = chip.HeightRequest = 30;
        SemanticProperties.SetDescription(chip, "Thêm file");
        Shad.OnTap(chip, () => ShowAddMenu(chip));
        Shad.OnHover(chip, over => chip.BackgroundColor = ShadTheme.Current(over ? ShadToken.Hover : ShadToken.Background));
        ToolTipProperties.SetText(chip, "Gửi kèm file khác để AI xem: ảnh, PDF, Word, Excel. Cũng có thể kéo thả vào đây hoặc bấm Ctrl+V");
        return chip;
    }

    /// <summary>Chọn file đang mở ở tab khác hoặc file ngoài; không có tab nào khác thì mở luôn hộp chọn file.</summary>
    private void ShowAddMenu(View anchor)
    {
        var others = _viewModel.OtherFiles();
        if (others.Count == 0)
        {
            PickFilesAsync().FireAndForget();
            return;
        }

        List<MenuEntry> entries = [new MenuEntry { Kind = MenuEntryKind.Label, Text = "Đang mở ở tab khác" }];
        foreach (var other in others)
        {
            var added = _viewModel.Attached.FirstOrDefault(file => file.Name == other.Name && file.Path == other.Path);
            var entry = new MenuEntry { Kind = MenuEntryKind.Checkbox, Text = other.Name, IsChecked = added is not null };
            entry.Clicked += (_, _) =>
            {
                if (added is not null)
                {
                    _viewModel.Attached.Remove(added);
                }
                else
                {
                    _viewModel.AttachAsync(other).FireAndForget();
                }
            };
            entries.Add(entry);
        }

        entries.Add(new MenuEntry { Kind = MenuEntryKind.Separator });
        var pick = new MenuEntry { Text = "Chọn file từ máy…", Icon = LucideIcons.FolderOpen };
        pick.Clicked += (_, _) => PickFilesAsync().FireAndForget();
        entries.Add(pick);
        ShadMenu.Show(entries, new OverlayOptions { Placement = OverlayPlacement.Top, Anchor = anchor }, width: 270, maxHeight: Math.Clamp(Height - 150, 160, 420));
    }

    private static Border Chip(View content)
    {
        var chip = new Border { Content = content, Padding = new Thickness(6, 4), MinimumHeightRequest = 30, Margin = new Thickness(0, 0, 6, 4), StrokeThickness = ShadTheme.Hairline, StrokeShape = new RoundRectangle { CornerRadius = 8 } };
        chip.SetToken(BackgroundColorProperty, ShadToken.Background);
        chip.SetTokenBrush(Border.StrokeProperty, ShadToken.Border);
        return chip;
    }

    /// <summary>Thẻ nhỏ của một file đính kèm: ảnh thu nhỏ hoặc biểu tượng, tên, và nút bỏ khi chưa gửi.</summary>
    private static View FileChip(ChatFile file, Action? remove)
    {
        var isPicture = file.Text.Length == 0 && file.Pictures.Count > 0;
        View sign = isPicture
            ? new Border { WidthRequest = 36, HeightRequest = 36, StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 5 }, Content = new Image { Aspect = Aspect.AspectFill, Source = ImageSource.FromStream(() => new MemoryStream(file.Pictures[0])) } }
            : Shad.Icon(LucideIcons.FileText, 16, ShadToken.MutedForeground);
        var name = Shad.Text(file.Name, 12);
        name.LineBreakMode = LineBreakMode.MiddleTruncation;
        name.MaxLines = 1;
        name.MaximumWidthRequest = 130;
        name.VerticalOptions = LayoutOptions.Center;
        var row = new HorizontalStackLayout { Spacing = 6, Children = { sign, name } };
        if (isPicture)
        {
            // Gắn vào hình và tên chứ không vào cả thẻ, để bấm dấu X chỉ bỏ file.
            Shad.OnTap(sign, () => ShowPictureAsync(file).FireAndForget());
            Shad.OnTap(name, () => ShowPictureAsync(file).FireAndForget());
        }

        if (remove is not null)
        {
            var cross = IconButton(LucideIcons.X, "Bỏ file này", remove);
            (cross.WidthRequest, cross.HeightRequest) = (22, 22);
            cross.VerticalOptions = LayoutOptions.Center;
            row.Add(cross);
        }

        var chip = Chip(row);
        ToolTipProperties.SetText(chip, isPicture ? $"{file.Name}: bấm để xem ảnh" : file.Name);
        return chip;
    }

    private static async Task ShowPictureAsync(ChatFile file)
    {
        var bytes = file.Pictures[0];
        var (width, height) = await ImageFiles.SizeAsync(bytes);
        var density = DeviceDisplay.MainDisplayInfo.Density is > 0 and var d ? d : 1;
        ShadDialog.ShowPicture(ImageSource.FromStream(() => new MemoryStream(bytes)), new Size(width / density, height / density), file.Name);
    }

    private void UpdateProvider() => _provider.Text = $"{AiSettings.NameOf(AiSettings.Provider)} · {ModelName(AiSettings.Model)}";

    /// <summary>Tên model cho dễ đọc: gemini-helium-high thành Gemini Helium High.</summary>
    private static string ModelName(string model) =>
        string.Join(' ', model.Split('-', StringSplitOptions.RemoveEmptyEntries).Select(word => char.ToUpperInvariant(word[0]) + word[1..]));

    /// <summary>Bấm tên AI: chọn nhanh model trong những AI đã dùng được trên máy này.</summary>
    internal async Task ShowModelsAsync()
    {
        await Task.WhenAny(AiSettings.LoadGeminiModelsAsync(), Task.Delay(3000)); // thường đã nạp sẵn từ lúc mở khung
        List<MenuEntry> entries = [];
        foreach (var provider in await AiSettings.UsableAsync())
        {
            if (entries.Count > 0)
            {
                entries.Add(new MenuEntry { Kind = MenuEntryKind.Separator });
            }

            entries.Add(new MenuEntry { Kind = MenuEntryKind.Label, Text = AiSettings.NameOf(provider) });
            IEnumerable<string> models = AiSettings.ModelChoices(provider);
            foreach (var model in provider == AiSettings.Provider ? models.Append(AiSettings.Model).Distinct() : models)
            {
                var entry = new MenuEntry { Kind = MenuEntryKind.Checkbox, Text = ModelName(model), IsChecked = provider == AiSettings.Provider && model == AiSettings.Model };
                entry.Clicked += (_, _) =>
                {
                    AiSettings.Provider = provider;
                    AiSettings.Model = model;
                    AiSettings.RaiseChanged();
                };
                entries.Add(entry);
            }
        }

        ShadMenu.Show(entries, new OverlayOptions { Placement = OverlayPlacement.Top, Anchor = _picker }, width: 270, maxHeight: Math.Clamp(Height - 150, 160, 420));
    }

    /// <summary>Vòng tròn hạn mức: phần tô là phần còn lại, gần hết thì đỏ. Không biết hạn mức thì ẩn.</summary>
    private void UpdateQuota()
    {
        var limit = AiQuota.Tightest;
        _quota.IsVisible = limit is not null;
        if (limit is not null)
        {
            _ring.Progress = 1 - limit.Used;
            _ring.ColorToken = ColorOf(limit);
            ToolTipProperties.SetText(_quota, $"Còn {Left(limit)}%, bấm để xem chi tiết");
        }
    }

    internal void ShowQuota()
    {
        var rows = new VerticalStackLayout { Spacing = 14 };
        void Fill()
        {
            rows.Children.Clear();
            rows.Add(Shad.Text($"Hạn mức {AiSettings.NameOf(AiSettings.Provider)}", 14, true));
            foreach (var limit in AiQuota.Limits)
            {
                var numbers = new Grid { ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)] };
                numbers.Add(Shad.Text($"Đã dùng {100 - Left(limit)}%", 12, false, ShadToken.MutedForeground), 0);
                numbers.Add(Shad.Text($"Còn {Left(limit)}%", 12, true, ColorOf(limit)), 1);
                rows.Add(new VerticalStackLayout
                {
                    Spacing = 5,
                    Children = { Shad.Text(limit.Name, 13), new Progress { HeightRequest = 6, Value = Left(limit), ColorToken = ColorOf(limit) }, numbers, Shad.Text(ResetText(limit), 12, false, ShadToken.MutedForeground) },
                });
            }

            rows.Add(Shad.Text($"Cập nhật lúc {AiQuota.ReadAt:HH:mm}", 11, false, ShadToken.MutedForeground));
        }

        Fill();
        var panel = Shad.Surface(rows, ShadToken.Popover, 8, new Thickness(14));
        panel.WidthRequest = 280;
        if (ShadOverlay.Show(panel, new OverlayOptions { Placement = OverlayPlacement.Top, Anchor = _quota }) is { } handle)
        {
            void Update() => Dispatcher.Dispatch(Fill);
            AiQuota.Changed += Update;
            handle.Closed += (_, _) => AiQuota.Changed -= Update;
            AiQuota.RefreshAsync().FireAndForget();
        }
    }

    private static int Left(QuotaLimit limit) => (int)Math.Floor(Math.Clamp(1 - limit.Used, 0, 1) * 100 + 0.001);

    private static ShadToken ColorOf(QuotaLimit limit) => Left(limit) <= 15 ? ShadToken.Destructive : ShadToken.Primary;

    private static string ResetText(QuotaLimit limit)
    {
        if (limit.Resets is not { } at)
        {
            return limit.Used > 0 ? "Chưa rõ lúc hồi lại" : "Chưa dùng";
        }

        var wait = at - DateTimeOffset.Now;
        var text = wait <= TimeSpan.Zero ? "Sắp hồi lại"
            : wait.TotalDays >= 1 ? $"Hồi lại sau {wait.Days} ngày {wait.Hours} giờ"
            : wait.TotalHours >= 1 ? $"Hồi lại sau {wait.Hours} giờ {wait.Minutes} phút"
            : $"Hồi lại sau {Math.Max(1, wait.Minutes)} phút";
        return $"{text} ({at.LocalDateTime:HH:mm dd/MM})";
    }

    private void OnMessagesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            _list.Children.Clear();
            _views.Clear();
            return;
        }

        foreach (ChatTurn turn in e.OldItems ?? Array.Empty<ChatTurn>())
        {
            if (_views.Remove(turn, out var view) && view is not ChatSteps)
            {
                _list.Children.Remove(view); // gỡ cả bong bóng tương ứng (vd bong bóng rỗng khi lỗi)
            }
        }

        if (e.NewItems is not null)
        {
            foreach (ChatTurn turn in e.NewItems)
            {
                Show(turn);
            }

            Dispatcher.Dispatch(ScrollToEnd);
        }
    }

    /// <summary>Các bước AI làm liền nhau gom vào một nút "…"; còn lại mỗi lượt một bong bóng.</summary>
    private void Show(ChatTurn turn)
    {
        if (turn.Outputs.Count > 0)
        {
            _list.Children.Add(_views[turn] = new ChatOutputCards(turn.Outputs, _viewModel.OpenOutputAsync));
            return;
        }

        if (!turn.IsTool || turn.Text.StartsWith('(')) // "(đã dừng)" là lời báo, không phải một bước
        {
            _list.Children.Add(_views[turn] = Bubble(turn));
            return;
        }

        var before = _viewModel.Messages.TakeWhile(other => other != turn).LastOrDefault(other => other.IsTool || other.Text.Length > 0); // bỏ qua bong bóng còn trống
        if (before is null || !_views.TryGetValue(before, out var view) || view is not ChatSteps steps)
        {
            steps = new ChatSteps();
            _list.Children.Add(steps);
        }

        steps.Add(turn);
        _views[turn] = steps;
    }

    /// <summary>Ba chấm nhấp nhô ở nhóm bước cuối khi AI đang làm; câu trả lời bắt đầu hiện hoặc AI dừng thì đứng yên.</summary>
    private void UpdateSteps()
    {
        var last = _viewModel.IsBusy ? _viewModel.Messages.LastOrDefault(turn => turn.Outputs.Count == 0 && turn.Text.Length > 0) : null;
        var running = last is null ? null : _views.GetValueOrDefault(last);
        foreach (var steps in _list.Children.OfType<ChatSteps>())
        {
            steps.IsRunning = steps == running;
        }
    }

    private static View Bubble(ChatTurn turn)
    {
        if (turn.IsTool)
        {
            var note = Muted(turn.Text);
            note.FontSize = 12;
            return note;
        }

        var label = new Label { FontSize = 14, LineBreakMode = LineBreakMode.WordWrap };
        label.SetBinding(Label.TextProperty, new Binding(nameof(ChatTurn.Text), source: turn, converter: Tidy));
        label.SetToken(Label.TextColorProperty, turn.IsUser ? ShadToken.PrimaryForeground : ShadToken.Foreground);
        AllowSelecting(label, turn.IsUser);

        var bubble = new Border
        {
            Content = turn.IsUser ? label : new Grid { Children = { label, Thinking(turn, label) } },
            Padding = new Thickness(12, 9),
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = turn.IsUser ? new CornerRadius(14, 4, 14, 14) : new CornerRadius(4, 14, 14, 14) }, // góc nhọn chỉ về phía người nói
            HorizontalOptions = turn.IsUser ? LayoutOptions.End : LayoutOptions.Start,
        };
        bubble.SetToken(BackgroundColorProperty, turn.IsUser ? ShadToken.Primary : ShadToken.Muted);

        var row = new Grid { ColumnSpacing = 8, ColumnDefinitions = turn.IsUser ? [new(GridLength.Star), new(GridLength.Auto)] : [new(GridLength.Auto), new(GridLength.Star)] };
        row.Padding = turn.IsUser ? new Thickness(36, 0, 0, 0) : new Thickness(0, 0, 20, 0);
        View said = bubble;
        if (turn.Files.Count > 0)
        {
            var stack = new VerticalStackLayout { Spacing = 4 };
            foreach (var file in turn.Files)
            {
                var chip = FileChip(file, null);
                chip.HorizontalOptions = LayoutOptions.End;
                chip.Margin = 0;
                stack.Add(chip);
            }

            stack.Add(bubble);
            said = stack;
        }
        else if (!turn.IsUser)
        {
            said = new VerticalStackLayout { Spacing = 2, Children = { bubble, CopyButton(turn) } };
        }

        row.Add(said, turn.IsUser ? 0 : 1);
        row.Add(Portrait(turn.IsUser), turn.IsUser ? 1 : 0);
        return row;
    }

    /// <summary>Bôi đen được từng đoạn để sao chép (Ctrl+C hoặc chuột phải).</summary>
    private static void AllowSelecting(Label label, bool onPrimary)
    {
#if WINDOWS
        label.HandlerChanged += (_, _) =>
        {
            if (label.Handler?.PlatformView is Microsoft.UI.Xaml.Controls.TextBlock text)
            {
                text.IsTextSelectionEnabled = true;
                if (onPrimary) // nền đã xanh thì vệt chọn phải khác màu mới thấy
                {
                    text.SelectionHighlightColor = new Microsoft.UI.Xaml.Media.SolidColorBrush(global::Windows.UI.Color.FromArgb(255, 15, 23, 42));
                }
            }
        };
#endif
    }

    /// <summary>Nút nhỏ dưới câu trả lời: chép cả câu.</summary>
    private static RibbonButton CopyButton(ChatTurn turn)
    {
        var copy = IconButton(LucideIcons.Copy, "Sao chép câu trả lời", () => { });
        (copy.WidthRequest, copy.HeightRequest, copy.HorizontalOptions) = (26, 24, LayoutOptions.Start);
        copy.Clicked += async (_, _) =>
        {
            SystemClipboard.SetText(turn.Text.Trim());
            copy.Icon = LucideIcons.Check; // báo đã chép ngay tại nút
            await Task.Delay(1500);
            copy.Icon = LucideIcons.Copy;
        };
        void Update() => copy.IsVisible = !string.IsNullOrWhiteSpace(turn.Text);
        turn.PropertyChanged += (_, _) => Update();
        Update();
        return copy;
    }

    /// <summary>Hình tròn cạnh bong bóng: người dùng hoặc trợ lý AI (cùng màu với nút tròn mở chat).</summary>
    private static Border Portrait(bool user)
    {
        var icon = new Label
        {
            Text = user ? LucideIcons.UserRound : LucideIcons.Sparkles, FontFamily = ShadTheme.FontIcon, FontSize = 15, TextColor = Colors.White,
            HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center,
        };
        var circle = new Border { Content = icon, WidthRequest = 28, HeightRequest = 28, Padding = 0, StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 14 }, VerticalOptions = LayoutOptions.Start, Margin = new Thickness(0, 4, 0, 0) };
        if (user)
        {
            icon.SetToken(Label.TextColorProperty, ShadToken.Primary);
            circle.SetToken(BackgroundColorProperty, ShadToken.Accent);
        }
        else
        {
            circle.Background = new LinearGradientBrush([new(ShadcnColors.AccentIndigo, 0), new(ShadcnColors.AccentPurple, 1)], new Point(0, 0), new Point(1, 1));
        }

        ToolTipProperties.SetText(circle, user ? "Bạn" : "Trợ lý AI");
        return circle;
    }

    /// <summary>Dòng "Đang trả lời…" nhấp nháy cạnh biểu tượng AI trong lúc chờ chữ đầu tiên; có chữ thì nhường chỗ cho câu trả lời.</summary>
    private static Label Thinking(ChatTurn turn, Label answer)
    {
        const string pulse = "ChatThinking";
        var icon = new Label { Text = "Đang trả lời…", FontSize = 13, HorizontalOptions = LayoutOptions.Start, VerticalOptions = LayoutOptions.Center };
        icon.SetToken(Label.TextColorProperty, ShadToken.MutedForeground);

        void Update()
        {
            var waiting = string.IsNullOrWhiteSpace(turn.Text);
            answer.IsVisible = !waiting;
            if (waiting == icon.IsVisible && waiting == icon.AnimationIsRunning(pulse))
            {
                return;
            }

            icon.IsVisible = waiting;
            icon.AbortAnimation(pulse);
            if (waiting && icon.IsLoaded)
            {
                new Animation
                {
                    { 0, 0.5, new Animation(v => icon.Opacity = v, 1, 0.3, Easing.SinInOut) },
                    { 0.5, 1, new Animation(v => icon.Opacity = v, 0.3, 1, Easing.SinInOut) },
                }.Commit(icon, pulse, length: 1200, repeat: () => true);
            }
        }

        turn.PropertyChanged += (_, _) => Update();
        icon.Loaded += (_, _) => Update();
        icon.Unloaded += (_, _) => icon.AbortAnimation(pulse);
        Update();
        return icon;
    }

    private void ScrollToEnd()
    {
        if (_list.Children.Count > 0)
        {
            _scroll.ScrollToAsync(_list, ScrollToPosition.End, true).FireAndForget();
        }
    }

    private static Label Muted(string text)
    {
        var label = new Label { Text = text, FontSize = 13, HorizontalTextAlignment = TextAlignment.Center };
        label.SetToken(Label.TextColorProperty, ShadToken.MutedForeground);
        return label;
    }

    private static BoxView Line()
    {
        var line = new BoxView { HeightRequest = ShadTheme.Hairline };
        line.SetToken(BoxView.ColorProperty, ShadToken.Border);
        return line;
    }

    private static RibbonButton IconButton(string icon, string tip, Action run)
    {
        var button = new RibbonButton { Icon = icon, WidthRequest = 28, HeightRequest = 28, Padding = 0 };
        ToolTipProperties.SetText(button, tip);
        button.Clicked += (_, _) => run();
        return button;
    }

    private static readonly IValueConverter Not = new InvertBool();
    private static readonly IValueConverter Tidy = new TrimText();

    /// <summary>Bỏ dòng trống ở đầu và cuối: Gemini hay kết thúc bằng xuống dòng, làm bong bóng thừa một khoảng.</summary>
    private sealed class TrimText : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture) => (value as string)?.Trim() ?? string.Empty;

        public object ConvertBack(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture) => throw new NotSupportedException();
    }

    private sealed class InvertBool : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture) => value is not true;

        public object ConvertBack(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture) => value is not true;
    }
}
