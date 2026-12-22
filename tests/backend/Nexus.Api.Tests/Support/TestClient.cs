using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Nexus.Api.Tests.Support;

/// <summary>How a request gets its antiforgery token.</summary>
internal abstract record TokenMode
{
    /// <summary>Fetches a token if the client has none, and sends it, as the frontend does.</summary>
    public static readonly TokenMode Auto = new AutoMode();

    /// <summary>Sends no token header.</summary>
    public static readonly TokenMode None = new NoneMode();

    /// <summary>Sends exactly this header value.</summary>
    public static TokenMode Value(string token) => new ValueMode(token);

    private sealed record AutoMode : TokenMode;

    private sealed record NoneMode : TokenMode;

    internal sealed record ValueMode(string Token) : TokenMode;
}

/// <summary>
/// A client with a cookie jar of its own and the antiforgery token handling of the frontend, so tests read and
/// replay cookies, move between users and break the rules one at a time. All cookies are sent to every request.
/// </summary>
internal sealed class TestClient(HttpClient http) : IDisposable
{
    public const string Password = "correct horse battery staple";

    private readonly Dictionary<string, string> _cookies = [];

    public string? Token { get; private set; }

    public IReadOnlyDictionary<string, string> Cookies => _cookies;

    /// <summary>The raw <c>Set-Cookie</c> headers of the last response that had any.</summary>
    public IReadOnlyList<string> LastSetCookies { get; private set; } = [];

    public static string NewEmail() => $"user-{Guid.NewGuid():N}@example.test";

    public void Dispose() => http.Dispose();

    public async Task<HttpResponseMessage> SendAsync(
        HttpMethod method, string path, object? body = null, TokenMode? token = null, IDictionary<string, string>? headers = null)
    {
        token ??= TokenMode.Auto;
        string? tokenValue = null;
        if (token is TokenMode.ValueMode value)
        {
            tokenValue = value.Token;
        }
        else if (token == TokenMode.Auto && !IsSafe(method))
        {
            tokenValue = await EnsureTokenAsync();
        }

        using var request = new HttpRequestMessage(method, path);
        if (body is HttpContent content)
        {
            request.Content = content;
        }
        else if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        if (tokenValue is not null)
        {
            request.Headers.Add("X-XSRF-TOKEN", tokenValue);
        }

        foreach (var (name, headerValue) in headers ?? new Dictionary<string, string>())
        {
            request.Headers.Add(name, headerValue);
        }

        if (_cookies.Count > 0)
        {
            request.Headers.Add("Cookie", string.Join("; ", _cookies.Select(c => $"{c.Key}={c.Value}")));
        }

        var response = await http.SendAsync(request, TestContext.Current.CancellationToken);
        Remember(response);
        return response;
    }

    public Task<HttpResponseMessage> GetAsync(string path) => SendAsync(HttpMethod.Get, path);

    public Task<HttpResponseMessage> PostAsync(string path, object? body = null, TokenMode? token = null) =>
        SendAsync(HttpMethod.Post, path, body ?? new { }, token);

    public Task<HttpResponseMessage> PutAsync(string path, object? body, TokenMode? token = null) =>
        SendAsync(HttpMethod.Put, path, body, token);

    public Task<HttpResponseMessage> DeleteAsync(string path, TokenMode? token = null) =>
        SendAsync(HttpMethod.Delete, path, null, token);

    /// <summary>Fetches a token for the current identity, and keeps it, as the frontend's client does.</summary>
    public async Task<string> FetchTokenAsync()
    {
        var response = await SendAsync(HttpMethod.Get, "/api/v1/auth/antiforgery");
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Token = body.GetProperty("token").GetString()!;
        return Token;
    }

    public async Task<string> EnsureTokenAsync() => Token ?? await FetchTokenAsync();

    /// <summary>Forgets the token, as the frontend does after signing in or out.</summary>
    public void ForgetToken() => Token = null;

    public async Task<HttpResponseMessage> RegisterAsync(string email, string password = Password)
    {
        var response = await PostAsync("/api/v1/auth/register", new { email, password });
        ForgetToken();
        return response;
    }

    /// <summary>Registers a new user, which also signs them in.</summary>
    public async Task<(Guid Id, string Email)> RegisterNewUserAsync(string password = Password)
    {
        var email = NewEmail();
        var response = await RegisterAsync(email, password);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        return (body.GetProperty("id").GetGuid(), email);
    }

    public async Task<HttpResponseMessage> SignInAsync(string email, string password = Password)
    {
        var response = await PostAsync("/api/v1/auth/sign-in", new { email, password });
        ForgetToken();
        return response;
    }

    public async Task<HttpResponseMessage> SignOutAsync()
    {
        var response = await PostAsync("/api/v1/auth/sign-out");
        ForgetToken();
        return response;
    }

    public void SetCookie(string name, string value) => _cookies[name] = value;

    public void RemoveCookie(string name) => _cookies.Remove(name);

    /// <summary>A copy of this client's cookies in a new client, as if the same browser state were replayed elsewhere.</summary>
    public TestClient CopyCookiesTo(TestClient other)
    {
        foreach (var (name, value) in _cookies)
        {
            other._cookies[name] = value;
        }

        return other;
    }

    private static bool IsSafe(HttpMethod method) =>
        method == HttpMethod.Get || method == HttpMethod.Head || method == HttpMethod.Options || method == HttpMethod.Trace;

    private void Remember(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Set-Cookie", out var values))
        {
            return;
        }

        var list = values.ToList();
        LastSetCookies = list;
        foreach (var header in list)
        {
            var parts = header.Split(';', StringSplitOptions.TrimEntries);
            var pair = parts[0].Split('=', 2);
            var deleted = pair[1].Length == 0 || parts.Skip(1).Any(attribute =>
                attribute.StartsWith("expires=", StringComparison.OrdinalIgnoreCase)
                && DateTimeOffset.TryParse(attribute["expires=".Length..], out var expires)
                && expires <= DateTimeOffset.UtcNow);
            if (deleted)
            {
                _cookies.Remove(pair[0]);
            }
            else
            {
                _cookies[pair[0]] = pair[1];
            }
        }
    }
}
