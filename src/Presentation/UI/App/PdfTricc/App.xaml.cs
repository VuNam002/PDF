using PdfTricc.Application.Common.Interfaces;
using PdfTricc.Application.Common.Models;
using PdfTricc.Features.Editor.Services;
using PdfTricc.Features.Editor.Views;
using PdfTricc.UI.Controls;

namespace PdfTricc;

public partial class App : Microsoft.Maui.Controls.Application
{
    private readonly IServiceProvider _services;

    public App(IServiceProvider services)
    {
        InitializeComponent();
        _services = services;
        ThemeSetting.Apply();
        services.GetRequiredService<ILicenseService>().Changed += (_, _) => services.GetRequiredService<AppTabs>().OnLicenseChanged();
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        var page = _services.GetRequiredService<MainPage>();
        var window = new Window(page)
        {
            Title = AppConstants.AppName,
            Width = 1280,
            Height = 800,
            MinimumWidth = 760,
            MinimumHeight = 600
        };
        var info = _services.GetRequiredService<IAppInfoService>();
        var toast = _services.GetRequiredService<IToastService>();
        MemoryGuard.Start(toast);
        _services.GetRequiredService<PdfTricc.Features.AiChat.Services.ExternalTools>().StartIfAllowed();
        SessionLog.Start(info.LogFolder, info.Version, _services.GetRequiredService<AppTabs>().Describe, toast, info.OpenLogFolder);
        window.Destroying += (_, _) => SessionLog.End();
#if WINDOWS
        window.HandlerChanged += (_, _) =>
        {
            ExtendIntoTitleBar(window, page.TitleDragArea);
            RegisterShortcuts(window, page);
            AskBeforeClose(window, _services.GetRequiredService<AppTabs>());
            CenterWindow(window);
        };
#endif
        return window;
    }

#if WINDOWS
    /// <summary>
    /// Cho nội dung tràn lên thanh tiêu đề (không còn dải tiêu đề riêng); nút thu nhỏ/phóng to/đóng của hệ thống
    /// nằm đè góc phải, còn vùng kéo cửa sổ là <paramref name="dragArea"/> ở mép trên cửa sổ.
    /// </summary>
    private static void ExtendIntoTitleBar(Window window, View dragArea)
    {
        if (window.Handler?.PlatformView is not Microsoft.UI.Xaml.Window native)
        {
            return;
        }

        var titleBar = native.AppWindow.TitleBar;
        titleBar.ExtendsContentIntoTitleBar = true;
        // Màu ba nút hệ thống theo giao diện của app (sáng/tối), không theo giao diện Windows; đổi giao diện thì cập nhật.
        void ApplyButtonColors()
        {
            static global::Windows.UI.Color C(byte r, byte g, byte b) => global::Windows.UI.Color.FromArgb(255, r, g, b);
            var clear = global::Windows.UI.Color.FromArgb(0, 0, 0, 0);
            var dark = PdfTricc.UI.Themes.ShadTheme.IsDark;
            var fore = dark ? C(0xE2, 0xE8, 0xF0) : C(0x0F, 0x17, 0x2A);
            var muted = dark ? C(0x7C, 0x88, 0x9C) : C(0x94, 0xA3, 0xB8);
            var hover = dark ? C(0x2A, 0x36, 0x4D) : C(0xE2, 0xE8, 0xF0);
            var pressed = dark ? C(0x38, 0x47, 0x63) : C(0xCB, 0xD5, 0xE1);
            titleBar.ButtonBackgroundColor = clear;
            titleBar.ButtonInactiveBackgroundColor = clear;
            titleBar.ButtonForegroundColor = fore;
            titleBar.ButtonInactiveForegroundColor = muted;
            titleBar.ButtonHoverBackgroundColor = hover;
            titleBar.ButtonHoverForegroundColor = fore;
            titleBar.ButtonPressedBackgroundColor = pressed;
            titleBar.ButtonPressedForegroundColor = fore;
        }

        ApplyButtonColors();
        if (Microsoft.Maui.Controls.Application.Current is { } app)
        {
            app.RequestedThemeChanged += (_, _) => ApplyButtonColors();
        }

        // MAUI tự vẽ một thanh tiêu đề (icon + tên cửa sổ) trong gốc cửa sổ; ẩn đi để nội dung tràn lên trên.
        void HideMauiTitleBar()
        {
            if (native.Content is not Microsoft.UI.Xaml.FrameworkElement rootEl)
            {
                return;
            }

            var bar = FindByName(rootEl, "AppTitleBarContainer");
            if (bar is null)
            {
                Log.Warning("Không tìm thấy AppTitleBarContainer để ẩn thanh tiêu đề");
                return;
            }

            bar.Visibility = Microsoft.UI.Xaml.Visibility.Collapsed;

            // NavigationView chừa 32px phía trên cho thanh tiêu đề; bỏ chỗ chừa đó. MAUI có thể đặt lại khi đổi cỡ nên gán lại.
            if (FindByName(rootEl, "ContentGrid") is { } grid)
            {
                void ResetMargin() => grid.Margin = new Microsoft.UI.Xaml.Thickness(0);
                ResetMargin();
                grid.RegisterPropertyChangedCallback(Microsoft.UI.Xaml.FrameworkElement.MarginProperty, (_, _) =>
                {
                    if (grid.Margin.Top != 0) ResetMargin();
                });
            }
        }

        if (native.Content is Microsoft.UI.Xaml.FrameworkElement content)
        {
            if (content.IsLoaded)
            {
                HideMauiTitleBar();
            }
            else
            {
                content.Loaded += (_, _) => HideMauiTitleBar();
            }
        }

        void UpdateDragRegion()
        {
            if (dragArea.Handler?.PlatformView is not Microsoft.UI.Xaml.FrameworkElement el
                || native.Content?.XamlRoot is not { } root)
            {
                return;
            }

            var scale = root.RasterizationScale;
            var origin = el.TransformToVisual(native.Content).TransformPoint(new global::Windows.Foundation.Point(0, 0));
            var x = (int)Math.Round(origin.X * scale);
            var width = (int)Math.Round(el.ActualWidth * scale) - titleBar.RightInset;
            if (width <= 0)
            {
                return;
            }

            titleBar.SetDragRectangles(new[]
            {
                new global::Windows.Graphics.RectInt32(x, 0, width, (int)Math.Round(el.ActualHeight * scale))
            });
        }

        // Chờ dàn trang xong mới đọc được vị trí mới của vùng kéo.
        dragArea.SizeChanged += (_, _) => dragArea.Dispatcher.Dispatch(UpdateDragRegion);
        UpdateDragRegion();
    }

    private static bool _centered;

    /// <summary>Đưa cửa sổ ra giữa màn hình (vùng làm việc) khi mở app. Chỉ làm một lần.</summary>
    private static void CenterWindow(Window window)
    {
        if (_centered || window.Handler?.PlatformView is not Microsoft.UI.Xaml.Window native)
        {
            return;
        }

        _centered = true;
        // Hoãn tới sau khi MAUI áp xong cỡ và vị trí mặc định, nếu không lệnh canh giữa bị đè.
        native.DispatcherQueue.TryEnqueue(() =>
        {
            var appWindow = native.AppWindow;
            var area = Microsoft.UI.Windowing.DisplayArea.GetFromWindowId(appWindow.Id, Microsoft.UI.Windowing.DisplayAreaFallback.Nearest);
            if (area is null)
            {
                return;
            }

            var x = area.WorkArea.X + ((area.WorkArea.Width - appWindow.Size.Width) / 2);
            var y = area.WorkArea.Y + ((area.WorkArea.Height - appWindow.Size.Height) / 2);
            appWindow.Move(new global::Windows.Graphics.PointInt32(Math.Max(area.WorkArea.X, x), Math.Max(area.WorkArea.Y, y)));
        });
    }

    private static bool _closeHooked;

    /// <summary>Đóng cửa sổ khi còn thay đổi chưa lưu thì hỏi trước (UC07).</summary>
    private static void AskBeforeClose(Window window, AppTabs tabs)
    {
        if (_closeHooked || window.Handler?.PlatformView is not Microsoft.UI.Xaml.Window native)
        {
            return;
        }

        _closeHooked = true;
        var confirmed = false;
        native.AppWindow.Closing += async (_, e) =>
        {
            if (confirmed || !tabs.MustAskBeforeClose)
            {
                return;
            }

            e.Cancel = true;
            if (await tabs.ConfirmCloseAsync())
            {
                confirmed = true;
                native.Close();
            }
        };
    }

    private static bool _shortcutsRegistered;

    /// <summary>Phím tắt toàn cửa sổ: xem README, mục "Phím tắt".</summary>
    private static void RegisterShortcuts(Window window, MainPage page)
    {
        if (_shortcutsRegistered || window.Handler?.PlatformView is not Microsoft.UI.Xaml.Window native
            || native.Content is not Microsoft.UI.Xaml.UIElement root)
        {
            return;
        }

        _shortcutsRegistered = true;

        // Tắt tooltip gợi ý phím tắt tự hiện của WinUI (nó bật nhầm "Ctrl+F" ở góc trên trái).
        root.KeyboardAcceleratorPlacementMode = Microsoft.UI.Xaml.Input.KeyboardAcceleratorPlacementMode.Hidden;

        var actions = new Dictionary<(global::Windows.System.VirtualKey, global::Windows.System.VirtualKeyModifiers), List<Func<bool>>>();

        // Một phím có thể có nhiều việc (màn PDF, màn Word): việc nào nhận thì thôi.
        void Add(global::Windows.System.VirtualKey key, global::Windows.System.VirtualKeyModifiers modifiers, Func<bool> action)
        {
            if (actions.TryGetValue((key, modifiers), out var same))
            {
                same.Add(action);
                return;
            }

            List<Func<bool>> all = [action];
            actions[(key, modifiers)] = all;
            var accelerator = new Microsoft.UI.Xaml.Input.KeyboardAccelerator { Key = key, Modifiers = modifiers };
            // Đang gõ trong tài liệu Word thì trang soạn thảo tự nhận phím và báo ra ngoài, xem WordPageViewModel.Press.
            accelerator.Invoked += (_, e) => e.Handled = !IsInWord() && all.Exists(run => run());
            root.KeyboardAccelerators.Add(accelerator);
        }

        var none = global::Windows.System.VirtualKeyModifiers.None;
        Add(global::Windows.System.VirtualKey.Escape, none, () =>
        {
            if (ShadDialog.CancelQuestion())
            {
                return true;
            }

            if (FormDialog.IsOpen)
            {
                FormDialog.Cancel();
                return true;
            }

            if (SlideShow.Current is { } show)
            {
                show.Close();
                return true;
            }

            if (page.Editor?.Escape() == true)
            {
                return true;
            }

            if (FullScreen.IsOn)
            {
                FullScreen.Toggle();
                return true;
            }

            return false;
        });

        // Thêm phím thì thêm một dòng ở ShortcutsDialog và README.
        var ctrl = global::Windows.System.VirtualKeyModifiers.Control;
        void AddEditor(global::Windows.System.VirtualKey key, Action<EditorPageViewModel> action, global::Windows.System.VirtualKeyModifiers? modifiers = null, bool typing = false) => Add(key, modifiers ?? ctrl, () =>
        {
            // Đang có hộp thoại thì để phím cho ô nhập trong hộp thoại.
            // Đang gõ (trên trang, ở ô tìm…) thì hoàn tác, sao chép, Delete… là của ô gõ.
            if (page.Editor is not { IsBusy: false } editor || ShadOverlay.HasDialog || SlideShow.Current is not null || (typing && (editor.IsEditingText || IsTyping())))
            {
                return false;
            }

            action(editor);
            return true;
        });

        // Màn Word, khi con trỏ ở ngoài tài liệu (vừa bấm dải công cụ, đang mở danh sách phông…).
        void AddWord(global::Windows.System.VirtualKey key, Action<WordPageViewModel> action, global::Windows.System.VirtualKeyModifiers? modifiers = null, bool typing = false) => Add(key, modifiers ?? ctrl, () =>
        {
            if (page.Word is not { } word || ShadOverlay.HasDialog || (typing && IsTyping()))
            {
                return false;
            }

            action(word);
            return true;
        });

        AddWord(global::Windows.System.VirtualKey.S, w => w.Press("save"));
        AddWord(global::Windows.System.VirtualKey.S, w => w.Press("saveAs"), ctrl | global::Windows.System.VirtualKeyModifiers.Shift);
        AddWord(global::Windows.System.VirtualKey.F12, w => w.Press("saveAs"), none);
        AddWord(global::Windows.System.VirtualKey.O, w => w.Press("open"));
        AddWord(global::Windows.System.VirtualKey.N, w => w.Press("new"));
        AddWord(global::Windows.System.VirtualKey.P, w => w.Press("print"));
        AddWord(global::Windows.System.VirtualKey.Z, w => w.Run("undo"), typing: true);
        AddWord(global::Windows.System.VirtualKey.Y, w => w.Run("redo"), typing: true);
        AddWord(global::Windows.System.VirtualKey.F, w => w.Run("find", false));
        AddWord(global::Windows.System.VirtualKey.H, w => w.Run("find", true));

        const global::Windows.System.VirtualKey plus = (global::Windows.System.VirtualKey)187;
        const global::Windows.System.VirtualKey minus = (global::Windows.System.VirtualKey)189;
        Add(global::Windows.System.VirtualKey.O, ctrl, () =>
        {
            if (FormDialog.IsOpen || SlideShow.Current is not null || (page.Home?.IsBusy ?? page.Editor?.IsBusy) is not false)
            {
                return false;
            }

            (page.Home?.OpenCommand ?? page.Editor!.OpenCommand).Execute(null);
            return true;
        });
        AddEditor(global::Windows.System.VirtualKey.S, e => e.SaveCommand.Execute(null));
        AddEditor(global::Windows.System.VirtualKey.S, e => e.SaveAsCommand.Execute(null), ctrl | global::Windows.System.VirtualKeyModifiers.Shift);
        AddEditor(global::Windows.System.VirtualKey.P, e => e.PrintCommand.Execute(null));
        AddEditor(global::Windows.System.VirtualKey.X, e => e.CutItemsCommand.Execute(null), typing: true);
        AddEditor(global::Windows.System.VirtualKey.C, e => e.CopyItemsCommand.Execute(null), typing: true);
        AddEditor(global::Windows.System.VirtualKey.V, e => e.PasteCommand.Execute(null), typing: true);
        AddEditor(global::Windows.System.VirtualKey.Z, e => e.UndoCommand.Execute(null), typing: true);
        AddEditor(global::Windows.System.VirtualKey.Delete, e =>
        {
            if (!e.DeleteSelection())
            {
                e.DeletePagesCommand.Execute(null);
            }
        }, none, typing: true);
        AddEditor(global::Windows.System.VirtualKey.Y, e => e.RedoCommand.Execute(null), typing: true);
        AddEditor(global::Windows.System.VirtualKey.Add, e => e.ZoomInCommand.Execute(null));
        AddEditor(plus, e => e.ZoomInCommand.Execute(null));
        AddEditor(global::Windows.System.VirtualKey.Subtract, e => e.ZoomOutCommand.Execute(null));
        AddEditor(minus, e => e.ZoomOutCommand.Execute(null));
        AddEditor(global::Windows.System.VirtualKey.Number0, e => e.ResetZoomCommand.Execute(null));
        AddEditor(global::Windows.System.VirtualKey.F, e => e.OpenFindCommand.Execute(null));
        AddEditor(global::Windows.System.VirtualKey.H, e => e.OpenFindCommand.Execute("replace"));
        AddEditor(global::Windows.System.VirtualKey.F3, e => e.NextMatchCommand.Execute(null), none);
        AddEditor(global::Windows.System.VirtualKey.F3, e => e.PreviousMatchCommand.Execute(null), global::Windows.System.VirtualKeyModifiers.Shift);
        AddEditor(global::Windows.System.VirtualKey.G, e => e.GoToPageCommand.Execute(null));
        AddEditor(global::Windows.System.VirtualKey.A, e => e.SelectAllCommand.Execute(null), typing: true);
        AddEditor(global::Windows.System.VirtualKey.B, e => e.ToggleBoldCommand.Execute(null));
        AddEditor(global::Windows.System.VirtualKey.I, e => e.ToggleItalicCommand.Execute(null));
        AddEditor(global::Windows.System.VirtualKey.U, e => e.UnderlineCommand.Execute(null));
        AddEditor(global::Windows.System.VirtualKey.K, e => e.InsertLinkCommand.Execute(null));

        const global::Windows.System.VirtualKey openBracket = (global::Windows.System.VirtualKey)219;
        const global::Windows.System.VirtualKey closeBracket = (global::Windows.System.VirtualKey)221;
        var ctrlShift = ctrl | global::Windows.System.VirtualKeyModifiers.Shift;
        AddEditor(global::Windows.System.VirtualKey.F1, e => e.ShowShortcutsCommand.Execute(null), none);
        AddEditor(global::Windows.System.VirtualKey.F5, e => e.StartSlideShowCommand.Execute(null), none);
        Add(global::Windows.System.VirtualKey.F11, none, () =>
        {
            if (SlideShow.Current is null)
            {
                FullScreen.Toggle();
            }

            return true;
        });
        AddEditor(global::Windows.System.VirtualKey.F12, e => e.SaveAsCommand.Execute(null), none);
        Add(global::Windows.System.VirtualKey.W, ctrl, () =>
        {
            if (ShadOverlay.IsBlocking || SlideShow.Current is not null || page.Tabs.Active is not { } tab)
            {
                return false;
            }

            page.Tabs.CloseAsync(tab).FireAndForget();
            return true;
        });
        AddEditor(global::Windows.System.VirtualKey.G, e => e.ShowInfoCommand.Execute(null), ctrlShift);
        AddEditor(global::Windows.System.VirtualKey.Z, e => e.RedoCommand.Execute(null), ctrlShift, typing: true);
        AddEditor(global::Windows.System.VirtualKey.D, e => e.DuplicateCommand.Execute(null), typing: true);
        AddEditor(global::Windows.System.VirtualKey.F2, e => e.EditSelectedAsync().FireAndForget(), none, typing: true);
        AddEditor(global::Windows.System.VirtualKey.A, e => e.CycleCaseCommand.Execute(null), ctrlShift, typing: true);
        AddEditor(global::Windows.System.VirtualKey.H, e => e.HighlightAsync(0xFFFF00).FireAndForget(), ctrlShift, typing: true);
        AddEditor(global::Windows.System.VirtualKey.C, e => e.KeepStyleCommand.Execute(null), ctrlShift, typing: true);
        AddEditor(global::Windows.System.VirtualKey.V, e => e.ApplyStyleCommand.Execute(null), ctrlShift, typing: true);
        AddEditor(global::Windows.System.VirtualKey.L, e => e.ArrangeCommand.Execute("left"), typing: true);
        AddEditor(global::Windows.System.VirtualKey.E, e => e.ArrangeCommand.Execute("center"), typing: true);
        AddEditor(global::Windows.System.VirtualKey.R, e => e.ArrangeCommand.Execute("right"), typing: true);
        AddEditor(global::Windows.System.VirtualKey.J, e => e.AlignTextCommand.Execute(PdfAlign.Justify), typing: true);
        AddEditor(global::Windows.System.VirtualKey.T, e => e.ChooseToolCommand.Execute(EditorTool.AddText), typing: true);
        AddEditor(global::Windows.System.VirtualKey.Number1, e => e.FitPageCommand.Execute(null));
        AddEditor(global::Windows.System.VirtualKey.Number2, e => e.FitWidthCommand.Execute(null));

        // Mũi tên, Tab, Page Up/Down, Ctrl+Enter: phải nhận trước vùng cuộn và các nút, nếu không chúng dùng mất phím.
        // Ctrl+[ và Ctrl+]: KeyboardAccelerator không nhận hai phím này.
        root.PreviewKeyDown += (_, e) =>
        {
            if (IsInWord())
            {
                return;
            }

            // Đang trình chiếu thì không phím nào được tới màn chỉnh sửa bên dưới.
            if (SlideShow.Current is { } show)
            {
                show.Press(e.Key);
                e.Handled = true;
                return;
            }

            if (e.Key == global::Windows.System.VirtualKey.Tab && IsDown(global::Windows.System.VirtualKey.Control))
            {
                if (!ShadOverlay.IsBlocking)
                {
                    page.Tabs.SelectNextAsync(IsDown(global::Windows.System.VirtualKey.Shift) ? -1 : 1).FireAndForget();
                }

                e.Handled = true;
                return;
            }

            if (page.Editor is not { HasDocument: true } editor || ShadOverlay.HasDialog || (IsTyping() && !editor.IsEditingText))
            {
                return;
            }

            if (e.Key is openBracket or closeBracket && IsDown(global::Windows.System.VirtualKey.Control) && !editor.IsBusy)
            {
                (e.Key == closeBracket ? editor.GrowFontCommand : editor.ShrinkFontCommand).Execute(null);
                e.Handled = true;
            }
            else if (!editor.IsEditingText && !ShadOverlay.IsBlocking) // đang mở menu thì mũi tên không dời mục đang chọn
            {
                e.Handled = Move(editor, e.Key);
            }
        };

        static bool Move(EditorPageViewModel editor, global::Windows.System.VirtualKey key)
        {
            var (control, shift, alt) = (IsDown(global::Windows.System.VirtualKey.Control), IsDown(global::Windows.System.VirtualKey.Shift), IsDown(global::Windows.System.VirtualKey.Menu));
            if (alt)
            {
                return false;
            }

            if (control)
            {
                if (key == global::Windows.System.VirtualKey.Enter)
                {
                    if (!editor.IsBusy)
                    {
                        editor.InsertBlankPageCommand.Execute(null);
                    }

                    return true;
                }

                if (key is not (global::Windows.System.VirtualKey.Home or global::Windows.System.VirtualKey.End))
                {
                    return false;
                }

                editor.TurnTo(key == global::Windows.System.VirtualKey.Home ? 0 : int.MaxValue);
                return true;
            }

            if (key is global::Windows.System.VirtualKey.PageDown or global::Windows.System.VirtualKey.PageUp)
            {
                editor.TurnTo(editor.CurrentPage + (key == global::Windows.System.VirtualKey.PageDown ? editor.PageStep : -editor.PageStep));
                return true;
            }

            if (editor.Selection is null)
            {
                return false;
            }

            if (key == global::Windows.System.VirtualKey.Tab)
            {
                editor.SelectNextAsync(shift ? -1 : 1).FireAndForget();
                return true;
            }

            var step = shift ? 10 : 1; // điểm, 1 điểm khoảng 0,35 mm
            (double X, double Y)? by = key switch
            {
                global::Windows.System.VirtualKey.Left => (-step, 0),
                global::Windows.System.VirtualKey.Right => (step, 0),
                global::Windows.System.VirtualKey.Up => (0, -step),
                global::Windows.System.VirtualKey.Down => (0, step),
                _ => null,
            };
            if (by is not { } move)
            {
                return false;
            }

            editor.NudgeAsync(move.X, move.Y).FireAndForget();
            return true;
        }

        static bool IsDown(global::Windows.System.VirtualKey key) =>
            Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(global::Windows.UI.Core.CoreVirtualKeyStates.Down);

        bool IsInWord() => root.XamlRoot is { } shown && Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(shown) is Microsoft.UI.Xaml.Controls.WebView2;

        bool IsTyping() => root.XamlRoot is { } shown && Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(shown) is Microsoft.UI.Xaml.Controls.TextBox or Microsoft.UI.Xaml.Controls.PasswordBox
            or Microsoft.UI.Xaml.Controls.TextBlock { SelectedText.Length: > 0 }; // đang bôi đen chữ trong khung chat
    }

    private static Microsoft.UI.Xaml.FrameworkElement? FindByName(Microsoft.UI.Xaml.DependencyObject parent, string name)
    {
        var count = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(parent);
        for (var i = 0; i < count; i++)
        {
            var child = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is Microsoft.UI.Xaml.FrameworkElement fe && fe.Name == name)
            {
                return fe;
            }

            if (FindByName(child, name) is { } found)
            {
                return found;
            }
        }

        return null;
    }
#endif
}
