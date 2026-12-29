using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PdfTricc.Application.Common.Ai;

namespace PdfTricc.Infrastructure.Ai;

/// <summary>Token lấy được sau khi đăng nhập (OpenAI/Google). <paramref name="AccountId"/>, <paramref name="ProjectId"/> dùng cho endpoint riêng của từng hãng.</summary>
public sealed record LoginTokens(string AccessToken, string RefreshToken, DateTimeOffset ExpiresAt, string? AccountId = null, string? ProjectId = null);

/// <summary>Máy chủ nhỏ ở localhost để nhận mã OAuth sau khi người dùng đăng nhập trên trình duyệt (luồng loopback như các CLI chính hãng dùng).</summary>
public sealed class OAuthLoopback(int port) : IDisposable
{
    private readonly HttpListener _listener = Build(port);

    public int Port => port;

    public string RedirectUri { get; } = $"http://localhost:{port}/callback";

    private static HttpListener Build(int port)
    {
        var listener = new HttpListener();
        listener.Prefixes.Add($"http://localhost:{port}/");
        return listener;
    }

    public void Start() => _listener.Start();

    /// <summary>Mở máy chủ ở cổng trống đầu tiên trong danh sách.</summary>
    public static OAuthLoopback Open(params int[] ports)
    {
        foreach (var port in ports)
        {
            var loop = new OAuthLoopback(port);
            try
            {
                loop.Start();
                return loop;
            }
            catch (HttpListenerException)
            {
                loop.Dispose();
            }
        }

        throw new ChatModelException("Không mở được cổng localhost để nhận đăng nhập. Đóng bớt ứng dụng rồi thử lại.");
    }

    /// <summary>Chờ trình duyệt chuyển hướng về kèm mã; trả về mã. Hiện một trang "đã xong" cho người dùng.</summary>
    public async Task<string> WaitForCodeAsync(string expectedState, CancellationToken cancel)
    {
        using var registration = cancel.Register(Stop);
        while (true)
        {
            var context = await _listener.GetContextAsync();
            var query = context.Request.QueryString;
            var code = query["code"];
            var state = query["state"];
            var error = query["error"];

            var done = error is not null || code is not null;
            var message = error is not null
                ? "Đăng nhập bị từ chối. Bạn có thể đóng cửa sổ này."
                : code is not null ? "Đã đăng nhập xong. Bạn có thể đóng cửa sổ này và quay lại N_PDF." : "Đang chờ…";
            var html = $"<!doctype html><meta charset=utf-8><body style='font-family:sans-serif;padding:40px'>{message}</body>";
            var bytes = Encoding.UTF8.GetBytes(html);
            context.Response.ContentType = "text/html; charset=utf-8";
            await context.Response.OutputStream.WriteAsync(bytes, cancel);
            context.Response.Close();

            if (!done)
            {
                continue; // bỏ qua các yêu cầu phụ (favicon…)
            }

            if (error is not null)
            {
                throw new ChatModelException("Đăng nhập bị từ chối: " + error);
            }

            if (!string.IsNullOrEmpty(expectedState) && state != expectedState)
            {
                throw new ChatModelException("State không khớp (có thể bị can thiệp). Thử đăng nhập lại.");
            }

            return code!;
        }
    }

    private void Stop()
    {
        try
        {
            _listener.Stop();
        }
        catch
        {
            // đang dừng
        }
    }

    public void Dispose()
    {
        try
        {
            _listener.Close();
        }
        catch
        {
            // đang dọn
        }
    }

    /// <summary>Tạo cặp PKCE: verifier ngẫu nhiên và challenge S256 (base64url).</summary>
    public static (string Verifier, string Challenge) Pkce()
    {
        var bytes = new byte[32];
        RandomNumberGenerator.Fill(bytes);
        var verifier = Base64Url(bytes);
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        return (verifier, challenge);
    }

    public static string RandomState()
    {
        var bytes = new byte[16];
        RandomNumberGenerator.Fill(bytes);
        return Base64Url(bytes);
    }

    public static string Base64Url(byte[] data) =>
        Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>Lấy một claim chuỗi trong phần payload của JWT mà không cần xác minh chữ ký (chỉ để đọc account id/project).</summary>
    public static JsonElement? JwtPayload(string jwt)
    {
        var parts = jwt.Split('.');
        if (parts.Length < 2)
        {
            return null;
        }

        try
        {
            var payload = parts[1].Replace('-', '+').Replace('_', '/');
            payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');
            var json = Encoding.UTF8.GetString(Convert.FromBase64String(payload));
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.Clone();
        }
        catch
        {
            return null;
        }
    }
}
