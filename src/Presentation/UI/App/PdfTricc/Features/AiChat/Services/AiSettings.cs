using System.Text.Json;
using PdfTricc.Application.Common.Ai;
using PdfTricc.Infrastructure.Ai;

namespace PdfTricc.Features.AiChat.Services;

/// <summary>Nhớ lựa chọn AI của người dùng: nhà cung cấp, tên model, khóa API. Khóa để trong kho an toàn (mã hóa), không để lộ.</summary>
internal static class AiSettings
{
    private const string ProviderKey = "ai.provider";
    private const string ModelKey = "ai.model";

    /// <summary>Báo khi người dùng vừa đổi cài đặt AI, để khung chat cập nhật.</summary>
    public static event Action? Changed;

    public static void RaiseChanged() => Changed?.Invoke();

    public static AiProvider Provider
    {
        get => Enum.TryParse(Preferences.Default.Get(ProviderKey, nameof(AiProvider.Claude)), out AiProvider provider) ? provider : AiProvider.Claude;
        set => Preferences.Default.Set(ProviderKey, value.ToString());
    }

    /// <summary>Tên model; để trống thì dùng mặc định của nhà cung cấp.</summary>
    public static string Model
    {
        get { var saved = Preferences.Default.Get(ModelKey, string.Empty); return string.IsNullOrWhiteSpace(saved) ? DefaultModel(Provider) : saved; }
        set => Preferences.Default.Set(ModelKey, value?.Trim() ?? string.Empty);
    }

    public static string DefaultModel(AiProvider provider) => provider switch
    {
        AiProvider.Claude => "claude-sonnet-4-5",
        AiProvider.OpenAi => "gpt-4o",
        AiProvider.Gemini => "gemini-2.0-flash",
        AiProvider.DeepSeek => "deepseek-chat",
        _ => "llama3.1",
    };

    /// <summary>Địa chỉ gốc API cho đường dùng khóa (dạng OpenAI /v1). Claude/Gemini dùng mặc định của hãng.</summary>
    public static string? BaseUrl => Provider switch
    {
        AiProvider.Ollama => "http://localhost:11434/v1",
        AiProvider.OpenAi => "https://api.openai.com/v1",
        AiProvider.DeepSeek => "https://api.deepseek.com",
        _ => null,
    };

    /// <summary>Những nhà cung cấp có đường đăng nhập (thay cho khóa).</summary>
    public static bool LoginSupported(AiProvider provider) => provider is AiProvider.Claude or AiProvider.OpenAi or AiProvider.Gemini;

    private static string ApiKeyName(AiProvider provider) => $"ai.apikey.{provider}".ToLowerInvariant();

    public static async Task<string?> GetApiKeyAsync(AiProvider provider)
    {
        try
        {
            return await SecureStorage.Default.GetAsync(ApiKeyName(provider));
        }
        catch
        {
            // Kho an toàn không chạy được trên máy này: lùi về lưu thường (đã đành kém an toàn hơn).
            return Preferences.Default.Get(ApiKeyName(provider), string.Empty) is { Length: > 0 } saved ? saved : null;
        }
    }

    public static async Task SetApiKeyAsync(AiProvider provider, string key)
    {
        var name = ApiKeyName(provider);
        key = key.Trim();
        try
        {
            if (key.Length == 0)
            {
                SecureStorage.Default.Remove(name);
            }
            else
            {
                await SecureStorage.Default.SetAsync(name, key);
            }
        }
        catch
        {
            Preferences.Default.Set(name, key);
        }
    }

    /// <summary>Nhà cung cấp này đang dùng đăng nhập tài khoản (true) hay nhập khóa (false).</summary>
    public static bool UseLogin(AiProvider provider) => Preferences.Default.Get(UseLoginKey(provider), false);

    private static void SetUseLogin(AiProvider provider, bool value) => Preferences.Default.Set(UseLoginKey(provider), value);

    private static string UseLoginKey(AiProvider provider) => $"ai.login.use.{provider}".ToLowerInvariant();

    private static string TokenKey(AiProvider provider) => $"ai.login.token.{provider}".ToLowerInvariant();

    public static async Task<LoginTokens?> GetLoginAsync(AiProvider provider)
    {
        var name = TokenKey(provider);
        string? json;
        try
        {
            json = await SecureStorage.Default.GetAsync(name);
        }
        catch
        {
            json = Preferences.Default.Get(name, string.Empty);
        }

        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<LoginTokens>(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static async Task SetLoginAsync(AiProvider provider, LoginTokens tokens)
    {
        var name = TokenKey(provider);
        var json = JsonSerializer.Serialize(tokens);
        try
        {
            await SecureStorage.Default.SetAsync(name, json);
        }
        catch
        {
            Preferences.Default.Set(name, json);
        }

        SetUseLogin(provider, true);
    }

    public static void SignOutLogin(AiProvider provider)
    {
        var name = TokenKey(provider);
        try
        {
            SecureStorage.Default.Remove(name);
        }
        catch
        {
            // kho an toàn không chạy được: xóa bản lưu thường
        }

        Preferences.Default.Remove(name);
        SetUseLogin(provider, false);
    }

    /// <summary>Lấy token còn hạn; tự làm mới khi sắp hết hạn. Null nghĩa là cần đăng nhập lại.</summary>
    private static async Task<LoginTokens?> ValidLoginAsync(AiProvider provider)
    {
        if (await GetLoginAsync(provider) is not { } token)
        {
            return null;
        }

        if (token.ExpiresAt - DateTimeOffset.UtcNow > TimeSpan.FromMinutes(1))
        {
            return token;
        }

        if (string.IsNullOrEmpty(token.RefreshToken))
        {
            return null;
        }

        try
        {
            var refreshed = provider switch
            {
                AiProvider.Claude => await ClaudeOAuth.RefreshAsync(token.RefreshToken),
                AiProvider.OpenAi => await OpenAiOAuth.RefreshAsync(token.RefreshToken),
                AiProvider.Gemini => await GoogleOAuth.RefreshAsync(token.RefreshToken),
                _ => token,
            };
            refreshed = refreshed with { AccountId = refreshed.AccountId ?? token.AccountId, ProjectId = refreshed.ProjectId ?? token.ProjectId };
            await SetLoginAsync(provider, refreshed);
            return refreshed;
        }
        catch
        {
            return null;
        }
    }

    private static bool UsesLogin(AiProvider provider) => LoginSupported(provider) && UseLogin(provider);

    /// <summary>Đã có khóa/đăng nhập (hoặc là bản offline không cần) để chat được chưa.</summary>
    public static async Task<bool> IsReadyAsync()
    {
        var provider = Provider;
        if (provider == AiProvider.Ollama)
        {
            return true;
        }

        if (UsesLogin(provider))
        {
            return await GetLoginAsync(provider) is not null;
        }

        return !string.IsNullOrWhiteSpace(await GetApiKeyAsync(provider));
    }

    public static async Task<AiConfig?> BuildConfigAsync()
    {
        var provider = Provider;
        if (UsesLogin(provider))
        {
            if (await ValidLoginAsync(provider) is not { } token)
            {
                return null;
            }

            var reference = provider switch
            {
                AiProvider.OpenAi => token.AccountId, // ChatGPT: account id
                AiProvider.Gemini => token.ProjectId, // Gemini: project (có thể null, tự dò sau)
                _ => null,
            };
            return new AiConfig(provider, token.AccessToken, Model, reference, OAuth: true);
        }

        var key = await GetApiKeyAsync(provider) ?? string.Empty;
        if (provider != AiProvider.Ollama && key.Length == 0)
        {
            return null;
        }

        return new AiConfig(provider, key, Model, BaseUrl);
    }
}
