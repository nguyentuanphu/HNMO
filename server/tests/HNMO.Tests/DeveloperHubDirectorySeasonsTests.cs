// <copyright file="DeveloperHubDirectorySeasonsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;
using HNMO.Startup;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

/// <summary>
/// The server's entry in the public list: it names the seasons which are on, in every combination, with the host's name
/// and choice also when another season than 6.3 sends it.
/// </summary>
[TestFixture]
[NonParallelizable]
public class DeveloperHubDirectorySeasonsTests
{
    private const string PublicUrl = "https://play.example.com/";

    private readonly List<(HttpMethod Method, JsonObject Body)> _requests = [];
    private DirectoryInfo _dir = null!;
    private string? _previousHub;
    private string? _previousSettings;
    private string? _previousState;
    private string _previousMachine = string.Empty;

    private string StatePath => Path.Combine(this._dir.FullName, HnmoStateStore.StateFileName);

    /// <summary>Sets up an isolated folder of a host which is registered at the hub.</summary>
    [SetUp]
    public void SetUp()
    {
        this._requests.Clear();
        this._dir = Directory.CreateTempSubdirectory("hnmo-directory-");
        this._previousHub = Environment.GetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName);
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "https://hub.example");
        this._previousSettings = Environment.GetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName);
        Environment.SetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName, Path.Combine(this._dir.FullName, HostSettingsStore.FileName));
        this._previousState = DeveloperHub.StateFile;
        DeveloperHub.StateFile = Path.Combine(this._dir.FullName, "developer-hub.json");
        this._previousMachine = DeveloperHub.MachineId;
        DeveloperHub.MachineId = "machine-test-directory";
        DeveloperHub.ResetMemoryState();
        DeveloperHub.ChangeState(s => s.Request = new DeveloperHubRequest { Id = "2026-07-01-reqdir", Token = "test-token" });
    }

    /// <summary>Restores the environment and deletes the folder.</summary>
    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, this._previousHub);
        Environment.SetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName, this._previousSettings);
        DeveloperHub.StateFile = this._previousState;
        DeveloperHub.MachineId = this._previousMachine;
        DeveloperHub.ResetMemoryState();
        this._dir.Delete(recursive: true);
    }

    /// <summary>The entry names exactly the seasons which are on.</summary>
    /// <param name="six">Whether Season 6.3 is on.</param>
    /// <param name="nine">Whether Season 9 is on.</param>
    /// <param name="arena">Whether the Arena is on.</param>
    /// <param name="classic">Whether Classic is on.</param>
    /// <param name="expected">The expected seasons.</param>
    /// <returns>The test task.</returns>
    [TestCase(true, false, false, false, "s6")]
    [TestCase(false, true, false, false, "s9")]
    [TestCase(false, false, false, true, "classic")]
    [TestCase(true, true, false, false, "s6,s9")]
    [TestCase(true, false, false, true, "s6,classic")]
    [TestCase(false, true, false, true, "s9,classic")]
    [TestCase(true, true, false, true, "s6,s9,classic")]
    [TestCase(true, true, true, false, "s6,s9,arena")]
    [TestCase(true, false, true, true, "s6,arena,classic")]
    [TestCase(false, true, true, true, "s9,arena,classic")]
    [TestCase(false, false, true, true, "arena,classic")]
    [TestCase(true, true, true, true, "s6,s9,arena,classic")]
    [TestCase(true, false, true, false, "s6", Description = "The Arena needs Classic, or Season 6.3 and Season 9.")]
    public async Task EntryNamesTheSeasonsWhichAreOnAsync(bool six, bool nine, bool arena, bool classic, string expected)
    {
        this.SaveSettings(six, nine, arena, classic);
        this.SaveOptIn(true);

        var result = await this.SyncAsync().ConfigureAwait(false);

        Assert.That(result.Status, Is.EqualTo("ok"));
        Assert.That(this._requests, Has.Count.EqualTo(1));
        Assert.That(this._requests[0].Method, Is.EqualTo(HttpMethod.Post));
        Assert.That(Seasons(this._requests[0].Body), Is.EqualTo(expected.Split(',')));
    }

    /// <summary>A folder without host settings runs Season 6.3.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task WithoutHostSettingsSeasonSixIsNamedAsync()
    {
        this.SaveOptIn(true);
        var result = await this.SyncAsync().ConfigureAwait(false);

        // Without a public address in the settings, the tunnel of the phone settings is the address.
        Assert.That(result.Status, Is.EqualTo("ok"));
        Assert.That(Seasons(this._requests.Single().Body), Is.EqualTo(new[] { "s6" }));
    }

    /// <summary>With no season on, the entry isn't renewed; the host can still take it off the list.</summary>
    /// <param name="arena">Whether an old settings file still has the Arena on.</param>
    /// <returns>The test task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task WithoutASeasonTheEntryIsNotRenewedAsync(bool arena)
    {
        DeveloperHub.ChangeState(s => s.DirectoryListed = true);
        this.SaveSettings(false, false, arena, false);
        this.SaveOptIn(true);

        var result = await this.SyncAsync().ConfigureAwait(false);
        Assert.That(result.Status, Is.EqualTo("no-season"));
        Assert.That(this._requests, Is.Empty);

        this.SaveOptIn(false);
        result = await this.SyncAsync().ConfigureAwait(false);
        Assert.That(result.Status, Is.EqualTo("delisted"));
        Assert.That(this._requests.Single().Method, Is.EqualTo(HttpMethod.Delete));
    }

    /// <summary>
    /// With Season 6.3 off, the program of Season 9 sends the entry: with the host's name (its own database still has the
    /// default one), so that the short join code stays the same too, and the number of players.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task WithSeasonSixOffTheNameAndPlayersAreRightAsync()
    {
        this.SaveOptIn(true);
        this.SaveSettings(true, true, false, false, "Dragon Realm");
        await this.SyncAsync(databaseName: "Dragon Realm").ConfigureAwait(false);

        this.SaveSettings(false, true, false, false, "Dragon Realm");
        var player = await PlayerTestHelper.CreatePlayerAsync(GameContextTestHelper.CreateGameContext([])).ConfigureAwait(false);
        var before = LicensedPlayerLimit.TotalCount;
        Assert.That(LicensedPlayerLimit.TryAdmit(player, "directory-test"), Is.True);
        try
        {
            await this.SyncAsync(databaseName: null).ConfigureAwait(false);
        }
        finally
        {
            LicensedPlayerLimit.ReleaseSlot(player, "directory-test");
        }

        var (withSix, withoutSix) = (this._requests[0].Body, this._requests[1].Body);
        Assert.That(Seasons(withoutSix), Is.EqualTo(new[] { "s9" }));
        Assert.That(withoutSix["name"]?.GetValue<string>(), Is.EqualTo("Dragon Realm"));
        Assert.That(withoutSix["code"]?.GetValue<string>(), Is.EqualTo(withSix["code"]?.GetValue<string>()));
        Assert.That(withoutSix["onlinePlayers"]?.GetValue<int>(), Is.EqualTo(before + 1));
        Assert.That(withoutSix["maxPlayers"]?.GetValue<int>(), Is.EqualTo(withSix["maxPlayers"]?.GetValue<int>()));
    }

    /// <summary>A host whose name is only in the game's database keeps that name.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task WithoutASharedNameTheDatabaseNameIsSentAsync()
    {
        this.SaveOptIn(true);
        this.SaveSettings(true, false, false, false);
        await this.SyncAsync(databaseName: "Old Name").ConfigureAwait(false);
        Assert.That(this._requests.Single().Body["name"]?.GetValue<string>(), Is.EqualTo("Old Name"));
    }

    /// <summary>
    /// The host's choice is read from the folder's file as it is now: another realm's program can have written it after
    /// this program opened the file. (Run this fixture with HNMO_SEASON=s9 to see that it isn't Season 9's own file.)
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task ChoiceWrittenByAnotherProgramIsSeenAsync()
    {
        this.SaveSettings(false, true, false, false);
        HnmoStateStore.OpenShared(this.StatePath)!.WriteSection("test", "opened before", JsonSerializerOptions.Default);
        this.SaveOptIn(true);

        var result = await this.SyncAsync().ConfigureAwait(false);
        Assert.That(result.Status, Is.EqualTo("ok"));
        Assert.That(this._requests.Single().Body["connectUrl"]?.GetValue<string>(), Is.EqualTo(PublicUrl));
    }

    /// <summary>A file which can't be read at the moment doesn't take a listed server off the list.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task UnreadableChoiceDoesNotDelistAsync()
    {
        DeveloperHub.ChangeState(s => s.DirectoryListed = true);
        this.SaveSettings(true, false, false, false);
        await File.WriteAllTextAsync(this.StatePath, "{ half a fi").ConfigureAwait(false);

        var result = await this.SyncAsync().ConfigureAwait(false);
        Assert.That(result.Status, Is.EqualTo("settings-unreadable"));
        Assert.That(result.Listed, Is.True);
        Assert.That(this._requests, Is.Empty);
    }

    private static string[] Seasons(JsonObject body) => body["seasons"]!.AsArray().Select(s => s!.GetValue<string>()).ToArray();

    private static DeveloperHubWeeklyService CreateService(string? databaseName)
    {
        var configuration = new HNMO.Persistence.BasicModel.GameConfiguration();
        if (databaseName is not null)
        {
            configuration.PlugInConfigurations.Add(new HNMO.Persistence.BasicModel.PlugInConfiguration
            {
                TypeId = typeof(GameNamePlugIn).GUID,
                IsActive = true,
                CustomConfiguration = JsonSerializer.Serialize(new { Name = databaseName }),
            });
        }

        var context = new Mock<IGameServerContext>();
        context.SetupGet(c => c.Configuration).Returns(configuration);
        var server = new Mock<IManageableServer>();
        server.As<IGameServerContextProvider>().SetupGet(s => s.Context).Returns(context.Object);
        var servers = new Mock<IServerProvider>();
        servers.SetupGet(s => s.Servers).Returns([server.Object]);
        return new DeveloperHubWeeklyService(servers.Object, Mock.Of<IHostLicenseProvider>(), NullLogger<DeveloperHubWeeklyService>.Instance);
    }

    private void SaveSettings(bool six, bool nine, bool arena, bool classic, string brandName = "")
    {
        // Written as a file, because an old one can hold a combination which can't be saved any more.
        var settings = new JsonObject
        {
            ["SeasonSixEnabled"] = six,
            ["SeasonNineEnabled"] = nine,
            ["ArenaEnabled"] = arena,
            ["ClassicEnabled"] = classic,
            ["Brand"] = new JsonObject { ["Name"] = brandName },
        };
        File.WriteAllText(Path.Combine(this._dir.FullName, HostSettingsStore.FileName), settings.ToJsonString());
    }

    /// <summary>Writes the choice as another realm's program does: with its own store over the folder's file.</summary>
    private void SaveOptIn(bool optIn)
        => new HnmoStateStore(this.StatePath).WriteSection(
            "hostPhoneReach",
            new { TunnelUrl = PublicUrl, PublicDirectoryOptIn = optIn, PublicDirectoryLabel = string.Empty },
            JsonSerializerOptions.Default);

    private async Task<DeveloperHub.DirectorySyncResult> SyncAsync(string? databaseName = null)
    {
        using var client = new HttpClient(new StubHandler(this._requests));
        var gate = new Mock<IHubFeatureGate>();
        gate.Setup(g => g.IsFeatureAllowed(It.IsAny<string>())).Returns(true);
        return await CreateService(databaseName).SyncDirectoryAsync(gate.Object, client, this.StatePath).ConfigureAwait(false);
    }

    private sealed class StubHandler(List<(HttpMethod Method, JsonObject Body)> requests) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = await request.Content!.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            requests.Add((request.Method, JsonNode.Parse(body)!.AsObject()));
            var answer = request.Method == HttpMethod.Post ? """{"listed":true,"code":"test"}""" : """{"listed":false}""";
            return new(HttpStatusCode.OK) { Content = new StringContent(answer, Encoding.UTF8, "application/json") };
        }
    }
}
