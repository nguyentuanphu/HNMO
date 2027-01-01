// The website's "Download HNMO" link (bridge/LatestReleaseCache.cs): the hub's /api/latest is asked once an hour, and
// 5 minutes after a failure, whatever the number of visitors (each hub call is a paid function call).
using System;
using System.Threading.Tasks;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

[TestFixture]
public class LatestReleaseCacheTests
{
    [Test]
    public async Task TheHubIsAskedOnceAnHourAsync()
    {
        var cache = new LatestReleaseCache();
        var calls = 0;
        Task<string?> Fetch()
        {
            calls++;
            return Task.FromResult<string?>("https://downloads.example/HNMO.zip");
        }

        var now = new DateTime(2026, 11, 28, 0, 0, 0, DateTimeKind.Utc);
        for (var visitor = 0; visitor < 500; visitor++)
        {
            Assert.That(await cache.GetAsync(Fetch, now.AddSeconds(visitor)), Is.EqualTo("https://downloads.example/HNMO.zip"));
        }

        Assert.That(calls, Is.EqualTo(1));
        await cache.GetAsync(Fetch, now.AddMinutes(61));
        Assert.That(calls, Is.EqualTo(2));
    }

    [Test]
    public async Task AFailureIsKeptFiveMinutesAsync()
    {
        var cache = new LatestReleaseCache();
        var calls = 0;
        Task<string?> Fail()
        {
            calls++;
            return Task.FromResult<string?>(null);
        }

        var now = new DateTime(2026, 11, 28, 0, 0, 0, DateTimeKind.Utc);
        Assert.That(await cache.GetAsync(Fail, now), Is.Null);
        Assert.That(await cache.GetAsync(Fail, now.AddMinutes(4)), Is.Null);
        Assert.That(calls, Is.EqualTo(1));
        await cache.GetAsync(Fail, now.AddMinutes(6));
        Assert.That(calls, Is.EqualTo(2));
    }

    [Test]
    public async Task VisitorsAtOnceMakeOneCallAsync()
    {
        var cache = new LatestReleaseCache();
        var calls = 0;
        var gate = new TaskCompletionSource<string?>();
        Task<string?> Slow()
        {
            calls++;
            return gate.Task;
        }

        var now = DateTime.UtcNow;
        var visitors = new Task<string?>[20];
        for (var i = 0; i < visitors.Length; i++)
        {
            visitors[i] = cache.GetAsync(Slow, now);
        }

        gate.SetResult("https://downloads.example/HNMO.zip");
        Assert.That(await Task.WhenAll(visitors), Has.All.EqualTo("https://downloads.example/HNMO.zip"));
        Assert.That(calls, Is.EqualTo(1));
    }

    [Test]
    public async Task HubDownloadStatusCacheRespectsShortTtlAndCoalescesConcurrentRequestsAsync()
    {
        var cache = new HubDownloadStatusCache();
        var calls = 0;
        var gate = new TaskCompletionSource<(HubDownloadStatus Status, bool Ok)>();
        Task<(HubDownloadStatus Status, bool Ok)> FetchPending()
        {
            calls++;
            return gate.Task;
        }

        var now = new DateTime(2026, 12, 18, 0, 0, 0, DateTimeKind.Utc);
        var pending = new Task<HubDownloadStatus>[15];
        for (var i = 0; i < pending.Length; i++)
        {
            pending[i] = cache.GetAsync(FetchPending, now);
        }

        var paused = HubDownloadStatus.FailOpen with { Client = false, Macos = false, MacosComingSoon = true, MacosMessage = "macOS version coming soon" };
        gate.SetResult((paused, true));
        var resolved = await Task.WhenAll(pending);
        Assert.That(calls, Is.EqualTo(1));
        Assert.That(resolved.All(s => !s.Client && s.MacosComingSoon), Is.True);

        // Within Fresh (5 min), cached status is served without calling the hub again.
        Assert.That((await cache.GetAsync(FetchPending, now.AddMinutes(4))).Client, Is.False);
        Assert.That(calls, Is.EqualTo(1));

        // After Fresh expires, hub is asked once more.
        var resumed = HubDownloadStatus.FailOpen with { Client = true, Macos = true, MacosComingSoon = false };
        var refreshed = await cache.GetAsync(() => { calls++; return Task.FromResult((resumed, true)); }, now.AddMinutes(6));
        Assert.That(calls, Is.EqualTo(2));
        Assert.That(refreshed.Client, Is.True);
    }

    [Test]
    public async Task HubDownloadStatusCacheFailsOpenAndRetriesAfterFailureWindowAsync()
    {
        var cache = new HubDownloadStatusCache();
        var calls = 0;
        Task<(HubDownloadStatus Status, bool Ok)> Fail()
        {
            calls++;
            return Task.FromResult((HubDownloadStatus.FailOpen, false));
        }

        var now = new DateTime(2026, 12, 18, 0, 0, 0, DateTimeKind.Utc);
        var first = await cache.GetAsync(Fail, now);
        Assert.That(first.Client, Is.True);
        Assert.That(first.MacosComingSoon, Is.False);
        Assert.That((await cache.GetAsync(Fail, now.AddSeconds(30))).Client, Is.True);
        Assert.That(calls, Is.EqualTo(1));

        // After AfterFailure (1 min), hub is retried cleanly.
        var recovered = await cache.GetAsync(
            () =>
            {
                calls++;
                return Task.FromResult((HubDownloadStatus.FailOpen with { Client = false }, true));
            },
            now.AddMinutes(2));
        Assert.That(calls, Is.EqualTo(2));
        Assert.That(recovered.Client, Is.False);
    }
}
