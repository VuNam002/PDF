using System.Text.Json;
using PdfTricc.Application.Common.Ai;

namespace PdfTricc.Infrastructure.Ai;

/// <summary>
/// Đăng nhập ChatGPT kiểu "Sign in with ChatGPT" (dùng lại tham số OAuth công khai của Codex CLI).
/// KHÔNG chính thức, thử nghiệm: endpoint và cách dùng có thể sai hoặc bị chặn.
/// </summary>
public static class OpenAiOAuth
{
    private const string ClientId = "app_EMoamEEZ73f0CkXaXp7hrann";
    private const string Authorize = "https://auth.openai.com/oauth/authorize";
    private const string Token = "https://auth.openai.com/oauth/token";
    private const string Redirect = "http://localhost:1455/auth/callback";
    private const string Scope = "openid profile email offline_access";

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };

    public static async Task<LoginTokens> LoginAsync(Func<string, Task> openBrowser, CancellationToken cancel)
    {
        using var loop = OAuthLoopback.Open(1455);
        var (verifier, challenge) = OAuthLoopback.Pkce();
        var state = OAuthLoopback.RandomState();
        var url = $"{Authorize}?" + string.Join('&',
            "response_type=code",
            "client_id=" + Uri.EscapeDataString(ClientId),
            "redirect_uri=" + Uri.EscapeDataString(Redirect),
            "scope=" + Uri.EscapeDataString(Scope),
            "code_challenge=" + Uri.EscapeDataString(challenge),
            "code_challenge_method=S256",
            "id_token_add_organizations=true",
            "state=" + Uri.EscapeDataString(state));

        await openBrowser(url);
        var code = await loop.WaitForCodeAsync(state, cancel);
        return await ExchangeAsync(code, verifier, cancel);
    }

    private static async Task<LoginTokens> ExchangeAsync(string code, string verifier, CancellationToken cancel)
    {
        var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = Redirect,
            ["client_id"] = ClientId,
            ["code_verifier"] = verifier,
        });
        return await PostAsync(form, cancel);
    }

    public static async Task<LoginTokens> RefreshAsync(string refreshToken, CancellationToken cancel = default)
    {
        var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refreshToken,
            ["client_id"] = ClientId,
            ["scope"] = Scope,
        });
        return await PostAsync(form, cancel);
    }

    private static async Task<LoginTokens> PostAsync(FormUrlEncodedContent form, CancellationToken cancel)
    {
        using var response = await Http.PostAsync(Token, form, cancel);
        var text = await response.Content.ReadAsStringAsync(cancel);
        if (!response.IsSuccessStatusCode)
        {
            throw new ChatModelException($"Đăng nhập ChatGPT thất bại ({(int)response.StatusCode}). {Trim(text)}");
        }

        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            var access = root.GetProperty("access_token").GetString() ?? throw new ChatModelException("Không nhận được access_token.");
            var refresh = root.TryGetProperty("refresh_token", out var r) ? r.GetString() ?? string.Empty : string.Empty;
            var seconds = root.TryGetProperty("expires_in", out var e) && e.TryGetInt32(out var s) ? s : 3600;
            var account = AccountId(root.TryGetProperty("id_token", out var idt) ? idt.GetString() : null);
            return new LoginTokens(access, refresh, DateTimeOffset.UtcNow.AddSeconds(seconds), AccountId: account);
        }
        catch (Exception ex) when (ex is not ChatModelException)
        {
            throw new ChatModelException("Không đọc được token trả về từ ChatGPT.");
        }
    }

    private static string? AccountId(string? idToken)
    {
        if (idToken is null || OAuthLoopback.JwtPayload(idToken) is not { } payload)
        {
            return null;
        }

        if (payload.TryGetProperty("https://api.openai.com/auth", out var auth) && auth.TryGetProperty("chatgpt_account_id", out var id))
        {
            return id.GetString();
        }

        return null;
    }

    private static string Trim(string text) => text.Length > 200 ? text[..200] : text;
}
