using PdfTricc.Application.Common.Ai;
using PdfTricc.Infrastructure.Ai;
using PdfTricc.Infrastructure.Ai.Antigravity;
using PdfTricc.Infrastructure.Ai.ClaudeCode;

namespace PdfTricc.Features.AiChat.Services;

/// <summary>Hạn mức còn lại của tài khoản AI đang chọn. Claude Code, Gemini (tài khoản Google) và ChatGPT (đăng nhập) cho biết; đường khóa API thì không.</summary>
internal static class AiQuota
{
    private static readonly TimeSpan Fresh = TimeSpan.FromMinutes(1);
    private static readonly Dictionary<AiProvider, (IReadOnlyList<QuotaLimit> Limits, DateTime At)> Known = [];
    private static readonly HashSet<AiProvider> Asking = [];

    /// <summary>Có số mới. Luôn báo trên luồng giao diện.</summary>
    public static event Action? Changed;

    /// <summary>Hạn mức đã biết của nhà cung cấp đang chọn; rỗng là chưa biết.</summary>
    public static IReadOnlyList<QuotaLimit> Limits => Current?.Limits ?? [];

    public static DateTime? ReadAt => Current?.At;

    private static (IReadOnlyList<QuotaLimit> Limits, DateTime At)? Current =>
        AiSettings.Provider == AiProvider.OpenAi ? (AiSettings.UseLogin(AiProvider.OpenAi) ? ChatGptQuota.Latest : null)
        : Known.TryGetValue(AiSettings.Provider, out var known) ? known : null;

    /// <summary>Hạn mức sẽ hết trước với model đang chọn.</summary>
    public static QuotaLimit? Tightest => Limits
        .Where(limit => AiSettings.Provider != AiProvider.ClaudeCode || limit.Name is "Phiên 5 giờ" or "Tuần này (mọi mô hình)" || limit.Name.Contains(AiSettings.Model, StringComparison.OrdinalIgnoreCase))
        .MaxBy(limit => limit.Used);

    /// <summary>Hỏi lại số mới. Số còn mới thì thôi, trừ khi <paramref name="force"/> (vừa hỏi AI xong).</summary>
    public static async Task RefreshAsync(bool force = false)
    {
        var provider = AiSettings.Provider;
        if (provider == AiProvider.OpenAi)
        {
            Changed?.Invoke(); // số đến kèm câu trả lời, không phải hỏi
            return;
        }

        if (provider is not (AiProvider.ClaudeCode or AiProvider.Antigravity)
            || (!force && Known.TryGetValue(provider, out var known) && DateTime.Now - known.At < Fresh)
            || !Asking.Add(provider))
        {
            return;
        }

        try
        {
            var limits = provider == AiProvider.ClaudeCode ? await ClaudeCodeCli.GetUsageAsync() : AntigravityCli.Find() is null ? [] : await AntigravityCli.GetUsageAsync();
            if (limits.Count > 0)
            {
                Known[provider] = (limits, DateTime.Now); // không đọc được thì giữ số cũ, kèm giờ đọc
            }
        }
        catch (Exception error) when (error is ChatModelException or IOException or InvalidOperationException)
        {
            Log.Warning(error, "Không đọc được hạn mức AI");
        }
        finally
        {
            Asking.Remove(provider);
        }

        Changed?.Invoke();
    }
}
