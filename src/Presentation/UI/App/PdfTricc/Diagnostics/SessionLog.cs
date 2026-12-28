using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml.Linq;

namespace PdfTricc.Diagnostics;

/// <summary>
/// Ghi app đang làm gì để lần sau biết vì sao bị tắt. Có kiểu tắt không kịp ghi dòng nào (hết bộ nhớ, thư viện hỏng), nên tình trạng
/// mới nhất luôn nằm sẵn trong một file riêng, thoát bình thường mới xoá. File được giữ mở suốt phiên: mở được nó nghĩa là phiên đó đã chết.
/// </summary>
internal static class SessionLog
{
    private const string Prefix = "phien-";
    private static readonly TimeSpan Between = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan BetweenLines = TimeSpan.FromMinutes(1);

    private static readonly object Gate = new();
    private static FileStream? _file;

    public static void Start(string folder, string version, Func<string> status, IToastService toast, Action openLog)
    {
        lock (Gate)
        {
            if (_file is not null)
            {
                return;
            }

            try
            {
                Directory.CreateDirectory(folder);
                _file = new FileStream(Path.Combine(folder, $"{Prefix}{Environment.ProcessId}-{DateTime.Now:yyyyMMddHHmmss}.txt"), FileMode.Create, FileAccess.ReadWrite, FileShare.Read);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warning(ex, "Không ghi được tình trạng phiên chạy");
            }
        }

        AppDomain.CurrentDomain.ProcessExit += (_, _) => End();
        Log.Information("==== Mở app {Version:l}, tiến trình {Pid}, {Os:l} {Arch}, {Cpu} luồng xử lý, màn hình {Card:l}; {Memory:l}",
            version, Environment.ProcessId, RuntimeInformation.OSDescription, RuntimeInformation.OSArchitecture, Environment.ProcessorCount, Cards(), MemoryGuard.Describe());
        Task.Run(() => ReportLastAsync(folder, toast, openLog)).FireAndForget();
        Task.Run(() => WatchAsync(status)).FireAndForget();
    }

    /// <summary>App đóng bình thường.</summary>
    public static void End()
    {
        lock (Gate)
        {
            if (_file is not { } file)
            {
                return;
            }

            _file = null;
            file.Dispose();
            Delete(file.Name);
            Log.Information("==== Đóng app bình thường");
        }
    }

    private static async Task WatchAsync(Func<string> status)
    {
        using var timer = new PeriodicTimer(Between);
        var (written, logged, loggedAt) = (string.Empty, string.Empty, 0L);
        do
        {
            try
            {
                var doing = status();
                var line = $"{doing}; {MemoryGuard.Describe()}";
                if (line != written)
                {
                    Write(written = line);
                }

                if (doing != logged && Environment.TickCount64 - loggedAt >= BetweenLines.TotalMilliseconds)
                {
                    Log.Information("Đang dùng: {Status:l}", line);
                    (logged, loggedAt) = (doing, Environment.TickCount64);
                }
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Không ghi được tình trạng phiên chạy");
            }
        }
        while (await timer.WaitForNextTickAsync());
    }

    private static void Write(string line)
    {
        lock (Gate)
        {
            if (_file is { } file)
            {
                var bytes = Encoding.UTF8.GetBytes($"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}");
                file.Position = 0;
                file.Write(bytes);
                file.SetLength(bytes.Length);
                file.Flush();
            }
        }
    }

    private static async Task ReportLastAsync(string folder, IToastService toast, Action openLog)
    {
        var crashed = false;
        foreach (var path in Directory.GetFiles(folder, Prefix + "*.txt"))
        {
            string last;
            try
            {
                await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
                using var reader = new StreamReader(file);
                last = await reader.ReadToEndAsync();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue; // cửa sổ khác đang chạy
            }

            var name = Path.GetFileNameWithoutExtension(path)[Prefix.Length..].Split('-');
            var reason = int.TryParse(name[0], out var pid) && name.Length > 1 && DateTime.TryParseExact(name[1], "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var started)
                ? await FindCrashAsync(pid, started)
                : null;
            Log.Error("Lần chạy trước tắt đột ngột. Lý do: {Reason:l}. Lúc cuối: {Last:l}", reason ?? "Windows không ghi lỗi nào (máy tắt nguồn, hoặc app bị đóng từ Task Manager)", last);
            crashed |= reason is not null;
            Delete(path);
        }

        if (crashed)
        {
            toast.Show(ToastKind.Warning, "Lần trước app bị tắt đột ngột", "Lý do đã ghi vào nhật ký. Hãy gửi file nhật ký mới nhất cho người hỗ trợ.", 15000, "Mở nhật ký", openLog);
        }
    }

    /// <summary>Tìm lỗi Windows đã ghi cho đúng tiến trình đó.</summary>
    private static async Task<string?> FindCrashAsync(int pid, DateTime started)
    {
        try
        {
            var since = started.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.000Z", CultureInfo.InvariantCulture);
            var query = $"*[System[Provider[@Name='Application Error'] and EventID=1000 and TimeCreated[@SystemTime>='{since}']]]";
            var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "wevtutil.exe")) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
            foreach (var argument in new[] { "qe", "Application", "/q:" + query, "/f:xml", "/e:Events", "/rd:true", "/c:50" })
            {
                start.ArgumentList.Add(argument);
            }

            using var process = Process.Start(start)!;
            var xml = XDocument.Parse(await process.StandardOutput.ReadToEndAsync());
            foreach (var data in xml.Descendants().Where(e => e.Name.LocalName == "EventData").Select(e => e.Elements().Select(d => d.Value).ToArray()))
            {
                // Tên app, bản, giờ dựng, thư viện hỏng, bản, giờ dựng, mã lỗi, vị trí, tiến trình
                if (data.Length > 8 && ParseHex(data[8]) == pid)
                {
                    return $"{Explain(ParseHex(data[6]))} (mã {data[6]}, tại {data[3]} +{data[7]})";
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Không đọc được nhật ký lỗi của Windows");
        }

        return null;
    }

    private static long ParseHex(string text) =>
        long.TryParse(text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? text[2..] : text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value) ? value : -1;

    private static string Explain(long code) => code switch
    {
        0xC00001AD or 0xC0000017 or 0xE0000008 => "hết bộ nhớ",
        0xC000027B => "lỗi giao diện Windows, thường do hết bộ nhớ",
        0xC0000005 => "thư viện đọc sai vùng nhớ",
        0xC00000FD => "tràn ngăn xếp",
        0xE0434352 => "lỗi trong code của app",
        _ => "app bị lỗi",
    };

    private static string Cards()
    {
        try
        {
            using var classes = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            return string.Join(" + ", (classes?.GetSubKeyNames() ?? []).Where(n => n.All(char.IsDigit)).Select(n =>
            {
                using var card = classes!.OpenSubKey(n);
                return card?.GetValue("DriverDesc") is { } name ? $"{name} ({card.GetValue("DriverVersion")})" : null;
            }).OfType<string>().Distinct());
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return "không rõ";
        }
    }

    private static void Delete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warning(ex, "Không xoá được file tình trạng phiên chạy");
        }
    }
}
