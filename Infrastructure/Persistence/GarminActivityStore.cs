using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FabRun.Api.Models;

namespace FabRun.Api.Infrastructure.Persistence;

public sealed class GarminActivityStore(string path, string apiKey)
{
    private readonly string fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(apiKey)));
    public sealed record Snapshot(string Fingerprint, DateTimeOffset SyncedAtUtc, List<Activity> Activities);

    public async Task<Snapshot?> LoadAsync()
    {
        if (!File.Exists(path)) return null;
        try
        {
            SecureFileStorage.HardenExistingFile(path);
            await using var stream = File.OpenRead(path);
            var saved = await JsonSerializer.DeserializeAsync<Snapshot>(stream);
            return saved?.Fingerprint == fingerprint && saved.Activities is not null ? saved : null;
        }
        catch (JsonException) { return null; }
    }

    public Task SaveAsync(DateTimeOffset date, List<Activity> activities)
        => SecureFileStorage.WriteJsonAtomicallyAsync(path, new Snapshot(fingerprint, date, activities), new JsonSerializerOptions());
}
