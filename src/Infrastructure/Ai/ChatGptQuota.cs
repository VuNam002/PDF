using System.Globalization;
using System.Net.Http.Headers;

namespace PdfTricc.Infrastructure.Ai;

/// <summary>Hạn mức gói ChatGPT. OpenAI gửi kèm trong mỗi câu trả lời, nên chỉ biết sau khi hỏi câu đầu tiên.</summary>
public static class ChatGptQuota
{
    /// <summary>Số đọc được gần nhất; null là chưa hỏi câu nào.</summary>
    public static (IReadOnlyList<QuotaLimit> Limits, DateTime At)? Latest { get; private set; }

    /// <summary>Quên số cũ khi đăng xuất hoặc đổi tài khoản.</summary>
    public static void Clear() => Latest = null;

    internal static void Read(HttpResponseHeaders headers)
    {
        List<QuotaLimit> limits = [];
        foreach (var window in (string[])["primary", "secondary"])
        {
            if (Number(headers, $"x-codex-{window}-used-percent") is { } used && Number(headers, $"x-codex-{window}-window-minutes") is > 0 and var minutes)
            {
                DateTimeOffset? resets = Number(headers, $"x-codex-{window}-reset-at") is { } at ? DateTimeOffset.FromUnixTimeSeconds((long)at).ToLocalTime() : null;
                limits.Add(new QuotaLimit(NameOf(minutes), used / 100, resets));
            }
        }

        if (limits.Count > 0)
        {
            Latest = (limits, DateTime.Now);
        }
    }

    private static string NameOf(double minutes) => TimeSpan.FromMinutes(minutes) switch
    {
        { TotalDays: >= 28 } => "Tháng này (mọi mô hình)",
        { TotalDays: >= 6.5 } => "Tuần này (mọi mô hình)",
        { TotalDays: >= 1 } span => $"{Math.Round(span.TotalDays)} ngày",
        var span => $"Phiên {Math.Max(1, Math.Round(span.TotalHours))} giờ",
    };

    private static double? Number(HttpResponseHeaders headers, string name) =>
        headers.TryGetValues(name, out var values) && double.TryParse(values.First(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number) ? number : null;
}
