using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.JSInterop;

namespace nookbookie.Services;

public sealed class AuthSession
{
    public string AccessToken { get; set; } = "";
    public string RefreshToken { get; set; } = "";
    public long ExpiresAt { get; set; }
    public Guid UserId { get; set; }
    public string Email { get; set; } = "";
    public string Username { get; set; } = "";
}

public enum SignUpOutcome { SignedIn, ConfirmEmail }

/// <summary>
/// Minimal Supabase Auth (GoTrue) client over REST. Keeps the session in localStorage.
/// </summary>
public sealed class AuthService
{
    private const string StorageKey = "nookbookie.session";

    private readonly HttpClient _http;
    private readonly SupabaseConfig _cfg;
    private readonly IJSRuntime _js;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);

    public AuthService(SupabaseConfig cfg, IJSRuntime js)
    {
        _cfg = cfg;
        _js = js;
        _http = new HttpClient { BaseAddress = cfg.BaseUri };
    }

    public AuthSession? Session { get; private set; }
    public bool IsConfigured => _cfg.IsConfigured;
    public bool IsSignedIn => Session is not null;
    public Guid? UserId => Session?.UserId;

    public string DisplayName
    {
        get
        {
            if (Session is null) return "";
            if (!string.IsNullOrWhiteSpace(Session.Username)) return Session.Username;
            var at = Session.Email.IndexOf('@');
            return at > 0 ? Session.Email[..at] : "friend";
        }
    }

    public event Action? Changed;

    // ---------------------------------------------------------------- startup

    public async Task InitAsync()
    {
        try
        {
            var json = await _js.InvokeAsync<string?>("localStorage.getItem", StorageKey);
            if (!string.IsNullOrEmpty(json))
                Session = JsonSerializer.Deserialize<AuthSession>(json, JsonDefaults.Options);
        }
        catch
        {
            Session = null;
        }

        if (Session is not null && _cfg.IsConfigured)
            await GetAccessTokenAsync(); // refreshes if it's about to expire
    }

    // ---------------------------------------------------------------- actions

    public async Task SignInAsync(string email, string password)
    {
        var root = await PostAsync("auth/v1/token?grant_type=password", new Dictionary<string, object?>
        {
            ["email"] = email,
            ["password"] = password,
        });
        await SetSessionAsync(ParseSession(root, null));
    }

    public async Task<SignUpOutcome> SignUpAsync(string email, string password, string username)
    {
        var root = await PostAsync("auth/v1/signup", new Dictionary<string, object?>
        {
            ["email"] = email,
            ["password"] = password,
            ["data"] = new Dictionary<string, object?> { ["username"] = username },
        });

        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("access_token", out _))
        {
            await SetSessionAsync(ParseSession(root, username));
            return SignUpOutcome.SignedIn;
        }

        // Email confirmation is switched on in Supabase: no session until they confirm.
        return SignUpOutcome.ConfirmEmail;
    }

    public async Task SignOutAsync()
    {
        var token = Session?.AccessToken;
        try
        {
            if (token is not null)
                await PostAsync("auth/v1/logout", new Dictionary<string, object?>(), token);
        }
        catch { /* we're signing out locally either way */ }
        await ClearAsync();
    }

    /// <summary>Returns a valid access token (refreshing it if needed), or null when signed out.</summary>
    public async Task<string?> GetAccessTokenAsync()
    {
        var s = Session;
        if (s is null) return null;
        if (SecondsLeft(s) > 60) return s.AccessToken;

        await _refreshLock.WaitAsync();
        try
        {
            s = Session;
            if (s is null) return null;
            if (SecondsLeft(s) > 60) return s.AccessToken;

            try
            {
                var root = await PostAsync("auth/v1/token?grant_type=refresh_token",
                    new Dictionary<string, object?> { ["refresh_token"] = s.RefreshToken });
                await SetSessionAsync(ParseSession(root, s.Username));
                return Session?.AccessToken;
            }
            catch (SupabaseException)
            {
                await ClearAsync(); // refresh token is no good any more
                return null;
            }
            catch (HttpRequestException)
            {
                return s.AccessToken; // probably offline; try with what we have
            }
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    // ---------------------------------------------------------------- helpers

    private static long SecondsLeft(AuthSession s) =>
        s.ExpiresAt - DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    private async Task<JsonElement> PostAsync(string path, object body, string? bearer = null)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        req.Headers.Add("apikey", _cfg.AnonKey);
        if (bearer is not null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);

        using var res = await _http.SendAsync(req);
        var text = await res.Content.ReadAsStringAsync();
        if (!res.IsSuccessStatusCode)
            throw new SupabaseException(JsonDefaults.ParseError(text, res.StatusCode));

        if (string.IsNullOrWhiteSpace(text)) return default;
        using var doc = JsonDocument.Parse(text);
        return doc.RootElement.Clone();
    }

    private static AuthSession ParseSession(JsonElement root, string? fallbackUsername)
    {
        var user = root.GetProperty("user");

        var username = fallbackUsername ?? "";
        if (user.TryGetProperty("user_metadata", out var meta) &&
            meta.ValueKind == JsonValueKind.Object &&
            meta.TryGetProperty("username", out var u) &&
            u.ValueKind == JsonValueKind.String)
        {
            username = u.GetString() ?? username;
        }

        var email = user.TryGetProperty("email", out var e) && e.ValueKind == JsonValueKind.String
            ? e.GetString() ?? ""
            : "";

        long expiresAt;
        if (root.TryGetProperty("expires_at", out var ea) && ea.ValueKind == JsonValueKind.Number)
        {
            expiresAt = ea.GetInt64();
        }
        else
        {
            var seconds = root.TryGetProperty("expires_in", out var ei) && ei.ValueKind == JsonValueKind.Number
                ? ei.GetInt64()
                : 3600;
            expiresAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + seconds;
        }

        return new AuthSession
        {
            AccessToken = root.GetProperty("access_token").GetString() ?? "",
            RefreshToken = root.GetProperty("refresh_token").GetString() ?? "",
            ExpiresAt = expiresAt,
            UserId = Guid.Parse(user.GetProperty("id").GetString()!),
            Email = email,
            Username = username,
        };
    }

    private async Task SetSessionAsync(AuthSession session)
    {
        Session = session;
        try
        {
            await _js.InvokeVoidAsync("localStorage.setItem", StorageKey,
                JsonSerializer.Serialize(session, JsonDefaults.Options));
        }
        catch { /* storage unavailable: session lives in memory only */ }
        Changed?.Invoke();
    }

    private async Task ClearAsync()
    {
        Session = null;
        try { await _js.InvokeVoidAsync("localStorage.removeItem", StorageKey); } catch { }
        Changed?.Invoke();
    }
}
