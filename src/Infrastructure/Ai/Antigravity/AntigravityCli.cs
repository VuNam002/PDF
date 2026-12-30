using System.Diagnostics;
using System.Text.Json;
using PdfTricc.Application.Common.Ai;
using PdfTricc.Infrastructure.Ai.LocalCli;

namespace PdfTricc.Infrastructure.Ai.Antigravity;

/// <summary>Antigravity CLI (agy) của Google cài trên máy: dùng Gemini bằng tài khoản Google, không cần khóa API.</summary>
public static class AntigravityCli
{
    public const string InstallUrl = "https://antigravity.google/docs/getting-started/?tab=cli";

    public static string? Find() => CliProcess.Find("agy.exe", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "agy", "bin"));

    public static async Task<bool> IsSignedInAsync(CancellationToken cancel = default) =>
        Find() is not null && (await RunAsync(["login", "--status"], TimeSpan.FromSeconds(30), cancel)).Code == 0;

    /// <summary>Antigravity tự mở trình duyệt và tự nhận kết quả. Trả về true khi xong.</summary>
    public static async Task<bool> SignInAsync(bool otherAccount, CancellationToken cancel)
    {
        if (otherAccount)
        {
            await RunAsync(["logout"], TimeSpan.FromSeconds(30), cancel);
        }

        return (await RunAsync(["login"], TimeSpan.FromMinutes(10), cancel)).Code == 0 && await IsSignedInAsync(cancel);
    }

    /// <summary>Tên các model tài khoản này dùng được.</summary>
    public static async Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancel = default) =>
        (await RunAsync(["models"], TimeSpan.FromSeconds(60), cancel)).Output.Split('\n')
            .Select(line => line.Trim().Split('\t'))
            .Where(parts => parts.Length == 2 && parts[0].Length > 0 && !parts[0].Contains(' '))
            .Select(parts => parts[0]).ToList();

    /// <summary>Hạn mức Gemini của tài khoản Google (không tốn token). Rỗng khi không đọc được.</summary>
    public static async Task<IReadOnlyList<QuotaLimit>> GetUsageAsync(CancellationToken cancel = default)
    {
        var (code, output) = await RunAsync(["usage", "--json"], TimeSpan.FromSeconds(30), cancel);
        if (code != 0)
        {
            return [];
        }

        try
        {
            using var answer = JsonDocument.Parse(output);
            List<QuotaLimit> limits = [];
            foreach (var group in answer.RootElement.GetProperty("command").GetProperty("data").GetProperty("groups").EnumerateArray())
            {
                var models = group.GetProperty("name").GetString() is { } title && title != "Gemini Models" ? title : "mọi mô hình";
                foreach (var bucket in group.GetProperty("buckets").EnumerateArray())
                {
                    var left = bucket.TryGetProperty("remaining_fraction", out var fraction) ? fraction.GetDouble() : 0; // hết sạch thì có thể không ghi số 0
                    var window = bucket.TryGetProperty("window", out var kind) ? kind.GetString() : null;
                    var name = window == "weekly" ? "Tuần này" : bucket.GetProperty("name").GetString() ?? "Hạn mức";
                    DateTimeOffset? resets = bucket.TryGetProperty("reset_time", out var at) && at.TryGetDateTimeOffset(out var time) ? time.ToLocalTime() : null;
                    limits.Add(new QuotaLimit($"{name} ({models})", 1 - left, resets));
                }
            }

            return limits;
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return []; // bản Antigravity khác ghi kiểu khác
        }
    }

    internal static Process Start(IEnumerable<string> arguments, string? folder = null) =>
        CliProcess.Start("Antigravity", Find() ?? throw new ChatModelException("Máy này chưa cài Antigravity CLI. Mở Cài đặt Trợ lý AI để xem cách cài."),
            arguments, folder, "GEMINI_API_KEY", "GOOGLE_API_KEY");

    internal static async Task<(int Code, string Output)> RunAsync(string[] arguments, TimeSpan limit, CancellationToken cancel)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(limit);
        using var process = Start(arguments);
        try
        {
            process.StandardInput.Close();
            var errors = process.StandardError.ReadToEndAsync(timeout.Token);
            var output = await process.StandardOutput.ReadToEndAsync(timeout.Token);
            await errors;
            await process.WaitForExitAsync(timeout.Token);
            return (process.ExitCode, output);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            return (-1, string.Empty); // quá giờ
        }
        finally
        {
            CliProcess.Kill(process);
        }
    }
}
