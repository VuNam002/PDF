using PdfTricc.UI.Controls;
using PdfTricc.UI.Themes;

namespace PdfTricc;

public sealed class AppNavigator(IServiceProvider services, NavigationRoutes routes, IToastService toast) : IAppNavigator
{
    public IToastService Toast { get; } = toast;

    private readonly Stack<string> _history = new();
    private INavigationHost? _host;
    private string? _current;

    public bool CanGoBack => _history.Count > 0;

    public void Attach(INavigationHost host) => _host = host;

    public Task NavigateAsync(string route)
    {
        var key = route.TrimStart('/');
        if (string.Equals(key, _current, StringComparison.OrdinalIgnoreCase))
        {
            return Task.CompletedTask;
        }

        if (_current is not null)
        {
            _history.Push(_current);
        }

        Open(key);
        return Task.CompletedTask;
    }

    public Task GoBackAsync()
    {
        if (_history.Count > 0)
        {
            Open(_history.Pop());
        }

        return Task.CompletedTask;
    }

    public async Task ShowAlertAsync(string title, string message, string close = "OK")
    {
        var done = new TaskCompletionSource();
        OverlayHandle? handle = null;
        var button = new ShadButton { Text = close };
        button.Clicked += (_, _) => handle?.Close();
        handle = ShadDialog.Show(null, title, message, button);
        if (handle is null)
        {
            return;
        }

        handle.Closed += (_, _) => done.TrySetResult();
        await done.Task;
    }

    public Task<bool> ConfirmAsync(string title, string message, string accept = "OK", string cancel = "Huỷ", bool destructive = false) =>
        ShadDialog.ConfirmAsync(title, message, accept, cancel, destructive);

    public Task<bool?> AskSaveAsync(string title, string message) => ChooseAsync(title, message, "Lưu", "Không lưu");

    public async Task<bool?> ChooseAsync(string title, string message, string first, string second, string cancel = "Huỷ")
    {
        var done = new TaskCompletionSource<bool?>();
        OverlayHandle? handle = null;
        ShadButton Button(string text, ButtonVariant variant, bool? result)
        {
            var button = new ShadButton { Text = text, Variant = variant };
            button.Clicked += (_, _) =>
            {
                done.TrySetResult(result);
                handle?.Close();
            };
            return button;
        }

        var footer = new HorizontalStackLayout
        {
            Spacing = 8,
            Children = { Button(cancel, ButtonVariant.Outline, null), Button(second, ButtonVariant.Outline, false), Button(first, ButtonVariant.Default, true) },
        };
        handle = ShadDialog.Show(null, title, message, footer, width: 440, dismissOnOutside: false);
        if (handle is null)
        {
            return null;
        }

        handle.Closed += (_, _) => done.TrySetResult(null);
        return await done.Task;
    }

    public async Task<string?> PromptPasswordAsync(string title, string message, string? error = null)
    {
        var done = new TaskCompletionSource<string?>();
        OverlayHandle? handle = null;
        var input = new Input { IsPassword = true, Placeholder = "Mật khẩu" };
        var body = new VerticalStackLayout { Spacing = 8, Children = { input } };
        if (error is not null)
        {
            body.Children.Add(new Label { Text = error, FontSize = 13, TextColor = ShadcnColors.Destructive });
        }

        var cancel = new ShadButton { Text = "Huỷ", Variant = ButtonVariant.Outline };
        var accept = new ShadButton { Text = "Mở khoá", IsEnabled = false };
        input.TextChanged += (_, e) => accept.IsEnabled = !string.IsNullOrEmpty(e.NewTextValue);
        void Accept()
        {
            if (!string.IsNullOrEmpty(input.Text))
            {
                done.TrySetResult(input.Text);
                handle?.Close();
            }
        }

        input.Completed += (_, _) => Accept();
        accept.Clicked += (_, _) => Accept();
        cancel.Clicked += (_, _) => handle?.Close();
        var footer = new HorizontalStackLayout { Spacing = 8, Children = { cancel, accept } };
        handle = ShadDialog.Show(body, title, message, footer, width: 440, dismissOnOutside: false);
        if (handle is null)
        {
            return null;
        }

        handle.Closed += (_, _) => done.TrySetResult(null);
        input.Loaded += (_, _) => input.Focus();
        return await done.Task;
    }

    private void Open(string route)
    {
        if (_host is null || !routes.TryGet(route, out var viewType, out var title))
        {
            Log.Warning("Route not found: {Route}", route);
            return;
        }

        _current = route;
        Log.Information("Navigate to {Route}", route);
        _host.Show(route, title, (View)services.GetRequiredService(viewType));
    }
}
