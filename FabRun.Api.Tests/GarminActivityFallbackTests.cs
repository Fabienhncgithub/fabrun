using System.Net;
using FabRun.Api.Infrastructure.Persistence;
using FabRun.Api.Models;
using FabRun.Api.Services;
using Microsoft.Extensions.Configuration;

namespace FabRun.Api.Tests;

public class GarminActivityFallbackTests
{
    [Theory]
    [InlineData(HttpStatusCode.InternalServerError, true)]
    [InlineData(HttpStatusCode.TooManyRequests, true)]
    [InlineData(HttpStatusCode.Forbidden, false)]
    public async Task RestartKeepsDatedActivitiesDuringOutageButDoesNotHideDeniedAccess(HttpStatusCode status, bool fallback)
    {
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var store = new GarminActivityStore(Path.Combine(directory, "activities.json"), "key");
            var date = DateTimeOffset.UtcNow.AddDays(-1);
            await store.SaveAsync(date, new List<Activity> { new(1, "Run", 5000, 1500, 10, "2026-12-03T08:00:00Z", 3, "Test") });
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["GARMIN_PERSONAL_API_KEY"] = "key" }).Build();
            var service = new GarminService(new FailureFactory(status), config, activityStore: store);
            if (fallback)
            {
                var activities = await service.AllActivitiesAsync(true, default);
                Assert.Equal(1, Assert.Single(activities).id);
                Assert.Contains("pas encore synchronisées", service.ActivitySyncWarning);
                Assert.Equal(date, (await store.LoadAsync())!.SyncedAtUtc);
            }
            else await Assert.ThrowsAsync<HttpRequestException>(() => service.AllActivitiesAsync(true, default));
            Assert.Null(await new GarminActivityStore(Path.Combine(directory, "activities.json"), "other-key").LoadAsync());
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    private sealed class FailureFactory(HttpStatusCode status) : HttpMessageHandler, IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(this, false) { BaseAddress = new Uri("https://personal.connectapi.garmin.com/") };
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            => Task.FromResult(new HttpResponseMessage(status));
    }
}
