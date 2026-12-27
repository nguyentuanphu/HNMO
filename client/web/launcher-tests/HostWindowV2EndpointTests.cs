// <copyright file="HostWindowV2EndpointTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HNMO.Interfaces;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>
/// Integration tests for Mock-up V2 bridge endpoints: <c>HasDatabaseDump</c> detection,
/// <c>GET /api/control/backups</c>, <c>GET /api/control/host-window/summary</c> V2 fields,
/// and 5/10/30m scheduled restart countdown + cancel endpoints.
/// </summary>
[TestFixture]
[NonParallelizable]
public class HostWindowV2EndpointTests
{
    private static readonly string Secret = Convert.ToHexString(Enumerable.Repeat((byte)0xAB, 32).ToArray()).ToLowerInvariant();

    [Test]
    public async Task BackupDumpFlagAndControlBackupsEndpoint_IdentifyDatabaseDumpCorrectlyAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-v2-backups-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        Directory.CreateDirectory(Path.Combine(save, "backups"));
        File.WriteAllText(Path.Combine(save, "hnmo-state.json"), "{\"ok\":true}");

        var cfgOnly = ControlOperations.CreateBackupZip(save, databaseDumpSqlPath: null, utcNow: new DateTimeOffset(2026, 12, 15, 9, 0, 0, TimeSpan.Zero), encrypt: false);
        var withDb = ControlOperations.CreateBackupZip(save, databaseDumpSqlPath: null, utcNow: new DateTimeOffset(2026, 12, 16, 9, 0, 0, TimeSpan.Zero), encrypt: false);
        var withDbPath = Path.Combine(save, "backups", withDb.FileName);
        using (var zip = ZipFile.Open(withDbPath, ZipArchiveMode.Update))
        {
            var entry = zip.CreateEntry("database.sql");
            using var writer = new StreamWriter(entry.Open());
            writer.Write("-- PostgreSQL database dump\n");
        }

        Assert.That(cfgOnly.HasDatabaseDump, Is.False);
        var listed = ControlOperations.ListBackups(save);
        Assert.That(listed.First(b => b.FileName == withDb.FileName).HasDatabaseDump, Is.True);
        Assert.That(listed.First(b => b.FileName == cfgOnly.FileName).HasDatabaseDump, Is.False);

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddHttpClient();
        await using var app = builder.Build();
        using var http = new HttpClient();
        var options = new LauncherOptions { HostSetupToken = Secret, SavePath = save };
        ControlEndpoints.Map(app, null, null, options, root, root, http, NullLogger.Instance);
        try
        {
            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();

            using var anon = new HttpClient { BaseAddress = new Uri(address) };
            Assert.That((await anon.GetAsync("/api/control/backups")).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

            using var host = new HttpClient { BaseAddress = new Uri(address) };
            host.DefaultRequestHeaders.Add(HostSetupSecret.HeaderName, Secret);
            var resp = await host.GetAsync("/api/control/backups");
            Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.OK));

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            var jsonRoot = doc.RootElement;
            var backupsArr = jsonRoot.GetProperty("backups").EnumerateArray().ToList();
            Assert.That(backupsArr, Has.Count.EqualTo(2));
            Assert.That(backupsArr.First(x => x.GetProperty("fileName").GetString() == withDb.FileName).GetProperty("hasDatabaseDump").GetBoolean(), Is.True);
            Assert.That(backupsArr.First(x => x.GetProperty("fileName").GetString() == cfgOnly.FileName).GetProperty("hasDatabaseDump").GetBoolean(), Is.False);
            Assert.That(jsonRoot.GetProperty("lastBackup").GetProperty("fileName").GetString(), Is.EqualTo(withDb.FileName));
            Assert.That(jsonRoot.GetProperty("totalBytes").GetInt64(), Is.GreaterThan(0));
        }
        finally
        {
            await app.StopAsync();
            try { Directory.Delete(root, true); } catch (IOException) { }
        }
    }

    [Test]
    public async Task HostWindowSummaryAndRestartCountdownEndpoints_ExposeV2FieldsAndCancelCleanlyAsync()
    {
        HostRestartCountdown.Cancel();
        var root = Path.Combine(Path.GetTempPath(), "hnmo-v2-summary-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        var serverDir = Path.Combine(root, "server");
        Directory.CreateDirectory(Path.Combine(save, "backups"));
        Directory.CreateDirectory(serverDir);
        File.WriteAllText(Path.Combine(save, "setup-complete.json"), "{\"gameName\":\"HenryN Test Realm\"}");
        File.WriteAllText(Path.Combine(save, "hnmo-state.json"), "{\"ok\":true}");
        var createdBackup = ControlOperations.CreateBackupZip(save, databaseDumpSqlPath: null, utcNow: new DateTimeOffset(2026, 12, 16, 10, 30, 0, TimeSpan.Zero), encrypt: false);
        using (var zip = ZipFile.Open(Path.Combine(save, "backups", createdBackup.FileName), ZipArchiveMode.Update))
        {
            var entry = zip.CreateEntry("database.sql");
            using var writer = new StreamWriter(entry.Open());
            writer.Write("-- dump");
        }

        var options = new LauncherOptions
        {
            Enabled = true,
            HostSetupToken = Secret,
            SavePath = save,
            ServerPath = serverDir,
            PostgresPath = Path.Combine(root, "postgres", "bin"),
            AdminUrl = "http://127.0.0.1:19895",
            ConnectServerPort = 49406,
            DatabasePort = 59432,
            WebPort = 18880,
            SeasonNineDataAvailable = false,
        };
        var launcher = new GameLauncher(options, root, new StubLifetime(), NullLogger<GameLauncher>.Instance);
        var readiness = new RealmReadiness(
            new FailingRelayChannelFactory(),
            RelayRoutingTests.Catalog(),
            NullLogger.Instance,
            new HNMO.Network.ProxyHeader.OffsetSetting(0, null));
        readiness.Store(new RealmReadinessState(
            HnmoSeasonInstance.SeasonSix,
            ReadinessStates.Unready,
            true,
            WebReady: false,
            DesktopReady: true,
            ConnectServerPort: 49406,
            DateTime.UtcNow,
            null,
            "relay_timeout",
            [],
            [],
            null,
            null,
            null,
            null));

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddHttpClient();
        await using var app = builder.Build();
        using var http = new HttpClient();
        ControlEndpoints.Map(app, launcher, null, options, root, root, http, NullLogger.Instance, readiness: readiness);
        try
        {
            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();

            using var anon = new HttpClient { BaseAddress = new Uri(address) };
            Assert.That((await anon.GetAsync("/api/control/host-window/summary")).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That((await anon.PostAsJsonAsync("/api/control/host-window/restart-countdown", new { minutes = 5 })).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That((await anon.PostAsync("/api/control/host-window/restart-countdown/cancel", null)).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

            using var host = new HttpClient { BaseAddress = new Uri(address) };
            host.DefaultRequestHeaders.Add(HostSetupSecret.HeaderName, Secret);

            var scheduleResp = await host.PostAsJsonAsync("/api/control/host-window/restart-countdown", new { minutes = 10 });
            Assert.That(scheduleResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            using (var schedDoc = JsonDocument.Parse(await scheduleResp.Content.ReadAsStringAsync()))
            {
                Assert.That(schedDoc.RootElement.GetProperty("minutes").GetInt32(), Is.EqualTo(10));
                var sr = schedDoc.RootElement.GetProperty("scheduledRestart");
                Assert.That(sr.GetProperty("active").GetBoolean(), Is.True);
                Assert.That(sr.GetProperty("remainingSeconds").GetInt32(), Is.GreaterThan(500));
            }

            var summaryResp = await host.GetAsync("/api/control/host-window/summary");
            Assert.That(summaryResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            using (var sumDoc = JsonDocument.Parse(await summaryResp.Content.ReadAsStringAsync()))
            {
                var r = sumDoc.RootElement;
                Assert.That(r.GetProperty("gameName").GetString(), Is.EqualTo("HenryN Test Realm"));
                Assert.That(r.GetProperty("desktopReady").GetBoolean(), Is.True);
                Assert.That(r.GetProperty("webGame").GetBoolean(), Is.False);
                Assert.That(r.GetProperty("webGameReason").GetString(), Is.EqualTo("relay_timeout"));
                Assert.That(r.GetProperty("backups")[0].GetProperty("hasDatabaseDump").GetBoolean(), Is.True);
                Assert.That(r.GetProperty("lastBackup").GetProperty("fileName").GetString(), Is.EqualTo(createdBackup.FileName));
                Assert.That(r.GetProperty("recentEvents").EnumerateArray().Any(e => e.GetProperty("message").GetString()!.Contains("10 min", StringComparison.Ordinal)), Is.True);
                Assert.That(r.GetProperty("realmStatuses")[0].TryGetProperty("onlineCount", out _), Is.True);
                Assert.That(r.GetProperty("scheduledRestart").GetProperty("active").GetBoolean(), Is.True);
            }

            // No admin panel answers in this test: the host account state is unknown, so the window must not lock.
            using (var unknownDoc = JsonDocument.Parse(await (await host.GetAsync("/api/control/host-window/summary")).Content.ReadAsStringAsync()))
            {
                Assert.That(unknownDoc.RootElement.GetProperty("hostAccountReady").ValueKind, Is.EqualTo(JsonValueKind.Null));
            }

            File.WriteAllText(Path.Combine(save, HostAccountEndpoints.HostAccountReadyFileName), "{}");
            using (var readyDoc = JsonDocument.Parse(await (await host.GetAsync("/api/control/host-window/summary")).Content.ReadAsStringAsync()))
            {
                Assert.That(readyDoc.RootElement.GetProperty("hostAccountReady").GetBoolean(), Is.True);
            }

            var cancelResp = await host.PostAsync("/api/control/host-window/restart-countdown/cancel", null);
            Assert.That(cancelResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            using (var cancelDoc = JsonDocument.Parse(await cancelResp.Content.ReadAsStringAsync()))
            {
                Assert.That(cancelDoc.RootElement.GetProperty("scheduledRestart").GetProperty("active").GetBoolean(), Is.False);
            }
        }
        finally
        {
            HostRestartCountdown.Cancel();
            await app.StopAsync();
            try { Directory.Delete(root, true); } catch (IOException) { }
        }
    }

    [Test]
    public async Task HostRecentEvents_UsesConfiguredHostTimeZone_NotHardcodedSydneyAsync()
    {
        HostRecentEvents.ClearForTests();
        var root = Path.Combine(Path.GetTempPath(), "hnmo-v2-tz-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        var serverDir = Path.Combine(root, "server");
        Directory.CreateDirectory(save);
        Directory.CreateDirectory(serverDir);

        var settingsPath = Path.Combine(save, "hnmo-settings.json");
        HostSettingsStore.Save(settingsPath, new HostSettings { TimeZoneId = "UTC" });

        var options = new LauncherOptions
        {
            Enabled = true,
            HostSetupToken = Secret,
            SavePath = save,
            ServerPath = serverDir,
            SettingsFilePath = settingsPath,
            PostgresPath = Path.Combine(root, "postgres", "bin"),
            AdminUrl = "http://127.0.0.1:19895",
            ConnectServerPort = 49406,
            DatabasePort = 59432,
            WebPort = 18881,
            SeasonNineDataAvailable = false,
        };
        var launcher = new GameLauncher(options, root, new StubLifetime(), NullLogger<GameLauncher>.Instance);
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddHttpClient();
        await using var app = builder.Build();
        using var http = new HttpClient();
        ControlEndpoints.Map(app, launcher, null, options, root, root, http, NullLogger.Instance);
        try
        {
            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();

            using var host = new HttpClient { BaseAddress = new Uri(address) };
            host.DefaultRequestHeaders.Add(HostSetupSecret.HeaderName, Secret);

            var beforeUtc = DateTimeOffset.UtcNow;
            var resp = await host.PostAsync("/api/control/host-window/restart-countdown/cancel", null);
            var afterUtc = DateTimeOffset.UtcNow;
            Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.OK));

            var summaryResp = await host.GetAsync("/api/control/host-window/summary");
            Assert.That(summaryResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            using var sumDoc = JsonDocument.Parse(await summaryResp.Content.ReadAsStringAsync());
            var latestEvent = sumDoc.RootElement.GetProperty("recentEvents").EnumerateArray().First();
            var recordedTime = latestEvent.GetProperty("time").GetString();

            var validUtcTimes = new[] { beforeUtc.ToString("HH:mm"), afterUtc.ToString("HH:mm") };
            var sydneyTime = ControlOperations.FormatSydneyTime(afterUtc).Substring(11, 5);
            Assert.That(recordedTime, Is.AnyOf(validUtcTimes), "New host events must format timestamps in configured/host timezone, not hardcoded Sydney.");
            Assert.That(recordedTime, Is.Not.EqualTo(sydneyTime));

            // Also verify unset TimeZoneId falls back to host local / caller fallback instead of hardcoded Sydney.
            HostSettingsStore.Save(settingsPath, new HostSettings { TimeZoneId = string.Empty });
            var customFallback = TimeZoneInfo.CreateCustomTimeZone("TestNonSydney", TimeSpan.FromHours(-5), "Test (-05:00)", "Test");
            var resolved = HostRecentEvents.ResolveTimeZone(settingsPath, customFallback);
            Assert.That(resolved.Id, Is.EqualTo(customFallback.Id));
            Assert.That(HostRecentEvents.ResolveTimeZone(null).Id, Is.EqualTo(TimeZoneInfo.Local.Id));
        }
        finally
        {
            HostRecentEvents.ClearForTests();
            await app.StopAsync();
            try { Directory.Delete(root, true); } catch (IOException) { }
        }
    }

    [Test]
    public void ListBackups_SameLastWriteTimeUtc_OrdersNewerFilenameFirst()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-v2-tiebreak-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        Directory.CreateDirectory(Path.Combine(save, "backups"));
        File.WriteAllText(Path.Combine(save, "hnmo-state.json"), "{\"ok\":true}");

        try
        {
            var older = ControlOperations.CreateBackupZip(save, utcNow: new DateTimeOffset(2026, 12, 15, 9, 0, 0, TimeSpan.Zero));
            var newer = ControlOperations.CreateBackupZip(save, utcNow: new DateTimeOffset(2026, 12, 16, 9, 0, 0, TimeSpan.Zero));

            var sharedWriteUtc = new DateTime(2026, 12, 16, 9, 0, 0, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(Path.Combine(save, "backups", older.FileName), sharedWriteUtc);
            File.SetLastWriteTimeUtc(Path.Combine(save, "backups", newer.FileName), sharedWriteUtc);

            var listed = ControlOperations.ListBackups(save);
            Assert.That(listed.Select(b => b.FileName).ToArray(), Is.EqualTo(new[] { newer.FileName, older.FileName }));
        }
        finally
        {
            try { Directory.Delete(root, true); } catch (IOException) { }
        }
    }

    [Test]
    public async Task HostWindowThemeEndpoint_PersistsPresetAndRespectsCustomBrandAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-v2-theme-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        Directory.CreateDirectory(save);
        var settingsPath = Path.Combine(save, HostSettingsStore.FileName);
        HostSettingsStore.Save(settingsPath, new HostSettings());

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddHttpClient();
        await using var app = builder.Build();
        using var http = new HttpClient();
        var options = new LauncherOptions { HostSetupToken = Secret, SavePath = save, SettingsFilePath = settingsPath, DatabasePort = 1 };
        ControlEndpoints.Map(app, null, null, options, root, root, http, NullLogger.Instance);
        try
        {
            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var client = new HttpClient { BaseAddress = new Uri(address) };

            using (var forbidden = await client.PostAsJsonAsync("/api/control/host-window/theme", new { theme = "violet" }))
            {
                Assert.That(forbidden.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
            }

            client.DefaultRequestHeaders.Add(HostSetupSecret.HeaderName, Secret);
            using (var bad = await client.PostAsJsonAsync("/api/control/host-window/theme", new { theme = "magenta" }))
            {
                Assert.That(bad.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            }

            using (var ok = await client.PostAsJsonAsync("/api/control/host-window/theme", new { theme = "violet" }))
            {
                Assert.That(ok.StatusCode, Is.EqualTo(HttpStatusCode.OK));
                var json = await ok.Content.ReadFromJsonAsync<JsonElement>();
                Assert.Multiple(() =>
                {
                    Assert.That(json.GetProperty("ok").GetBoolean(), Is.True);
                    Assert.That(json.GetProperty("theme").GetString(), Is.EqualTo("violet"));
                    Assert.That(json.GetProperty("hasCustomBrand").GetBoolean(), Is.False);
                    Assert.That(json.GetProperty("accentColor").GetString(), Is.EqualTo("#c4b5fd"));
                });
            }

            var saved = HostSettingsStore.LoadOrCreateStrict(settingsPath);
            Assert.That(saved.WindowTheme, Is.EqualTo("violet"));

            var summary = await client.GetFromJsonAsync<JsonElement>("/api/control/host-window/summary");
            Assert.Multiple(() =>
            {
                Assert.That(summary.GetProperty("windowTheme").GetString(), Is.EqualTo("violet"));
                Assert.That(summary.GetProperty("hasCustomBrand").GetBoolean(), Is.False);
                Assert.That(summary.GetProperty("accentColor").GetString(), Is.EqualTo("#c4b5fd"));
            });
        }
        finally
        {
            await app.StopAsync();
            try { Directory.Delete(root, true); } catch (IOException) { }
        }
    }

    private sealed class StubLifetime : IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => CancellationToken.None;

        public CancellationToken ApplicationStopping => CancellationToken.None;

        public CancellationToken ApplicationStopped => CancellationToken.None;

        public void StopApplication()
        {
        }
    }

    private sealed class FailingRelayChannelFactory : IRelayChannelFactory
    {
        public Task<IRelayChannel> OpenAsync(string host, int port, bool encrypted, CancellationToken cancellationToken) =>
            Task.FromException<IRelayChannel>(new InvalidOperationException("stub relay offline"));
    }
}
