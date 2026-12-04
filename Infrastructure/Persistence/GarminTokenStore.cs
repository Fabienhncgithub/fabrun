using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace FabRun.Api.Infrastructure.Persistence;

/// <summary>Private, key-bound token cache that survives container restarts.</summary>
public sealed class GarminTokenStore(string path, string apiKey)
{
    private readonly string fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(apiKey)));
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    public sealed record CachedToken(string Fingerprint, string AccessToken, DateTimeOffset ExpiresAt);

    public async Task<CachedToken?> LoadAsync(string? rejected)
    {
        if (!File.Exists(path)) return null;
        try
        {
            SecureFileStorage.HardenExistingFile(path);
            await using var stream = File.OpenRead(path);
            var cached = await JsonSerializer.DeserializeAsync<CachedToken>(stream, Options);
            return cached is not null && cached.Fingerprint == fingerprint
                && cached.AccessToken != rejected && !string.IsNullOrWhiteSpace(cached.AccessToken)
                && cached.ExpiresAt > DateTimeOffset.UtcNow.AddMinutes(1) ? cached : null;
        }
        catch (JsonException) { return null; }
    }

    public Task SaveAsync(string token, DateTimeOffset expiresAt)
        => SecureFileStorage.WriteJsonAtomicallyAsync(path, new CachedToken(fingerprint, token, expiresAt), Options);

    public static DateTimeOffset Expiration(string token)
    {
        // Read only the lifetime; Garmin validates the token when it is used.
        try
        {
            var payload = token.Split('.')[1].Replace('-', '+').Replace('_', '/');
            payload = payload.PadRight((payload.Length + 3) / 4 * 4, '=');
            using var json = JsonDocument.Parse(Convert.FromBase64String(payload));
            return DateTimeOffset.FromUnixTimeSeconds(json.RootElement.GetProperty("exp").GetInt64()).AddMinutes(-1);
        }
        catch (Exception ex) when (ex is FormatException or JsonException or IndexOutOfRangeException
            or KeyNotFoundException or InvalidOperationException or ArgumentOutOfRangeException)
        {
            return DateTimeOffset.UtcNow.AddHours(23);
        }
    }
}
