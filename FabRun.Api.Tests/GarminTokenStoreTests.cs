using System.Text;
using System.Text.Json;
using FabRun.Api.Infrastructure.Persistence;
using FabRun.Api.Services;
using Microsoft.Extensions.Configuration;

namespace FabRun.Api.Tests;

public class GarminTokenStoreTests
{
    [Fact]
    public async Task ServiceCanReadActivitiesWhenTokenEndpointIsUnavailableAfterRestart()
    {
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "token.json");
        try
        {
            await new GarminTokenStore(path, "key").SaveAsync("cached-token", DateTimeOffset.UtcNow.AddHours(2));
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
                { ["GARMIN_PERSONAL_API_KEY"] = "key" }).Build();
            var service = new GarminService(new CachedTokenFactory(), config, new GarminTokenStore(path, "key"));
            Assert.Empty(await service.AllActivitiesAsync(true, default));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    private sealed class CachedTokenFactory : HttpMessageHandler, IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(this, false) { BaseAddress = new Uri("https://personal.connectapi.garmin.com/") };
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("cached-token", request.Headers.Authorization?.Parameter);
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent("[]") });
        }
    }

    [Fact]
    public async Task CacheSurvivesRestartButRejectsExpiredRotatedAndRejectedTokens()
    {
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "token.json");
        try
        {
            var store = new GarminTokenStore(path, "key-one");
            await store.SaveAsync("valid-token", DateTimeOffset.UtcNow.AddHours(2));
            Assert.Equal("valid-token", (await new GarminTokenStore(path, "key-one").LoadAsync(null))?.AccessToken);
            Assert.Null(await new GarminTokenStore(path, "key-two").LoadAsync(null));
            Assert.Null(await store.LoadAsync("valid-token"));
            if (!OperatingSystem.IsWindows())
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
            await store.SaveAsync("expired", DateTimeOffset.UtcNow.AddMinutes(-1));
            Assert.Null(await store.LoadAsync(null));
            await File.WriteAllTextAsync(path, "broken JSON");
            Assert.Null(await store.LoadAsync(null));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Fact]
    public void ExpirationUsesGarminJwtLifetime()
    {
        var expires = DateTimeOffset.UtcNow.AddHours(3).ToUnixTimeSeconds();
        var payload = Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { exp = expires })))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(expires).AddMinutes(-1), GarminTokenStore.Expiration($"header.{payload}.signature"));
    }
}
