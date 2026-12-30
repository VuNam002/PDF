#if WINDOWS
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using PdfTricc.Features.WordDocs.Pages;
using PdfTricc.UI.Controls;
using PdfTricc.UI.Themes;
using NativeWebView = Microsoft.UI.Xaml.Controls.WebView2;

namespace PdfTricc.Features.WordDocs.Views;

/// <summary>
/// Trang giấy để gõ: một khung trình duyệt (WebView2, có sẵn trong Windows 11) chạy Resources/Raw/word/editor.html.
/// Trang này không ra mạng được, chỉ đọc file đi kèm phần mềm.
/// </summary>
internal sealed class WordEditor : ContentView, IWordEditor
{
    private const string Home = "https://word.example/"; // tên miền dành riêng, chỉ có trong khung này

    private readonly WordPageViewModel _viewModel;
    private readonly WebView _web = new();
    private NativeWebView? _native;
    private bool _isReady;

    static WordEditor()
    {
        // Mặc định WebView2 ghi dữ liệu cạnh file .exe, mà Program Files thì không ghi được. Phải đặt trước khi tạo khung đầu tiên.
        Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER", Path.Combine(FileSystem.AppDataDirectory, "webview2"));
    }

    public WordEditor(WordPageViewModel viewModel)
    {
        _viewModel = viewModel;
        viewModel.Editor = this;
        Content = _web;
        _web.HandlerChanged += (_, _) =>
        {
            if (_native is null && _web.Handler?.PlatformView is NativeWebView native)
            {
                _native = native;
                StartAsync(native).FireAndForget();
            }
        };
        if (Microsoft.Maui.Controls.Application.Current is { } app)
        {
            app.RequestedThemeChanged += OnThemeChanged;
        }
    }

    private async Task StartAsync(NativeWebView native)
    {
        try
        {
            await native.EnsureCoreWebView2Async();
            var core = native.CoreWebView2;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false; // F5, Ctrl+P… của trình duyệt
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.SetVirtualHostNameToFolderMapping(new Uri(Home).Host, Path.Combine(AppContext.BaseDirectory, "word"), CoreWebView2HostResourceAccessKind.Deny);
            core.NavigationStarting += (_, e) => e.Cancel = !e.Uri.StartsWith(Home, StringComparison.Ordinal);
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.WebMessageReceived += (_, e) => OnMessage(e.WebMessageAsJson);
            core.ProcessFailed += (_, e) => OnFailed(e.ProcessFailedKind);
            core.Navigate(Home + "editor.html");
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Không mở được WebView2");
            ShowProblem("Không mở được phần soạn thảo", "Máy cần có “Microsoft Edge WebView2 Runtime” (Windows 11 có sẵn). Hãy cài từ trang của Microsoft rồi mở lại phần mềm.");
        }
    }

    private void ShowProblem(string title, string text)
    {
        var detail = new Label { Text = text, FontSize = 13, HorizontalTextAlignment = TextAlignment.Center };
        detail.SetToken(Label.TextColorProperty, ShadToken.MutedForeground);
        Content = new VerticalStackLayout
        {
            Spacing = 8,
            MaximumWidthRequest = 460,
            VerticalOptions = LayoutOptions.Center,
            HorizontalOptions = LayoutOptions.Center,
            Children = { new Label { Text = title, FontSize = 16, FontFamily = ShadTheme.FontSemibold, HorizontalTextAlignment = TextAlignment.Center }, detail },
        };
    }

    private void OnMessage(string json)
    {
        try
        {
            using var message = JsonDocument.Parse(json);
            if (message.RootElement.GetProperty("type").GetString() != "ready")
            {
                _viewModel.OnMessage(message.RootElement);
                return;
            }

            _isReady = true;
            ShowTheme();
            _native?.CoreWebView2?.PostWebMessageAsJson(_viewModel.Content);
            FocusText();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Không xử lý được tin nhắn của vùng soạn thảo Word");
        }
    }

    private void OnFailed(CoreWebView2ProcessFailedKind kind)
    {
        Log.Error("WebView2 bị tắt: {Kind}", kind);
        if (kind is CoreWebView2ProcessFailedKind.RenderProcessExited)
        {
            _isReady = false;
            _viewModel.OnEditorCrashed();
            _native?.CoreWebView2?.Reload();
        }
        else if (kind is CoreWebView2ProcessFailedKind.BrowserProcessExited)
        {
            _isReady = false;
            _viewModel.OnEditorCrashed();
            ShowProblem("Phần soạn thảo đã bị tắt", "Hãy đóng tab này rồi mở lại file.");
        }
    }

    private void OnThemeChanged(object? sender, AppThemeChangedEventArgs e) => Dispatcher.Dispatch(ShowTheme);

    private void ShowTheme()
    {
        if (_isReady)
        {
            CallAsync($"word.run('dark', {(ShadTheme.IsDark ? "true" : "false")})").FireAndForget();
        }
    }

    public async Task<string> CallAsync(string script) =>
        _isReady && _native?.CoreWebView2 is { } core ? await core.ExecuteScriptAsync(script) : "null";

    // Trang web không được tự đọc bảng tạm; gõ phím giúp qua công cụ gỡ lỗi thì đi đúng đường như người dùng bấm Ctrl+V.
    public async Task PressAsync(string command)
    {
        if (!_isReady || _native?.CoreWebView2 is not { } core)
        {
            return;
        }

        FocusText();
        await CallAsync("word.focus()");
        var (key, code) = command switch { "cut" => ("x", 88), "copy" => ("c", 67), _ => ("v", 86) };
        var press = $$"""{"key":"{{key}}","code":"Key{{key.ToUpperInvariant()}}","windowsVirtualKeyCode":{{code}},"modifiers":2""";
        await core.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", $$"""{{press}},"type":"rawKeyDown","commands":["{{command}}"]}""");
        await core.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", $$"""{{press}},"type":"keyUp"}""");
    }

    public async Task<byte[]> ToPdfAsync()
    {
        if (!_isReady || _native?.CoreWebView2 is not { } core)
        {
            throw new InvalidOperationException("Phần soạn thảo chưa sẵn sàng. Hãy thử lại.");
        }

        await CallAsync("word.printRules()");
        using var result = JsonDocument.Parse(await core.CallDevToolsProtocolMethodAsync("Page.printToPDF", """{"preferCSSPageSize":true,"printBackground":true}"""));
        return result.RootElement.GetProperty("data").GetBytesFromBase64();
    }

    public void FocusText()
    {
        if (_isReady)
        {
            _native?.Focus(Microsoft.UI.Xaml.FocusState.Programmatic);
        }
    }

    public void Shutdown()
    {
        _isReady = false;
        if (Microsoft.Maui.Controls.Application.Current is { } app)
        {
            app.RequestedThemeChanged -= OnThemeChanged;
        }

        try
        {
            _native?.Close(); // không đóng thì tiến trình trình duyệt vẫn chạy ngầm
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Không đóng được WebView2");
        }

        _native = null;
    }
}
#endif
