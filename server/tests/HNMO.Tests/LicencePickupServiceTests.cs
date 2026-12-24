// <copyright file="LicencePickupServiceTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Threading;
using HNMO.Interfaces;
using HNMO.Startup;
using Microsoft.Extensions.Logging;
using Moq;

/// <summary>
/// Verifies that <see cref="LicencePickupService"/> checks the licence file silently and applies once per real change.
/// </summary>
[TestFixture]
public sealed class LicencePickupServiceTests
{
    /// <summary>10 ticks with missing file and 10 ticks with unchanged file produce 0 applies and 0 log lines.</summary>
    [Test]
    public async Task MissingAndUnchangedFileDoNotApplyOrLogAsync()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero));
        var state = LicencePickupService.LicenceFileState.Missing();
        var logger = new RecordingLogger();
        var licences = new Mock<IHostLicenseProvider>();
        licences.Setup(l => l.GetStatus(It.IsAny<string?>()))
            .Returns(new LicenseStatusInfo(10, "none", "machine", "license.hnmo", false));
        licences.Setup(l => l.Apply(It.IsAny<string?>()))
            .Returns(new LicenseStatusInfo(50, "ok", "machine", "license.hnmo", true, true, "Test"));

        var service = new LicencePickupService(licences.Object, logger, clock, _ => state);

        for (var i = 0; i < 10; i++)
        {
            await service.RunOnceAsync(clock.GetUtcNow().UtcDateTime).ConfigureAwait(false);
            clock.Advance(TimeSpan.FromSeconds(20));
        }

        licences.Verify(l => l.Apply(It.IsAny<string?>()), Times.Never);
        Assert.That(logger.Entries, Is.Empty);

        // Create file -> applies once, then 10 unchanged ticks -> 0 extra applies and 0 log lines.
        state = LicencePickupService.LicenceFileState.Present("HASH-1");
        await service.RunOnceAsync(clock.GetUtcNow().UtcDateTime).ConfigureAwait(false);
        licences.Verify(l => l.Apply(It.IsAny<string?>()), Times.Once);

        for (var i = 0; i < 10; i++)
        {
            clock.Advance(TimeSpan.FromSeconds(20));
            await service.RunOnceAsync(clock.GetUtcNow().UtcDateTime).ConfigureAwait(false);
        }

        licences.Verify(l => l.Apply(It.IsAny<string?>()), Times.Once);
        Assert.That(logger.Entries, Is.Empty);
    }

    /// <summary>Create, change, delete, and read-error each apply exactly once, and failed Apply retries.</summary>
    [Test]
    public async Task CreateChangeDeleteAndReadErrorEachApplyOnceAsync()
    {
        var clock = new FakeClock(new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero));
        var state = LicencePickupService.LicenceFileState.Missing();
        var logger = new RecordingLogger();
        var licences = new Mock<IHostLicenseProvider>();
        licences.Setup(l => l.GetStatus(It.IsAny<string?>()))
            .Returns(new LicenseStatusInfo(10, "none", "machine", "license.hnmo", false));
        var throwOnApply = false;
        licences.Setup(l => l.Apply(It.IsAny<string?>()))
            .Returns(() =>
            {
                if (throwOnApply)
                {
                    throw new IOException("locked");
                }

                return new LicenseStatusInfo(50, "ok", "machine", "license.hnmo", true, true, "Test");
            });

        var service = new LicencePickupService(licences.Object, logger, clock, _ => state);
        await service.RunOnceAsync(clock.GetUtcNow().UtcDateTime).ConfigureAwait(false);

        // Create
        state = LicencePickupService.LicenceFileState.Present("HASH-1");
        await service.RunOnceAsync(clock.GetUtcNow().UtcDateTime).ConfigureAwait(false);
        licences.Verify(l => l.Apply(It.IsAny<string?>()), Times.Exactly(1));

        // Change with transient Apply failure -> retries on next tick and succeeds once
        throwOnApply = true;
        state = LicencePickupService.LicenceFileState.Present("HASH-2");
        Assert.ThrowsAsync<IOException>(async () => await service.RunOnceAsync(clock.GetUtcNow().UtcDateTime).ConfigureAwait(false));
        throwOnApply = false;
        await service.RunOnceAsync(clock.GetUtcNow().UtcDateTime).ConfigureAwait(false);
        await service.RunOnceAsync(clock.GetUtcNow().UtcDateTime).ConfigureAwait(false);
        licences.Verify(l => l.Apply(It.IsAny<string?>()), Times.Exactly(3));

        // Delete
        state = LicencePickupService.LicenceFileState.Missing();
        await service.RunOnceAsync(clock.GetUtcNow().UtcDateTime).ConfigureAwait(false);
        await service.RunOnceAsync(clock.GetUtcNow().UtcDateTime).ConfigureAwait(false);
        licences.Verify(l => l.Apply(It.IsAny<string?>()), Times.Exactly(4));

        // Read error
        state = LicencePickupService.LicenceFileState.ReadError();
        await service.RunOnceAsync(clock.GetUtcNow().UtcDateTime).ConfigureAwait(false);
        await service.RunOnceAsync(clock.GetUtcNow().UtcDateTime).ConfigureAwait(false);
        licences.Verify(l => l.Apply(It.IsAny<string?>()), Times.Exactly(5));
        Assert.That(logger.Entries, Is.Empty);
    }

    /// <summary>A licence that comes by itself replaces a running one with another id only when nothing is lost.</summary>
    /// <param name="players">Its players.</param>
    /// <param name="days">Its days from today; 0 has no end.</param>
    /// <param name="folders">Its folders.</param>
    /// <param name="season">Its only season, or null for all.</param>
    /// <param name="feature">Its feature.</param>
    /// <param name="less">Whether something is lost.</param>
    [TestCase(50, 0, 2, null, "payments-vip", false)]
    [TestCase(200, 0, 3, null, "payments-vip", false)]
    [TestCase(49, 0, 2, null, "payments-vip", true)]
    [TestCase(200, 14, 2, null, "payments-vip", true)]
    [TestCase(200, 0, 1, null, "payments-vip", true)]
    [TestCase(200, 0, 2, "s6", "payments-vip", true)]
    [TestCase(200, 0, 2, null, "other", true)]
    public void GivenLicenceNeverTakesSomethingAway(int players, int days, int folders, string? season, string feature, bool less)
    {
        var current = new LicenseStatusInfo(50, "ok", "machine", "license.hnmo", true, true, "Test", Folders: 2, Features: ["payments-vip"]);
        var next = new LicenseStatusInfo(
            players,
            "ok",
            "machine",
            "license.hnmo",
            true,
            true,
            "Test",
            days == 0 ? null : DateOnly.FromDateTime(DateTime.UtcNow).AddDays(days),
            season is null ? null : [season],
            folders,
            [feature]);
        Assert.That(GameLogic.DeveloperHub.GivesLess(current, next), Is.EqualTo(less));
    }

    /// <summary>
    /// Should-Fix #3: When Season 6.3 is disabled, Season 9 becomes the active primary realm and polls the hub
    /// for pending licence purchases; when Season 6.3 is enabled, Season 9 stays silent so only S6 polls.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    [NonParallelizable]
    public async Task SecondaryInstance_PollsHubPurchase_WhenSeasonSixIsDisabledAsync()
    {
        var dir = Directory.CreateTempSubdirectory("hnmo-lic-pickup-");
        var settingsPath = Path.Combine(dir.FullName, HostSettingsStore.FileName);
        var statePath = Path.Combine(dir.FullName, "developer-hub.json");

        var prevHub = Environment.GetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName);
        var prevSeason = Environment.GetEnvironmentVariable(HnmoSeasonInstance.EnvironmentVariableName);
        var prevSettings = Environment.GetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName);
        var prevState = HNMO.GameLogic.DeveloperHub.StateFile;
        var prevMachine = HNMO.GameLogic.DeveloperHub.MachineId;
        try
        {
            using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            listener.Start();
            var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
            var hitCount = 0;
            using var serverCts = new CancellationTokenSource();
            var serverLoop = Task.Run(async () =>
            {
                while (!serverCts.IsCancellationRequested)
                {
                    try
                    {
                        using var sock = await listener.AcceptTcpClientAsync(serverCts.Token).ConfigureAwait(false);
                        Interlocked.Increment(ref hitCount);
                        using var stream = sock.GetStream();
                        var buf = new byte[4096];
                        _ = await stream.ReadAsync(buf, serverCts.Token).ConfigureAwait(false);
                        var body = """{"status":"open","orderStatus":"pending","retryAfterSeconds":60}""";
                        var raw = System.Text.Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n{body}");
                        await stream.WriteAsync(raw, serverCts.Token).ConfigureAwait(false);
                    }
                    catch
                    {
                        break;
                    }
                }
            });

            Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, $"http://127.0.0.1:{port}");
            Environment.SetEnvironmentVariable(HnmoSeasonInstance.EnvironmentVariableName, HnmoSeasonInstance.SeasonNine);
            Environment.SetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName, settingsPath);

            // Seed shared developer-hub.json with an active purchase awaiting poll.
            HNMO.GameLogic.DeveloperHub.StateFile = statePath;
            HNMO.GameLogic.DeveloperHub.MachineId = "machine-pickup-s9";
            HNMO.GameLogic.DeveloperHub.ResetMemoryState();
            var nowUtc = new DateTime(2026, 12, 17, 2, 0, 0, DateTimeKind.Utc);
            HNMO.GameLogic.DeveloperHub.ChangeState(s =>
            {
                s.Request = new HNMO.GameLogic.DeveloperHubRequest { Id = "req-1", Token = "tok-1", Status = "open" };
                s.Purchase = new HNMO.GameLogic.DeveloperHubPurchase
                {
                    PackageId = "p50",
                    Order = "ord-1",
                    Provider = "stripe",
                    NextCheckUtc = nowUtc.AddMinutes(-1),
                };
            });

            HostSettingsStore.Save(settingsPath, new HostSettings { SeasonSixEnabled = false, SeasonNineEnabled = true });
            await InvokePurchasePollForSeasonAsync(HnmoSeasonInstance.SeasonNine, nowUtc).ConfigureAwait(false);
            Assert.That(hitCount, Is.GreaterThanOrEqualTo(1), "Season 9 must poll hub purchases when Season 6.3 is disabled.");

            var beforeWithS6On = hitCount;
            HostSettingsStore.Save(settingsPath, new HostSettings { SeasonSixEnabled = true, SeasonNineEnabled = true });
            HNMO.GameLogic.DeveloperHub.ChangeState(s =>
            {
                if (s.Purchase is { } p)
                {
                    p.NextCheckUtc = nowUtc.AddMinutes(-1);
                }
            });
            await InvokePurchasePollForSeasonAsync(HnmoSeasonInstance.SeasonNine, nowUtc).ConfigureAwait(false);
            Assert.That(hitCount, Is.EqualTo(beforeWithS6On), "Season 9 must not duplicate purchase polling when Season 6.3 is enabled.");

            serverCts.Cancel();
            listener.Stop();
            await serverLoop.ConfigureAwait(false);
        }
        finally
        {
            Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, prevHub);
            Environment.SetEnvironmentVariable(HnmoSeasonInstance.EnvironmentVariableName, prevSeason);
            Environment.SetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName, prevSettings);
            HNMO.GameLogic.DeveloperHub.StateFile = prevState;
            HNMO.GameLogic.DeveloperHub.MachineId = prevMachine;
            HNMO.GameLogic.DeveloperHub.ResetMemoryState();
            if (dir.Exists)
            {
                dir.Delete(recursive: true);
            }
        }
    }

    private static async Task InvokePurchasePollForSeasonAsync(string currentSeason, DateTime nowUtc)
    {
        var clock = new FakeClock(new DateTimeOffset(nowUtc, TimeSpan.Zero));
        var service = new LicencePickupService(
            new StubLicences(),
            new RecordingLogger(),
            clock,
            _ => LicencePickupService.LicenceFileState.Missing(),
            resolveConfiguredPath: null,
            isPrimaryHub: () => HnmoSeasonInstance.IsPrimaryHubInstance(
                currentSeason,
                HostSettingsStore.TryLoad(HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory))));
        await service.RunOnceAsync(nowUtc).ConfigureAwait(false);
    }

    private sealed class StubLicences : IHostLicenseProvider
    {
        public LicenseStatusInfo GetStatus(string? configuredPath) => new(10, "none", "machine", "license.hnmo", false);

        public LicenseStatusInfo Check(byte[] content) => new(10, "none", "machine", "license.hnmo", true);

        public LicenseStatusInfo Apply(string? configuredPath) => this.GetStatus(configuredPath);
    }

    private sealed class FakeClock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public override DateTimeOffset GetUtcNow() => this._now;

        public void Advance(TimeSpan delta) => this._now += delta;
    }

    private sealed class RecordingLogger : ILogger<LicencePickupService>
    {
        public List<string> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => this.Entries.Add(formatter(state, exception));
    }
}
