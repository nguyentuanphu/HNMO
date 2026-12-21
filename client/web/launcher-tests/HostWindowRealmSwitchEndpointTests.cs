// <copyright file="HostWindowRealmSwitchEndpointTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HNMO.Interfaces;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>
/// Host window v3 (H7): <c>POST /api/control/host-window/realm-enabled</c> ("Starts with HNMO") goes through the same
/// realm rules as the admin panel's Seasons page, explains refusals in EN and VI, and writes only allowed changes.
/// </summary>
[TestFixture]
[NonParallelizable]
public class HostWindowRealmSwitchEndpointTests
{
    private static readonly string Secret = Convert.ToHexString(Enumerable.Repeat((byte)0xCD, 32).ToArray()).ToLowerInvariant();

    [Test]
    public async Task RealmSwitch_RequiresHostKey_AndRejectsUnknownRealmAsync()
    {
        await WithBridgeAsync(new HostSettings { SeasonSixEnabled = true, SeasonNineEnabled = false, ArenaEnabled = false, ClassicEnabled = false }, async (anon, host, settingsPath) =>
        {
            var forbidden = await anon.PostAsJsonAsync("/api/control/host-window/realm-enabled", new { season = "s9", enabled = true });
            Assert.That(forbidden.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

            var unknown = await host.PostAsJsonAsync("/api/control/host-window/realm-enabled", new { season = "mars", enabled = true });
            Assert.That(unknown.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(HostSettingsStore.TryLoad(settingsPath)!.SeasonNineEnabled, Is.False);
        });
    }

    [Test]
    public async Task RealmSwitch_RefusesWhatTheAdminPanelRefuses_WithEnAndViReasonsAsync()
    {
        await WithBridgeAsync(new HostSettings { SeasonSixEnabled = true, SeasonNineEnabled = false, ArenaEnabled = false, ClassicEnabled = false }, async (_, host, settingsPath) =>
        {
            // Arena without its base realms.
            var arena = await host.PostAsJsonAsync("/api/control/host-window/realm-enabled", new { season = "arena", enabled = true });
            Assert.That(arena.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            using (var doc = JsonDocument.Parse(await arena.Content.ReadAsStringAsync()))
            {
                Assert.That(doc.RootElement.GetProperty("ok").GetBoolean(), Is.False);
                Assert.That(doc.RootElement.GetProperty("messageKey").GetString(), Is.EqualTo("arenaRequiresBoth"));
                Assert.That(doc.RootElement.GetProperty("messageEn").GetString(), Does.Contain("Arena"));
                Assert.That(doc.RootElement.GetProperty("messageVi").GetString(), Does.Contain("Arena"));
            }

            // A second season while this folder is not linked to HNMO Hub.
            var s9 = await host.PostAsJsonAsync("/api/control/host-window/realm-enabled", new { season = "s9", enabled = true });
            Assert.That(s9.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            using (var doc = JsonDocument.Parse(await s9.Content.ReadAsStringAsync()))
            {
                Assert.That(doc.RootElement.GetProperty("messageKey").GetString(), Is.EqualTo(SeasonAdmissionRules.HubLinkRequiredErrorKey));
            }

            // The last playable season cannot be turned off.
            var s6 = await host.PostAsJsonAsync("/api/control/host-window/realm-enabled", new { season = "s6", enabled = false });
            Assert.That(s6.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            using (var doc = JsonDocument.Parse(await s6.Content.ReadAsStringAsync()))
            {
                Assert.That(doc.RootElement.GetProperty("messageKey").GetString(), Is.EqualTo("atLeastOneSeasonRequired"));
            }

            var saved = HostSettingsStore.TryLoad(settingsPath)!;
            Assert.That(saved.SeasonSixEnabled, Is.True);
            Assert.That(saved.SeasonNineEnabled, Is.False);
            Assert.That(saved.ArenaEnabled, Is.False);
        });
    }

    [Test]
    public async Task RealmSwitch_AllowedChange_IsSavedAndReturnsSwitchesWithReasonsAsync()
    {
        await WithBridgeAsync(new HostSettings { SeasonSixEnabled = true, SeasonNineEnabled = false, ArenaEnabled = false, ClassicEnabled = true }, async (_, host, settingsPath) =>
        {
            var off = await host.PostAsJsonAsync("/api/control/host-window/realm-enabled", new { season = "classic", enabled = false });
            var text = await off.Content.ReadAsStringAsync();
            Assert.That(off.StatusCode, Is.EqualTo(HttpStatusCode.OK), text);

            var saved = HostSettingsStore.TryLoad(settingsPath)!;
            Assert.That(saved.ClassicEnabled, Is.False);
            Assert.That(saved.SeasonSixEnabled, Is.True);

            using var doc = JsonDocument.Parse(text);
            var switches = doc.RootElement.GetProperty("realmSwitches").EnumerateArray().ToList();
            Assert.That(switches.Select(s => s.GetProperty("season").GetString()), Is.EquivalentTo(new[] { "s6", "s9", "classic", "arena" }));
            var s6 = switches.Single(s => s.GetProperty("season").GetString() == "s6");
            Assert.That(s6.GetProperty("enabled").GetBoolean(), Is.True);
            Assert.That(s6.GetProperty("canToggle").GetBoolean(), Is.False, "Last playable season cannot be switched off");
            Assert.That(s6.GetProperty("reasonEn").GetString(), Is.Not.Empty);
            Assert.That(s6.GetProperty("reasonVi").GetString(), Is.Not.Empty);
        });
    }

    private static async Task WithBridgeAsync(HostSettings initial, Func<HttpClient, HttpClient, string, Task> body)
    {
        var root = Path.Combine(Path.GetTempPath(), "hnmo-realm-switch-" + Guid.NewGuid().ToString("N"));
        var save = Path.Combine(root, "save");
        Directory.CreateDirectory(save);
        var settingsPath = Path.Combine(save, HostSettingsStore.FileName);
        HostSettingsStore.Save(settingsPath, initial);
        HostWindowSupport.ClearCache();

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddHttpClient();
        await using var app = builder.Build();
        using var http = new HttpClient();
        var options = new LauncherOptions { HostSetupToken = Secret, SavePath = save, SettingsFilePath = settingsPath };
        ControlEndpoints.Map(app, null, null, options, root, root, http, NullLogger.Instance);
        try
        {
            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var anon = new HttpClient { BaseAddress = new Uri(address) };
            using var host = new HttpClient { BaseAddress = new Uri(address) };
            host.DefaultRequestHeaders.Add(HostSetupSecret.HeaderName, Secret);
            await body(anon, host, settingsPath);
        }
        finally
        {
            await app.StopAsync();
            try
            {
                Directory.Delete(root, true);
            }
            catch (IOException)
            {
            }
        }
    }
}
