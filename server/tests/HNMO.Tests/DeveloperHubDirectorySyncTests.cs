// <copyright file="DeveloperHubDirectorySyncTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Security.Core;
using HNMO.Startup;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

/// <summary>
/// Tests for <see cref="DeveloperHubWeeklyService.SyncDirectoryAsync"/> and <see cref="DeveloperHub.ReadDirectoryOptIn"/>
/// covering per-season reporting (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>), all-seasons-off no-renew,
/// shared <c>hnmo-state.json</c> opt-in, and server name/player count when Season 6.3 is disabled.
/// </summary>
[TestFixture]
[NonParallelizable]
public class DeveloperHubDirectorySyncTests
{
    private DirectoryInfo _dir = null!;
    private string? _previousHub;
    private string? _previousSettings;
    private string? _previousState;
    private string _previousMachine = string.Empty;
    private string _previousFolder = string.Empty;

    /// <summary>Sets up an isolated temp directory, host settings path, and developer-hub state.</summary>
    [SetUp]
    public void SetUp()
    {
        this._dir = Directory.CreateTempSubdirectory("hnmo-dirsync-");
        this._previousHub = Environment.GetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName);
        this._previousSettings = Environment.GetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName);
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "https://hub.example");

        this._previousState = DeveloperHub.StateFile;
        DeveloperHub.StateFile = Path.Combine(this._dir.FullName, "developer-hub.json");
        this._previousMachine = DeveloperHub.MachineId;
        DeveloperHub.MachineId = "machine-dirsync-test";
        this._previousFolder = DeveloperHub.FolderCode;
        DeveloperHub.FolderCode = "folder-dirsync-test";
        DeveloperHub.ResetMemoryState();
        DeveloperHub.ChangeState(s => s.Request = new DeveloperHubRequest { Id = "req-1", Token = "tok-1", SentUtc = DateTime.UtcNow, Status = "open" });

        LicensedPlayerLimit.Reset();
        LicensedPlayerLimit.ResetVerification();
    }

    /// <summary>Restores environment, player limits, and cleans up temporary directory.</summary>
    [TearDown]
    public void TearDown()
    {
        LicensedPlayerLimit.Reset();
        LicensedPlayerLimit.ResetVerification();
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, this._previousHub);
        Environment.SetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName, this._previousSettings);
        DeveloperHub.StateFile = this._previousState;
        DeveloperHub.MachineId = this._previousMachine;
        DeveloperHub.FolderCode = this._previousFolder;
        DeveloperHub.ResetMemoryState();
        if (this._dir.Exists)
        {
            this._dir.Delete(recursive: true);
        }
    }

    /// <summary>
    /// Verifies <see cref="DeveloperHubWeeklyService.SyncDirectoryAsync"/> reports only the enabled seasons
    /// for <c>S6.3</c>, <c>S9</c>, <c>Arena</c>, and <c>Classic</c>.
    /// </summary>
    /// <param name="s6">Whether Season 6.3 is enabled.</param>
    /// <param name="s9">Whether Season 9 is enabled.</param>
    /// <param name="arena">Whether Arena is enabled.</param>
    /// <param name="classic">Whether Classic 0.97d is enabled.</param>
    /// <param name="expectedSeasons">Expected season keys sent to the Hub directory.</param>
    /// <returns>Async task.</returns>
    [TestCase(true, false, false, false, new[] { "s6" })]
    [TestCase(false, true, false, false, new[] { "s9" })]
    [TestCase(true, true, true, false, new[] { "s6", "s9", "arena" })]
    [TestCase(false, false, true, true, new[] { "arena", "classic" })]
    [TestCase(false, false, false, true, new[] { "classic" })]
    [TestCase(true, true, true, true, new[] { "s6", "s9", "arena", "classic" })]
    [TestCase(false, true, true, true, new[] { "s9", "arena", "classic" })]
    public async Task SyncDirectoryAsync_ReportsOnlyEnabledSeasonsAsync(
        bool s6,
        bool s9,
        bool arena,
        bool classic,
        string[] expectedSeasons)
    {
        var settingsPath = this.WriteSettings(new HostSettings
        {
            SeasonSixEnabled = s6,
            SeasonNineEnabled = s9,
            ArenaEnabled = arena,
            ClassicEnabled = classic,
            PublicAddress = "play.example.com",
            Brand = new HostBrandSettings { Name = "Test Realm" },
        });
        Environment.SetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName, settingsPath);

        var statePath = this.WriteSharedOptIn(optIn: true, "https://tunnel.example.com/", "my-realm");
        var payloads = new List<JsonObject>();
        using var client = CreateDirectoryClient(payloads);

        var service = CreateService();
        var gate = new HubFeatureGate(_ => AllowAllFree(), () => null, () => [], false);
        var result = await service.SyncDirectoryAsync(gate, client, statePath).ConfigureAwait(false);

        Assert.That(result.Ok, Is.True);
        Assert.That(result.Listed, Is.True);
        Assert.That(payloads, Has.Count.EqualTo(1));
        var sentSeasons = payloads[0]["seasons"]!.AsArray().Select(n => n!.GetValue<string>()).ToArray();
        Assert.That(sentSeasons, Is.EqualTo(expectedSeasons));
    }

    /// <summary>
    /// Verifies <see cref="DeveloperHubWeeklyService.SyncDirectoryAsync"/> does not renew the directory entry
    /// when all seasons are disabled.
    /// </summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task SyncDirectoryAsync_AllSeasonsOff_DoesNotRenewEntryAsync()
    {
        var settingsPath = this.WriteSettings(new HostSettings
        {
            SeasonSixEnabled = false,
            SeasonNineEnabled = false,
            ArenaEnabled = false,
            ClassicEnabled = false,
            PublicAddress = "play.example.com",
            Brand = new HostBrandSettings { Name = "Paused Realm" },
        });
        Environment.SetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName, settingsPath);

        DeveloperHub.ChangeState(s => s.DirectoryListed = true);
        var statePath = this.WriteSharedOptIn(optIn: true, "https://tunnel.example.com/", "paused");
        var payloads = new List<JsonObject>();
        using var client = CreateDirectoryClient(payloads);

        var service = CreateService();
        var gate = new HubFeatureGate(_ => AllowAllFree(), () => null, () => [], false);
        var result = await service.SyncDirectoryAsync(gate, client, statePath).ConfigureAwait(false);

        Assert.That(result.Ok, Is.False);
        Assert.That(result.Status, Is.EqualTo("no-seasons"));
        Assert.That(payloads, Is.Empty);
    }

    /// <summary>
    /// Verifies that when Season 6.3 is off and Season 9 / Classic are on, <see cref="DeveloperHub.ReadDirectoryOptIn"/>
    /// reads the shared folder state file, and <see cref="DeveloperHubWeeklyService.SyncDirectoryAsync"/> sends the
    /// configured brand name, active seasons (without <c>s6</c>), and current online player count.
    /// </summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task SyncDirectoryAsync_SeasonSixOffWithSeasonNineAndClassic_KeepsOptInNameAndPlayerCountAsync()
    {
        var settingsPath = this.WriteSettings(new HostSettings
        {
            SeasonSixEnabled = false,
            SeasonNineEnabled = true,
            ArenaEnabled = false,
            ClassicEnabled = true,
            PublicAddress = "play.example.com",
            Brand = new HostBrandSettings { Name = "Classic & S9 MU" },
        });
        Environment.SetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName, settingsPath);

        var statePath = this.WriteSharedOptIn(optIn: true, "https://tunnel.example.com/", "classic-s9");
        // Ensure realm-specific subfolder files do not override the shared folder opt-in.
        HnmoStateStore.OpenForRealm(statePath, HnmoSeasonInstance.SeasonNine)!.WriteSection(
            "hostPhoneReach",
            new { PublicDirectoryOptIn = false, TunnelUrl = string.Empty, PublicDirectoryLabel = string.Empty },
            JsonSerializerOptions.Default);
        HnmoStateStore.OpenForRealm(statePath, HnmoSeasonInstance.Classic)!.WriteSection(
            "hostPhoneReach",
            new { PublicDirectoryOptIn = false, TunnelUrl = string.Empty, PublicDirectoryLabel = string.Empty },
            JsonSerializerOptions.Default);

        var parsed = DeveloperHub.ReadDirectoryOptIn(statePath);
        Assert.That(parsed.OptIn, Is.True);

        LicensedPlayerLimit.Maximum = 25;
        Assert.That(LicensedPlayerLimit.TryAdmit(null, "acc_one"), Is.True);
        Assert.That(LicensedPlayerLimit.TryAdmit(null, "acc_two"), Is.True);

        var payloads = new List<JsonObject>();
        using var client = CreateDirectoryClient(payloads);

        var service = CreateService();
        var gate = new HubFeatureGate(_ => AllowAllFree(), () => null, () => [], false);
        var result = await service.SyncDirectoryAsync(gate, client, statePath).ConfigureAwait(false);

        Assert.That(result.Ok, Is.True);
        Assert.That(result.Listed, Is.True);
        Assert.That(payloads, Has.Count.EqualTo(1));
        var payload = payloads[0];
        Assert.That(payload["name"]!.GetValue<string>(), Is.EqualTo("Classic & S9 MU"));
        Assert.That(payload["onlinePlayers"]!.GetValue<int>(), Is.EqualTo(2));
        Assert.That(payload["maxPlayers"]!.GetValue<int>(), Is.EqualTo(LicensedPlayerLimit.Maximum));
        var sentSeasons = payload["seasons"]!.AsArray().Select(n => n!.GetValue<string>()).ToArray();
        Assert.That(sentSeasons, Is.EqualTo(new[] { "s9", "classic" }));
    }

    private static EffectiveFeaturePolicyState AllowAllFree() => new(
        FeaturePolicyStatus.Missing,
        IsVerified: false,
        EnforceFeatureGates: false,
        GlobalDisable: [],
        EnabledFeatures: [],
        DisabledFeatures: [],
        Revision: 0,
        IssuedAt: null,
        ExpiresAt: null,
        Message: string.Empty);

    private static DeveloperHubWeeklyService CreateService()
    {
        var servers = new Mock<IServerProvider>();
        servers.SetupGet(s => s.Servers).Returns([]);
        var licences = new Mock<IHostLicenseProvider>();
        return new DeveloperHubWeeklyService(servers.Object, licences.Object, NullLogger<DeveloperHubWeeklyService>.Instance);
    }

    private static HttpClient CreateDirectoryClient(List<JsonObject> capturedPayloads)
    {
        var handler = new StubHandler(req =>
        {
            if (req.Method == HttpMethod.Post && req.RequestUri!.AbsolutePath.EndsWith("/api/directory", StringComparison.Ordinal))
            {
                var body = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                capturedPayloads.Add(JsonNode.Parse(body)!.AsObject());
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"listed\":true,\"code\":\"test-realm\",\"shortUrl\":\"https://hnmo.au/j/test-realm\"}", Encoding.UTF8, "application/json"),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound)
            {
                Content = new StringContent("{}", Encoding.UTF8, "application/json"),
            };
        });
        return new HttpClient(handler);
    }

    private string WriteSettings(HostSettings settings)
    {
        var path = Path.Combine(this._dir.FullName, HostSettingsStore.FileName);
        HostSettingsStore.Save(path, settings);
        return path;
    }

    private string WriteSharedOptIn(bool optIn, string tunnelUrl, string label)
    {
        var saveDir = Path.Combine(this._dir.FullName, "save");
        Directory.CreateDirectory(saveDir);
        var statePath = Path.Combine(saveDir, HnmoStateStore.StateFileName);
        HnmoStateStore.OpenShared(statePath)!.WriteSection(
            "hostPhoneReach",
            new { PublicDirectoryOptIn = optIn, TunnelUrl = tunnelUrl, PublicDirectoryLabel = label },
            JsonSerializerOptions.Default);
        return statePath;
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }
}
