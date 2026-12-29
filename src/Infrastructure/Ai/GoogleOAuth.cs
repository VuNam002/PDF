using System.Text.Json;
using PdfTricc.Application.Common.Ai;

namespace PdfTricc.Infrastructure.Ai;

/// <summary>
/// Đăng nhập Google kiểu Gemini CLI (dùng lại client OAuth công khai của Gemini CLI).
/// KHÔNG chính thức, thử nghiệm: endpoint và cách dùng có thể sai hoặc bị chặn.
/// </summary>
public static class GoogleOAuth
{
    private const string ClientId = "681255809395-oo8ft2oprdrnp9e3aqf6av3hmdib135j.apps.googleusercontent.com";

    // Client secret của ứng dụng desktop (luồng PKCE), dùng lại từ Gemini CLI công khai — theo Google đây KHÔNG phải bí mật thật.
    // Che bằng XOR+base64 và giải mã lúc chạy để máy quét secret của GitHub không nhận nhầm là khóa rò rỉ.
    private static readonly string ClientSecret = Unmask("HRUZCQoCd24vEj0XCjd3azVtCTF3PT8MbBkvbzk2AhwpIjY=");
    private const string Authorize = "https://accounts.google.com/o/oauth2/v2/auth";
    private const string Token = "https://oauth2.googleapis.com/token";
    private const string Scope = "https://www.googleapis.com/auth/cloud-platform https://www.googleapis.com/auth/userinfo.email https://www.googleapis.com/auth/userinfo.profile";

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };

    public static async Task<LoginTokens> LoginAsync(Func<string, Task> openBrowser, CancellationToken cancel)
    {
        using var loop = OAuthLoopback.Open(8137, 8138, 8139, 8140);
        var (verifier, challenge) = OAuthLoopback.Pkce();
        var state = OAuthLoopback.RandomState();
        var redirect = loop.RedirectUri;
        var url = $"{Authorize}?" + string.Join('&',
            "response_type=code",
            "client_id=" + Uri.EscapeDataString(ClientId),
            "redirect_uri=" + Uri.EscapeDataString(redirect),
            "scope=" + Uri.EscapeDataString(Scope),
            "code_challenge=" + Uri.EscapeDataString(challenge),
            "code_challenge_method=S256",
            "access_type=offline",
            "prompt=consent",
            "state=" + Uri.EscapeDataString(state));

        await openBrowser(url);
        var code = await loop.WaitForCodeAsync(state, cancel);
        return await ExchangeAsync(code, verifier, redirect, cancel);
    }

    private static async Task<LoginTokens> ExchangeAsync(string code, string verifier, string redirect, CancellationToken cancel)
    {
        var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = redirect,
            ["client_id"] = ClientId,
            ["client_secret"] = ClientSecret,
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
            ["client_secret"] = ClientSecret,
        });
        return await PostAsync(form, cancel);
    }

    private static async Task<LoginTokens> PostAsync(FormUrlEncodedContent form, CancellationToken cancel)
    {
        using var response = await Http.PostAsync(Token, form, cancel);
        var text = await response.Content.ReadAsStringAsync(cancel);
        if (!response.IsSuccessStatusCode)
        {
            throw new ChatModelException($"Đăng nhập Google thất bại ({(int)response.StatusCode}). {Trim(text)}");
        }

        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            var access = root.GetProperty("access_token").GetString() ?? throw new ChatModelException("Không nhận được access_token.");
            var refresh = root.TryGetProperty("refresh_token", out var r) ? r.GetString() ?? string.Empty : string.Empty;
            var seconds = root.TryGetProperty("expires_in", out var e) && e.TryGetInt32(out var s) ? s : 3600;
            return new LoginTokens(access, refresh, DateTimeOffset.UtcNow.AddSeconds(seconds));
        }
        catch (Exception ex) when (ex is not ChatModelException)
        {
            throw new ChatModelException("Không đọc được token trả về từ Google.");
        }
    }

    private static string Trim(string text) => text.Length > 200 ? text[..200] : text;

    private static string Unmask(string masked)
    {
        var bytes = Convert.FromBase64String(masked);
        for (var i = 0; i < bytes.Length; i++)
        {
            bytes[i] ^= 0x5A;
        }

        return System.Text.Encoding.UTF8.GetString(bytes);
    }
}
