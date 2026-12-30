using System.Text.Json;
using PdfTricc.Application.Common.Ai;
using PdfTricc.Infrastructure.Ai;
using PdfTricc.Infrastructure.Ai.Antigravity;
using PdfTricc.Infrastructure.Ai.ClaudeCode;

namespace PdfTricc.Features.AiChat.Services;

/// <summary>Nhớ lựa chọn AI của người dùng: nhà cung cấp, tên model, khóa API. Khóa để trong kho an toàn (mã hóa), không để lộ.</summary>
internal static class AiSettings
{
    private const string ProviderKey = "ai.provider";
    private const string ModelKey = "ai.model";

    /// <summary>Để Antigravity tự chọn model.</summary>
    public const string AutoModel = "Tự chọn";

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
        get { var saved = Preferences.Default.Get(ModelKey, string.Empty); return AutoOnly(Provider) ? AutoModel : string.IsNullOrWhiteSpace(saved) || IsRetired(saved) || saved == AutoModel ? DefaultModel(Provider) : saved; }
        set => Preferences.Default.Set(ModelKey, value?.Trim() ?? string.Empty);
    }

    /// <summary>Đăng nhập ChatGPT thì OpenAI tự chọn model theo tài khoản, chọn tay không có tác dụng.</summary>
    private static bool AutoOnly(AiProvider provider) => provider == AiProvider.OpenAi && UseLogin(provider);

    /// <summary>Model Google đã ngừng nhưng bản cũ của app có thể đã lưu.</summary>
    private static bool IsRetired(string model) => model is "gemini-1.5-flash" or "gemini-2.0-flash" or "gemini-2.5-flash" or "gemini-2.5-pro";

    public static string DefaultModel(AiProvider provider) => provider switch
    {
        AiProvider.Claude => "claude-sonnet-4-5",
        AiProvider.OpenAi => "gpt-4o",
        AiProvider.Gemini => "gemini-3.8-flash",
        AiProvider.DeepSeek => "deepseek-chat",
        AiProvider.ClaudeCode => "sonnet",
        AiProvider.Antigravity => AutoModel,
        _ => "llama3.1",
    };

    /// <summary>Các model chọn được của một nhà cung cấp.</summary>
    public static string[] ModelChoices(AiProvider provider) => provider switch
    {
        AiProvider.Claude => ["claude-sonnet-4-5", "claude-opus-4-1", "claude-3-5-haiku-latest"],
        AiProvider.OpenAi when AutoOnly(provider) => [AutoModel],
        AiProvider.OpenAi => ["gpt-4o", "gpt-4o-mini", "gpt-4.1", "o4-mini"],
        AiProvider.Gemini => ["gemini-3.8-flash", "gemini-3.6-flash", "gemini-3.5-flash-lite"],
        AiProvider.ClaudeCode => ["sonnet", "opus", "haiku"],
        AiProvider.Antigravity => [AutoModel, .. _geminiModels],
        AiProvider.DeepSeek => ["deepseek-chat", "deepseek-reasoner"],
        _ => ["llama3.1", "llama3.2", "qwen2.5", "mistral"],
    };

    private static IReadOnlyList<string> _geminiModels = [];
    private static Task? _loadingGemini;

    /// <summary>Hỏi Antigravity tài khoản Google này dùng được model nào; chỉ hỏi một lần, mất một hai giây.</summary>
    public static Task LoadGeminiModelsAsync() => _loadingGemini ??= LoadAsync();

    private static async Task LoadAsync()
    {
        try
        {
            if (AntigravityCli.Find() is not null)
            {
                _geminiModels = await AntigravityCli.ListModelsAsync();
            }
        }
        catch (Exception error) when (error is ChatModelException or OperationCanceledException or IOException)
        {
            Log.Warning(error, "Không lấy được danh sách model Gemini");
        }

        if (_geminiModels.Count == 0)
        {
            _loadingGemini = null; // chưa cài hoặc chưa đăng nhập: lần sau hỏi lại
        }
    }

    public static string NameOf(AiProvider provider) => provider switch
    {
        AiProvider.Claude => "Claude",
        AiProvider.OpenAi => "ChatGPT",
        AiProvider.Gemini => "Gemini (khóa API)",
        AiProvider.DeepSeek => "DeepSeek",
        AiProvider.ClaudeCode => "Claude Code",
        AiProvider.Antigravity => "Gemini",
        _ => "Ollama",
    };

    /// <summary>Các AI dùng được ngay trên máy này: đang chọn, đã cài và đăng nhập, hoặc đã có khóa.</summary>
    public static async Task<List<AiProvider>> UsableAsync()
    {
        List<AiProvider> usable = [];
        foreach (var provider in Enum.GetValues<AiProvider>())
        {
            var ready = provider switch
            {
                AiProvider.Ollama => false, // không biết có đang chạy không, chỉ hiện khi đang chọn
                AiProvider.ClaudeCode => ClaudeCodeCli.Find() is not null,
                AiProvider.Antigravity => _geminiModels.Count > 0,
                _ => UseLogin(provider) ? await GetLoginAsync(provider) is not null : !string.IsNullOrWhiteSpace(await GetApiKeyAsync(provider)),
            };
            if (ready || provider == Provider)
            {
                usable.Add(provider);
            }
        }

        return usable;
    }

    /// <summary>Địa chỉ gốc API cho đường dùng khóa (dạng OpenAI /v1). Claude/Gemini dùng mặc định của hãng.</summary>
    public static string? BaseUrl => Provider switch
    {
        AiProvider.Ollama => "http://localhost:11434/v1",
        AiProvider.OpenAi => "https://api.openai.com/v1",
        AiProvider.DeepSeek => "https://api.deepseek.com",
        _ => null,
    };

    /// <summary>Gửi được hình. Gemini qua Antigravity thì chưa; DeepSeek và các model Ollama thường dùng chỉ đọc chữ.</summary>
    public static bool SeesPictures(AiProvider provider) => provider is AiProvider.ClaudeCode or AiProvider.Claude or AiProvider.OpenAi or AiProvider.Gemini;

    /// <summary>Những nhà cung cấp có đường đăng nhập (thay cho khóa).</summary>
    public static bool LoginSupported(AiProvider provider) => provider is AiProvider.Claude or AiProvider.OpenAi;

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
    public static bool UseLogin(AiProvider provider) => LoginSupported(provider) && Preferences.Default.Get(UseLoginKey(provider), false);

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
        ForgetQuota(provider, tokens.AccountId);
    }

    private static string? _quotaAccount;

    // Làm mới token cũng đi qua đây, nên chỉ quên khi thật sự đổi tài khoản.
    private static void ForgetQuota(AiProvider provider, string? account)
    {
        if (provider == AiProvider.OpenAi && account != _quotaAccount)
        {
            ChatGptQuota.Clear();
            _quotaAccount = account;
        }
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
        ForgetQuota(provider, null);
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

    /// <summary>Đã có khóa/đăng nhập (hoặc là bản offline không cần) để chat được chưa.</summary>
    public static async Task<bool> IsReadyAsync()
    {
        var provider = Provider;
        if (!LoginSupported(provider) && Preferences.Default.Get(UseLoginKey(provider), false))
        {
            SignOutLogin(provider); // bản cũ từng cho đăng nhập Google: xoá token còn lưu
            if (provider == AiProvider.Gemini && AntigravityCli.Find() is not null)
            {
                provider = Provider = AiProvider.Antigravity; // vẫn dùng tài khoản Google, nhưng qua chương trình của Google
                Model = AutoModel;
                RaiseChanged();
            }
        }

        if (provider == AiProvider.Ollama)
        {
            return true;
        }

        if (provider == AiProvider.ClaudeCode)
        {
            return ClaudeCodeCli.Find() is not null; // chưa đăng nhập thì lúc hỏi mới biết, vì hỏi Claude Code mất cả giây
        }

        if (provider == AiProvider.Antigravity)
        {
            return AntigravityCli.Find() is not null;
        }

        if (UseLogin(provider))
        {
            return await GetLoginAsync(provider) is not null;
        }

        return !string.IsNullOrWhiteSpace(await GetApiKeyAsync(provider));
    }

    public static async Task<AiConfig?> BuildConfigAsync()
    {
        var provider = Provider;
        if (UseLogin(provider))
        {
            if (await ValidLoginAsync(provider) is not { } token)
            {
                return null;
            }

            var reference = provider switch
            {
                AiProvider.OpenAi => token.AccountId, // ChatGPT: account id
                _ => null,
            };
            return new AiConfig(provider, token.AccessToken, Model, reference, OAuth: true);
        }

        if (provider is AiProvider.ClaudeCode or AiProvider.Antigravity)
        {
            return new AiConfig(provider, string.Empty, Model == AutoModel ? string.Empty : Model);
        }

        var key = await GetApiKeyAsync(provider) ?? string.Empty;
        if (provider != AiProvider.Ollama && key.Length == 0)
        {
            return null;
        }

        return new AiConfig(provider, key, Model, BaseUrl);
    }
}
