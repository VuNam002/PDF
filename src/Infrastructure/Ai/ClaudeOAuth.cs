using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PdfTricc.Application.Common.Ai;

namespace PdfTricc.Infrastructure.Ai;

/// <summary>
/// Đăng nhập Claude kiểu "Sign in with Claude" (dùng lại tham số OAuth công khai của Claude Code).
/// KHÔNG chính thức cho ứng dụng bên thứ ba: Anthropic có thể đổi hoặc chặn bất cứ lúc nào.
/// Người dùng đăng nhập trên trình duyệt; app không bao giờ chạm vào mật khẩu.
/// </summary>
public static class ClaudeOAuth
{
    private const string ClientId = "9d1c250a-e61b-44d9-88ed-5944d1962f5e";
    private const string Redirect = "https://console.anthropic.com/oauth/code/callback";
    private const string AuthorizeUrl = "https://claude.ai/oauth/authorize";
    private const string TokenUrl = "https://console.anthropic.com/v1/oauth/token";
    private const string Scope = "org:create_api_key user:profile user:inference";

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };

    /// <summary>Tạo URL để mở trên trình duyệt. Giữ lại <paramref name="verifier"/> và <paramref name="state"/> để đổi mã sau.</summary>
    public static string BeginLogin(out string verifier, out string state)
    {
        verifier = RandomUrl(32);
        state = RandomUrl(32);
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var query = string.Join('&',
            "code=true",
            "client_id=" + Uri.EscapeDataString(ClientId),
            "response_type=code",
            "redirect_uri=" + Uri.EscapeDataString(Redirect),
            "scope=" + Uri.EscapeDataString(Scope),
            "code_challenge=" + Uri.EscapeDataString(challenge),
            "code_challenge_method=S256",
            "state=" + Uri.EscapeDataString(state));
        return $"{AuthorizeUrl}?{query}";
    }

    /// <summary>Đổi mã người dùng dán về (dạng "code#state") lấy token.</summary>
    public static async Task<LoginTokens> ExchangeAsync(string pasted, string verifier, string state, CancellationToken cancel = default)
    {
        var trimmed = pasted.Trim();
        var hash = trimmed.IndexOf('#');
        var code = hash >= 0 ? trimmed[..hash] : trimmed;
        var returnedState = hash >= 0 ? trimmed[(hash + 1)..] : state;
        var body = new JsonObject
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["state"] = returnedState,
            ["client_id"] = ClientId,
            ["redirect_uri"] = Redirect,
            ["code_verifier"] = verifier,
        };
        return await PostAsync(body, cancel);
    }

    /// <summary>Lấy token mới từ refresh token khi token cũ sắp hết hạn.</summary>
    public static async Task<LoginTokens> RefreshAsync(string refreshToken, CancellationToken cancel = default)
    {
        var body = new JsonObject
        {
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refreshToken,
            ["client_id"] = ClientId,
        };
        return await PostAsync(body, cancel);
    }

    private static async Task<LoginTokens> PostAsync(JsonObject body, CancellationToken cancel)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, TokenUrl)
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        using var response = await Http.SendAsync(request, cancel);
        var text = await response.Content.ReadAsStringAsync(cancel);
        if (!response.IsSuccessStatusCode)
        {
            throw new ChatModelException($"Đăng nhập Claude thất bại ({(int)response.StatusCode}). {Short(text)}");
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
            throw new ChatModelException("Không đọc được token trả về từ Claude.");
        }
    }

    private static string RandomUrl(int bytes)
    {
        var buffer = new byte[bytes];
        RandomNumberGenerator.Fill(buffer);
        return Base64Url(buffer);
    }

    private static string Base64Url(byte[] data) =>
        Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static string Short(string text) => text.Length > 200 ? text[..200] : text;
}
