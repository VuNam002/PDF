using Microsoft.Maui.Dispatching;

namespace PdfTricc.Diagnostics;

/// <summary>
/// Giữ app chạy tiếp khi một thao tác bị lỗi. Windows chỉ báo UnhandledException cho lỗi ném ra từ sự kiện của giao diện; lỗi trong việc
/// xếp hàng về luồng giao diện (Dispatcher, phần sau await) thì tắt luôn app, không ghi được gì, nên phải bắt ngay tại chỗ.
/// </summary>
internal static class UiErrors
{
    private static long _toldAt = -10000;

    /// <summary>Gọi ở luồng giao diện, trước khi dựng app.</summary>
    public static void Install()
    {
        if (SynchronizationContext.Current is { } context and not SafeContext)
        {
            SynchronizationContext.SetSynchronizationContext(new SafeContext(context));
        }

        if (DispatcherProvider.Current is not SafeProvider)
        {
            DispatcherProvider.SetCurrent(new SafeProvider(DispatcherProvider.Current));
        }
    }

    /// <summary>Ghi lỗi và báo người dùng. false là phải để app tắt.</summary>
    public static bool Handle(Exception? ex, string? message = null)
    {
        // Chưa có cửa sổ thì để app tắt: chạy tiếp mà không hiện gì thì người dùng không biết đường đóng.
        var canGoOn = Microsoft.Maui.Controls.Application.Current?.Windows.Count > 0;
        Log.Fatal(ex, "Lỗi giao diện: {Message:l} (0x{Code:X8}, chạy tiếp: {CanGoOn}); {Memory:l}", message ?? ex?.Message, ex?.HResult ?? 0, canGoOn, MemoryGuard.Describe());
        if (!canGoOn)
        {
            return false;
        }

        if (ex is OutOfMemoryException)
        {
            MemoryGuard.OnFailed(ex, "chạy giao diện");
        }
        else if (Environment.TickCount64 - _toldAt >= 10000)
        {
            _toldAt = Environment.TickCount64; // lỗi lặp liên tục thì báo một lần
            IPlatformApplication.Current?.Services.GetService<IToastService>()?.Error("Thao tác vừa rồi bị lỗi", "App vẫn chạy tiếp. Hãy lưu file rồi thử lại; lỗi đã được ghi vào nhật ký.");
        }

        return true;
    }

    private static void Run(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex) when (Handle(ex))
        {
            // đã ghi và báo
        }
    }

    private sealed class SafeContext(SynchronizationContext inner) : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) => inner.Post(_ => Run(() => d(state)), null);

        public override void Send(SendOrPostCallback d, object? state) => inner.Send(d, state);

        public override SynchronizationContext CreateCopy() => this;
    }

    private sealed class SafeProvider(IDispatcherProvider inner) : IDispatcherProvider
    {
        public IDispatcher? GetForCurrentThread() => inner.GetForCurrentThread() is { } dispatcher ? new SafeDispatcher(dispatcher) : null;
    }

    private sealed class SafeDispatcher(IDispatcher inner) : IDispatcher
    {
        public bool IsDispatchRequired => inner.IsDispatchRequired;

        public bool Dispatch(Action action) => inner.Dispatch(() => Run(action));

        public bool DispatchDelayed(TimeSpan delay, Action action) => inner.DispatchDelayed(delay, () => Run(action));

        public IDispatcherTimer CreateTimer() => new SafeTimer(inner.CreateTimer());
    }

    private sealed class SafeTimer : IDispatcherTimer
    {
        private readonly IDispatcherTimer _inner;

        public SafeTimer(IDispatcherTimer inner)
        {
            _inner = inner;
            inner.Tick += (_, e) => Run(() => Tick?.Invoke(this, e));
        }

        public event EventHandler? Tick;

        public TimeSpan Interval
        {
            get => _inner.Interval;
            set => _inner.Interval = value;
        }

        public bool IsRepeating
        {
            get => _inner.IsRepeating;
            set => _inner.IsRepeating = value;
        }

        public bool IsRunning => _inner.IsRunning;

        public void Start() => _inner.Start();

        public void Stop() => _inner.Stop();
    }
}
