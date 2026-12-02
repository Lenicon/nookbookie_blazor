using System.Net;
using System.Text.Json;

namespace nookbookie.Services;

public sealed record SupabaseConfig(string Url, string AnonKey)
{
    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(Url) &&
        !string.IsNullOrWhiteSpace(AnonKey) &&
        !Url.Contains("YOUR-", StringComparison.OrdinalIgnoreCase) &&
        !AnonKey.Contains("YOUR-", StringComparison.OrdinalIgnoreCase);

    public Uri BaseUri => new(IsConfigured ? Url.TrimEnd('/') + "/" : "https://not-configured.invalid/");
}

public sealed class SupabaseException : Exception
{
    public SupabaseException(string message) : base(message) { }
}

public static class JsonDefaults
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>Pulls a human-readable message out of a Supabase / PostgREST / GoTrue error body.</summary>
    public static string ParseError(string body, HttpStatusCode status)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            foreach (var key in new[] { "error_description", "msg", "message", "error" })
            {
                if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                    doc.RootElement.TryGetProperty(key, out var v) &&
                    v.ValueKind == JsonValueKind.String)
                {
                    return v.GetString() ?? $"Request failed ({(int)status})";
                }
            }
        }
        catch { /* not JSON */ }
        return $"Request failed ({(int)status})";
    }
}
