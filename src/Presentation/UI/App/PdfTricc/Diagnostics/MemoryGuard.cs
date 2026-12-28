using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PdfTricc.Diagnostics;

/// <summary>
/// Canh bộ nhớ của máy. Windows và PDFium xin bộ nhớ không được là tắt luôn cả app, không bắt lỗi được,
/// nên phải giảm tải và báo người dùng từ lúc còn chừa đủ chỗ.
/// </summary>
internal static class MemoryGuard
{
    private const long Mb = 1024 * 1024;
    private const long Reserve = 300 * Mb; // phần luôn chừa lại cho giao diện, lưu file
    private const long LowAt = 500 * Mb;
    private const long CriticalAt = 200 * Mb;
    private const long NormalAt = 800 * Mb; // cao hơn hẳn LowAt để không báo đi báo lại
    private const int Copies = 4; // một trang đi qua: hình PDFium vẽ, bản chép cho Windows, bản đưa sang card, hình cũ chưa gỡ
    private const int LeastPixels = 400;

    private static readonly TimeSpan BetweenWarnings = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan BetweenCollects = TimeSpan.FromSeconds(1);
    private const int TicksBeforeRetry = 3;

    private static IToastService? _toast;
    private static MemoryLevel _level;
    private static long _warnedAt;
    private static long _collectedAt;
    private static int _calm;
    private static int _sinceReduced;
    private static volatile bool _hasReduced;

    public enum MemoryLevel
    {
        Normal,
        Low,
        Critical,
    }

    public static MemoryLevel Level => _level;

    /// <summary>Mức bộ nhớ vừa đổi; gọi ở luồng giao diện.</summary>
    public static event EventHandler? LevelChanged;

    /// <summary>Có trang đang mờ và đã đợi một lúc: thử vẽ nét hơn; gọi ở luồng giao diện.</summary>
    public static event EventHandler? CanRetry;

    public static void Start(IToastService toast)
    {
        if (_toast is null)
        {
            _toast = toast;
            Task.Run(WatchAsync).FireAndForget();
        }
    }

    /// <summary>Số byte app còn xin thêm được, tính cả file trang (pagefile) của Windows.</summary>
    public static long Free => Read().AvailPageFile;

    public static string Describe()
    {
        var now = Read();
        using var me = Process.GetCurrentProcess();
        return $"app {me.PrivateMemorySize64 / Mb} MB (.NET {GC.GetGCMemoryInfo(GCKind.Any).TotalCommittedBytes / Mb}), còn xin được {now.AvailPageFile / Mb}/{now.TotalPageFile / Mb} MB, RAM trống {now.AvailPhys / Mb}/{now.TotalPhys / Mb} MB";
    }

    /// <summary>Bề rộng (điểm ảnh) vẽ được mà không cạn bộ nhớ; nhỏ hơn <paramref name="width"/> thì trang hơi mờ.</summary>
    /// <param name="isQuiet">Hỏi lại nhiều lần (trang đang mờ, chữ đang gõ): không ghi nhật ký, không báo.</param>
    public static async Task<int> FitAsync(int width, double ratio, bool isQuiet = false)
    {
        var cost = (double)width * width * ratio * 4 * Copies;
        if (cost <= Free - Reserve)
        {
            return width;
        }

        await Task.Run(Collect);
        var room = Free - Reserve;
        if (cost <= room)
        {
            return width;
        }

        var fit = Math.Min(width, Math.Max(LeastPixels, room <= 0 ? 0 : (int)(width * Math.Sqrt(room / cost))));
        _hasReduced |= fit < width;
        if (fit < width && !isQuiet)
        {
            Log.Warning("Thiếu bộ nhớ: vẽ trang rộng {Fit} thay vì {Width} điểm ảnh; {Memory:l}", fit, width, Describe());
            Warn();
        }

        return fit;
    }

    /// <summary>Mở thêm một file cỡ này có còn đủ chỗ không.</summary>
    public static bool HasRoomFor(long bytes)
    {
        if (Free - Reserve >= bytes)
        {
            return true;
        }

        Collect();
        return Free - Reserve >= bytes;
    }

    /// <summary>Vừa xin bộ nhớ không được: ghi lại, dọn và báo người dùng.</summary>
    public static void OnFailed(Exception ex, string doing)
    {
        _hasReduced = true;
        Log.Error(ex, "Hết bộ nhớ khi {Doing:l}; {Memory:l}", doing, Describe());
        Task.Run(Collect).FireAndForget();
        Warn();
    }

    private static async Task WatchAsync()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        while (await timer.WaitForNextTickAsync())
        {
            try
            {
                Check();
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Không kiểm tra được bộ nhớ");
            }
        }
    }

    private static void Check()
    {
        if (LevelOf(Free) != MemoryLevel.Normal)
        {
            Collect(); // phần rác chưa dọn thì chưa tính là thiếu
        }

        var free = Free;
        var level = LevelOf(free);
        _sinceReduced = _hasReduced && level != MemoryLevel.Critical ? _sinceReduced + 1 : 0;
        if (_sinceReduced >= TicksBeforeRetry)
        {
            (_hasReduced, _sinceReduced) = (false, 0); // vẫn chưa vẽ nét được thì FitAsync bật lại
            Microsoft.Maui.Controls.Application.Current?.Dispatcher.Dispatch(() => CanRetry?.Invoke(null, EventArgs.Empty));
        }

        _calm = free >= NormalAt ? _calm + 1 : 0;
        if (level < _level && _calm < 10)
        {
            return; // đợi yên hẳn mới coi là đã đủ
        }

        if (level != _level)
        {
            Log.Warning("Bộ nhớ của máy: {Level:l}; {Memory:l}", level switch { MemoryLevel.Critical => "gần cạn", MemoryLevel.Low => "sắp hết", _ => "đã đủ lại" }, Describe());
            _level = level;
            Microsoft.Maui.Controls.Application.Current?.Dispatcher.Dispatch(() => LevelChanged?.Invoke(null, EventArgs.Empty));
        }

        if (level != MemoryLevel.Normal)
        {
            Warn();
        }
    }

    private static MemoryLevel LevelOf(long free) => free < CriticalAt ? MemoryLevel.Critical : free < LowAt ? MemoryLevel.Low : MemoryLevel.Normal;

    private static void Warn()
    {
        var now = Environment.TickCount64;
        var last = Interlocked.Read(ref _warnedAt);
        if ((last != 0 && now - last < BetweenWarnings.TotalMilliseconds) || Interlocked.CompareExchange(ref _warnedAt, now, last) != last)
        {
            return;
        }

        Log.Information("Đã báo người dùng máy sắp hết bộ nhớ");
        _toast?.Show(ToastKind.Warning, "Máy sắp hết bộ nhớ (RAM)", "Trang có thể tạm hơi mờ để app không bị tắt. Hãy lưu file, rồi đóng bớt tab hoặc phần mềm khác.", 15000);
    }

    private static void Collect()
    {
        var now = Environment.TickCount64;
        var last = Interlocked.Read(ref _collectedAt);
        if ((last == 0 || now - last >= BetweenCollects.TotalMilliseconds) && Interlocked.CompareExchange(ref _collectedAt, now, last) == last)
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true); // trả hẳn chỗ trống cho Windows
        }
    }

    private static MemoryStatus Read()
    {
        var status = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        if (!GlobalMemoryStatusEx(ref status))
        {
            status.AvailPageFile = status.TotalPageFile = long.MaxValue; // không đọc được thì coi như đủ
        }

        return status;
    }

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length;
        public uint Load;
        public long TotalPhys;
        public long AvailPhys;
        public long TotalPageFile;
        public long AvailPageFile;
        public long TotalVirtual;
        public long AvailVirtual;
        public long AvailExtendedVirtual;
    }
}
