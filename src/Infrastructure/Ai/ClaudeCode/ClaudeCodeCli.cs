using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using PdfTricc.Application.Common.Ai;
using PdfTricc.Infrastructure.Ai.LocalCli;

namespace PdfTricc.Infrastructure.Ai.ClaudeCode;

/// <summary>Chương trình Claude Code cài trên máy: tìm file chạy, xem đã đăng nhập chưa, đăng nhập.</summary>
public static partial class ClaudeCodeCli
{
    public const string InstallUrl = "https://code.claude.com/docs/en/setup";

    public static string? Find() => CliProcess.Find("claude.exe", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin"));

    /// <summary>Đã đăng nhập tài khoản Claude trong Claude Code chưa.</summary>
    public static async Task<bool> IsSignedInAsync(CancellationToken cancel = default)
    {
        if (Find() is not { } path)
        {
            return false;
        }

        using var process = Start(path, ["auth", "status"]);
        try
        {
            process.StandardInput.Close();
            process.BeginErrorReadLine();
            var text = await process.StandardOutput.ReadToEndAsync(cancel);
            using var status = JsonDocument.Parse(text);
            return status.RootElement.TryGetProperty("loggedIn", out var signedIn) && signedIn.ValueKind == JsonValueKind.True;
        }
        catch (JsonException)
        {
            return false;
        }
        finally
        {
            CliProcess.Kill(process);
        }
    }

    /// <summary>Hạn mức gói Claude, lấy từ lệnh /usage của Claude Code (không tốn token). Rỗng khi không đọc được.</summary>
    public static async Task<IReadOnlyList<QuotaLimit>> GetUsageAsync(CancellationToken cancel = default)
    {
        if (Find() is not { } path)
        {
            return [];
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(TimeSpan.FromSeconds(30));
        using var process = Start(path, ["-p", "/usage", "--output-format", "json", "--no-session-persistence", "--setting-sources", string.Empty], Path.GetTempPath());
        try
        {
            process.StandardInput.Close();
            process.BeginErrorReadLine();
            using var answer = JsonDocument.Parse(await process.StandardOutput.ReadToEndAsync(limit.Token));
            var text = answer.RootElement.TryGetProperty("result", out var result) ? result.GetString() ?? string.Empty : string.Empty;
            return UsageLine().Matches(text).Select(line => new QuotaLimit(
                NameOf(line.Groups["name"].Value),
                double.Parse(line.Groups["used"].Value, CultureInfo.InvariantCulture) / 100,
                ResetTime(line.Groups["reset"].Value))).ToList();
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException || (error is OperationCanceledException && !cancel.IsCancellationRequested))
        {
            return [];
        }
        finally
        {
            CliProcess.Kill(process);
        }
    }

    // Ví dụ: Current week (all models): 42% used · resets Jan 4, 2027, 10am (Asia/Bangkok)
    [GeneratedRegex(@"^(?<name>Current [^:\r\n]+): (?<used>\d+(\.\d+)?)% used(?: · resets (?<reset>[^(\r\n]+))?", RegexOptions.Multiline)]
    private static partial Regex UsageLine();

    private static string NameOf(string name) => name switch
    {
        "Current session" => "Phiên 5 giờ",
        "Current week (all models)" => "Tuần này (mọi mô hình)",
        _ => name.Replace("Current week", "Tuần này", StringComparison.Ordinal).Replace(" only", string.Empty, StringComparison.Ordinal),
    };

    /// <summary>Giờ Claude Code in ra là giờ máy; thiếu năm hoặc thiếu ngày thì hiểu là lần gần nhất sắp tới.</summary>
    private static DateTimeOffset? ResetTime(string text)
    {
        text = text.Trim();
        var culture = CultureInfo.InvariantCulture;
        if (DateTime.TryParseExact(text, ["MMM d, yyyy, h:mmtt", "MMM d, yyyy, htt"], culture, DateTimeStyles.None, out var time))
        {
            return new DateTimeOffset(time);
        }

        if (DateTime.TryParseExact(text, ["MMM d, h:mmtt", "MMM d, htt"], culture, DateTimeStyles.None, out time))
        {
            return new DateTimeOffset(time < DateTime.Now.AddDays(-1) ? time.AddYears(1) : time);
        }

        return DateTime.TryParseExact(text, ["h:mmtt", "htt"], culture, DateTimeStyles.None, out time)
            ? new DateTimeOffset(time < DateTime.Now ? time.AddDays(1) : time)
            : null;
    }

    /// <summary>
    /// Đăng nhập: <paramref name="openPage"/> nhận địa chỉ trang đăng nhập, <paramref name="codeRejected"/> báo mã dán vào bị sai.
    /// <paramref name="ready"/> đưa ra hàm gửi mã mà trang web hiện cho người dùng. Trả về true khi xong.
    /// </summary>
    public static async Task<bool> SignInAsync(Action<string> openPage, Action codeRejected, Action<Action<string>> ready, CancellationToken cancel)
    {
        var path = Find() ?? throw new ChatModelException("Máy này chưa cài Claude Code.");
        using var process = Start(path, ["auth", "login"]);
        process.OutputDataReceived += (_, e) =>
        {
            var at = e.Data?.IndexOf("https://", StringComparison.Ordinal) ?? -1;
            if (at >= 0)
            {
                openPage(e.Data![at..].Trim());
            }
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data?.StartsWith("Invalid code", StringComparison.Ordinal) == true)
            {
                codeRejected();
            }
        };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        ready(code =>
        {
            try
            {
                process.StandardInput.WriteLine(code);
                process.StandardInput.Flush();
            }
            catch (Exception error) when (error is IOException or InvalidOperationException)
            {
                // chương trình đã thoát; kết quả đọc từ mã thoát bên dưới
            }
        });
        try
        {
            await process.WaitForExitAsync(cancel);
            return process.ExitCode == 0;
        }
        finally
        {
            CliProcess.Kill(process);
        }
    }

    // Dùng tài khoản đã đăng nhập trong Claude Code, không dùng khóa API của chương trình khác để khỏi bị tính tiền nhầm.
    internal static Process Start(string path, IEnumerable<string> arguments, string? folder = null) =>
        CliProcess.Start("Claude Code", path, arguments, folder, "ANTHROPIC_API_KEY", "ANTHROPIC_AUTH_TOKEN");
}
