// <copyright file="RealmHostTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using System.IO;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;
using HNMO.Network;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.Initialization.Tables;
using HNMO.Persistence.Initialization.Tests;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

/// <summary>Starts whole realms, with their real ports.</summary>
[TestFixture]
[NonParallelizable]
internal class RealmHostTests
{
    private static readonly byte[] Hello = [0xC1, 0x04, 0x00, 0x01];

    private readonly TestExtensions _extensions = new(_ => new PlayableContent());

    [SetUp]
    public void SetUp()
    {
        this._extensions.Log.Clear();
        this._extensions.ShouldStartGameServers = true;
        this._extensions.Refusal = null;
        this._extensions.Admission = null;
        this._extensions.Connections.Clear();
        this._extensions.DatabasePortOffset = 0;
        this._extensions.PlayerLimit = null;
    }

    /// <summary>A realm in memory starts by itself, takes clients, and ends all its servers.</summary>
    /// <param name="season">The key of the realm.</param>
    /// <param name="kind">The realm.</param>
    /// <returns>The task.</returns>
    [TestCase("s6", RealmKind.SeasonSix)]
    [TestCase("s9", RealmKind.SeasonNine)]
    [TestCase("arena", RealmKind.Arena)]
    [TestCase("classic", RealmKind.Classic)]
    public async Task DemoAsync(string season, RealmKind kind)
    {
        await using var realm = await RunningRealm.StartAsync(season, this._extensions, RunningRealm.FindPortOffset(), args: "-demo").ConfigureAwait(false);
        var servers = realm.Services.GetRequiredService<IServerProvider>().Servers.ToList();
        Assert.That(servers.Select(x => x.ServerState), Is.All.EqualTo(ServerState.Started), string.Join(Environment.NewLine, this._extensions.Problems));
        Assert.That(servers.CountBy(x => x.Type).ToDictionary(), Is.EquivalentTo(new Dictionary<ServerType, int> { [ServerType.ConnectServer] = 2, [ServerType.ChatServer] = 1, [ServerType.GameServer] = 3 }));
        Assert.That(await realm.ConnectAsync(44405, 4).ConfigureAwait(false), Is.EqualTo(Hello));
        Assert.That(await realm.ConnectAsync(44406, 4).ConfigureAwait(false), Is.EqualTo(Hello));
        var welcomes = new[] { await realm.ConnectAsync(45901, 12).ConfigureAwait(false), await realm.ConnectAsync(45902, 12).ConfigureAwait(false) };
        Assert.That(welcomes.Select(x => Convert.ToHexString(x.AsSpan(0, 5))), Is.All.EqualTo("C10CF10001"));
        Assert.That(welcomes.Select(x => System.Text.Encoding.ASCII.GetString(x, 7, 5)), Is.EquivalentTo(new[] { kind == RealmKind.Classic ? "09704" : "10404", "20404" }), "Each client gets to know its version.");
        Assert.That(servers.OfType<HNMO.ConnectServer.ConnectServer>().Select(x => x.GameServerEntries.Count), Is.All.EqualTo(3));
        Assert.That(servers.OfType<HNMO.ConnectServer.ConnectServer>().Select(x => x.EffectiveMaximumConnectionsProvider), Is.All.Null, "There is no licence with a limit.");
        Assert.That(realm.Services.GetRequiredService<RealmProfile>().Kind, Is.EqualTo(kind));

        Assert.That(await realm.EndAsync().ConfigureAwait(false), Is.Zero);
        Assert.That(servers.Select(x => x.ServerState), Is.All.EqualTo(ServerState.Stopped));
        Assert.ThrowsAsync<SocketException>(() => realm.ConnectAsync(44405, 1));
        Assert.That(this._extensions.Problems.Where(x => !x.Contains("new characters don't get it", StringComparison.Ordinal) && !x.Contains("has nothing in", StringComparison.Ordinal)), Is.Empty, "The small game has few items and skills.");
    }

    /// <summary>The real game of each realm starts, too. Its tables aren't in this repository.</summary>
    /// <param name="season">The key of the realm.</param>
    /// <returns>The task.</returns>
    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    public async Task RealGameAsync(string season)
    {
        if (Environment.GetEnvironmentVariable("HNMO_GAME_DATA") is not { Length: > 0 } folder)
        {
            Assert.Ignore("HNMO_GAME_DATA isn't set.");
            return;
        }

        var extensions = new TestExtensions(x => new TableGameContent(name => Path.Combine(folder, x, name) is var path && File.Exists(path) ? File.ReadAllBytes(path) : null, _ => TestContent.Serial));
        await using var realm = await RunningRealm.StartAsync(season, extensions, RunningRealm.FindPortOffset(), args: "-demo").ConfigureAwait(false);
        Assert.That(realm.Services.GetRequiredService<IServerProvider>().Servers.Select(x => x.ServerState), Is.All.EqualTo(ServerState.Started), string.Join(Environment.NewLine, extensions.Problems));
        Assert.That(await realm.EndAsync().ConfigureAwait(false), Is.Zero);
        Assert.That(extensions.Problems, Has.One.Contains("stored plug-ins aren't in this program: 271 updates"), "The rows also have plug-ins which aren't in Core.");
        JourneySteps.CheckProblems(extensions);
    }

    /// <summary>The first start makes the database, and the second one uses it: same ports, and changes reach the servers.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DatabaseAsync()
    {
        await using var database = await TestRealmDatabase.CreateAsync("s9").ConfigureAwait(false);
        var offset = RunningRealm.FindPortOffset();
        this._extensions.DatabasePortOffset = offset;
        for (var start = 1; start <= 2; start++)
        {
            await using var realm = await RunningRealm.StartAsync("s9", this._extensions, offset, database.ConnectionSettings, args: "-autostart").ConfigureAwait(false);
            Assert.That(realm.Services.GetRequiredService<IServerProvider>().Servers.Select(x => x.ServerState), Is.All.EqualTo(ServerState.Started), $"Start {start}: {string.Join(Environment.NewLine, this._extensions.Problems)}");
            Assert.That(await realm.ConnectAsync(44406, 4).ConfigureAwait(false), Is.EqualTo(Hello));
            await CheckChangeAsync(realm.Services, $"Start {start}").ConfigureAwait(false);
            await StoreResolverAsync(realm.Services).ConfigureAwait(false);
            Assert.That(await GetAddressAsync(realm).ConfigureAwait(false), Is.EqualTo("127.0.0.1"), "The argument wins.");
            Assert.That(await realm.EndAsync().ConfigureAwait(false), Is.Zero);
        }

        Assert.That(this._extensions.Problems.Count(x => x.Contains("HNMO_PORT_OFFSET is ignored", StringComparison.Ordinal)), Is.EqualTo(2), "Once for each start.");
        Assert.That(this._extensions.Log.Count(x => x.RenderMessage(null).Contains("first data", StringComparison.Ordinal)), Is.EqualTo(1));

        Assert.That(this._extensions.Connections, Has.Count.EqualTo(2).And.All.Contains("The realm \"s9\" starts."), "Once for each start.");
        Assert.That(this._extensions.Connections[0], Does.Not.Contain("first data"), "It comes before the database.");

        this._extensions.ShouldStartGameServers = false;
        foreach (var (type, expected) in new[] { ("Auto", "127.0.0.7"), ("Custom", "127.0.0.8") })
        {
            var folder = Directory.CreateTempSubdirectory("hnmo").FullName;
            await File.WriteAllTextAsync(Path.Combine(folder, "appsettings.json"), $$$"""{"IpResolver":{"Type":"{{{type}}}","CustomIp":"127.0.0.8"}}""").ConfigureAwait(false);
            await using (var realm = await RunningRealm.StartAsync("s9", this._extensions, offset, database.ConnectionSettings, settingsFolder: folder, resolver: string.Empty).ConfigureAwait(false))
            {
                Assert.That(await GetAddressAsync(realm).ConfigureAwait(false), Is.EqualTo(expected), $"The settings have {type}.");
            }

            Directory.Delete(folder, true);
        }
    }

    /// <summary>The file with the settings of the environment is used, too. A wrong value ends the start.</summary>
    /// <param name="environment">The value of the variable.</param>
    /// <param name="file">The file which has the wrong value.</param>
    /// <returns>The task.</returns>
    [TestCase(null, "appsettings.Production.json")]
    [TestCase("", "appsettings.Production.json")]
    [TestCase("T", "appsettings.T.json")]
    [TestCase("Test", "appsettings.Test.json")]
    public async Task SettingsOfTheEnvironmentAsync(string? environment, string file)
    {
        var folder = Directory.CreateTempSubdirectory("hnmo").FullName;
        await File.WriteAllTextAsync(Path.Combine(folder, file), """{"IpResolver":{"Type":"Nowhere"}}""").ConfigureAwait(false);
        Assert.That(await new RealmHost(this._extensions) { GetVariable = x => x == "ASPNETCORE_ENVIRONMENT" ? environment : null, SettingsFolder = folder }.RunAsync(["-demo"]).ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(this._extensions.Problems, Has.One.Contains("Nowhere"));
        Directory.Delete(folder, true);
    }

    /// <summary>An empty type counts as none, so that the stored one is used. Any other unknown text is an error.</summary>
    /// <param name="type">The type.</param>
    /// <param name="expected">The code at the end.</param>
    /// <returns>The task.</returns>
    [TestCase("x", 1)]
    [TestCase("", 0)]
    public async Task TypeOfTheResolverAsync(string type, int expected)
    {
        var folder = Directory.CreateTempSubdirectory("hnmo").FullName;
        await File.WriteAllTextAsync(Path.Combine(folder, "appsettings.json"), $$"""{ "IpResolver": { "Type": "{{type}}" } }""").ConfigureAwait(false);
        using var end = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var host = new RealmHost(this._extensions) { GetVariable = _ => null, SettingsFolder = folder };
        Assert.That(await host.RunAsync(["-demo"], end.Token).ConfigureAwait(false), Is.EqualTo(expected));
        Assert.That(this._extensions.Problems.Count(x => x.Contains("IpResolver", StringComparison.Ordinal)), Is.EqualTo(expected));
        Directory.Delete(folder, true);
    }

    /// <summary>In the background, the realm only has its connect servers.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BackgroundAsync()
    {
        this._extensions.ShouldStartGameServers = false;
        this._extensions.PlayerLimit = 1;
        await using var realm = await RunningRealm.StartAsync("s6", this._extensions, RunningRealm.FindPortOffset(), args: "-demo").ConfigureAwait(false);
        Assert.That(
            realm.Services.GetRequiredService<IServerProvider>().Servers.Where(x => x.ServerState == ServerState.Started).Select(x => x.Type),
            Is.EqualTo(new[] { ServerType.ConnectServer, ServerType.ConnectServer }));
        var connectServers = realm.Services.GetRequiredService<IServerProvider>().Servers.OfType<HNMO.ConnectServer.ConnectServer>().ToList();
        Assert.That(connectServers.Select(x => x.EffectiveMaximumConnectionsProvider?.Invoke()), Is.EqualTo(new int?[] { 1, 1 }));
        this._extensions.PlayerLimit = null;
    }

    [TestCase("shutdown")]
    [TestCase("help\n  EXIT ")]
    public async Task CommandEndsTheRealmAsync(string input)
    {
        using var reader = new StringReader(input);
        await using var realm = await RunningRealm.StartAsync("s6", this._extensions, RunningRealm.FindPortOffset(), input: reader, args: "-demo").ConfigureAwait(false);
        Assert.That(await realm.Completion.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(false), Is.Zero);
    }

    [Test]
    public async Task EndOfTheInputEndsNothingAsync()
    {
        var ends = 0;
        using var reader = new StringReader("help\nshut down");
        await HostConsole.RunAsync(reader, () => ends++, CancellationToken.None).ConfigureAwait(false);
        Assert.That(ends, Is.Zero);
    }

    [Test]
    public async Task UnknownRealmAsync()
    {
        using var error = new StringWriter();
        Assert.That(await new RealmHost(this._extensions) { Error = error, GetVariable = _ => "s7" }.RunAsync(["-demo"]).ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(error.ToString(), Does.Contain("s7").And.Not.Contain("   at "), "Who runs the server can't do anything with the places in the code.");
        Assert.That(this._extensions.Log, Is.Empty);
    }

    /// <summary>A start which HNMO refuses ends with the reason, without details of the code.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RefusedRealmAsync()
    {
        this._extensions.Refusal = "Not today.";
        Assert.That(await this.RunAsync().ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(this._extensions.Problems, Is.EqualTo(new[] { "The realm has to end: \"Not today.\"" }));
    }

    /// <summary>A realm which isn't admitted ends with its exclusion reason. The first one runs without its game servers.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AdmissionAsync()
    {
        this._extensions.Admission = new(new(false, true, false, true), false, false);
        Assert.That(await new RealmHost(this._extensions) { GetVariable = x => x == "HNMO_SEASON" ? "classic" : null, SettingsFolder = TestContext.CurrentContext.WorkDirectory }.RunAsync(["-demo"]).ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(this._extensions.Problems.Single(), Does.Contain("The realm classic isn't admitted.").And.Contain("Season 6.3, Season 9, Classic"));
        Assert.That(this._extensions.GetServerSettings(new("s9")), Is.EqualTo(new RealmServerSettings(new RealmProfile("s9").PortOffset)));
        Assert.That(this._extensions.GetServerSettings(new("s6")).ShouldStartGameServers, Is.False);
        this._extensions.Admission = new(new(false, true, false, true), true, false);
        Assert.That(this._extensions.GetServerSettings(new("classic")), Is.EqualTo(new RealmServerSettings(new RealmProfile("classic").PortOffset)));
        this._extensions.Admission = new(new(true, false, false, false), false, false);
        Assert.That(this._extensions.GetServerSettings(new("s6")).ShouldStartGameServers, Is.True);
    }

    /// <summary>The list of the test accounts is in the save folder, and all game servers use it. That folder is beside the one of the program, if the settings name no other.</summary>
    /// <param name="hasSetting">Whether the settings name it.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task TestAccountsAsync(bool hasSetting)
    {
        var folder = Directory.CreateTempSubdirectory("hnmo").FullName;
        var saveFolder = hasSetting ? folder : Path.Combine(AppContext.BaseDirectory, "..", "save");
        Directory.CreateDirectory(saveFolder);
        File.Delete(Path.Combine(saveFolder, TestAccountList.FileName));
        await File.WriteAllTextAsync(Path.Combine(folder, "appsettings.json"), hasSetting ? JsonSerializer.Serialize(new { SaveFolder = folder }) : "{}").ConfigureAwait(false);
        await using (var realm = await RunningRealm.StartAsync("s6", this._extensions, RunningRealm.FindPortOffset(), settingsFolder: folder, args: "-demo").ConfigureAwait(false))
        {
            var rules = realm.Services.GetRequiredService<IDictionary<int, IGameServer>>().Values.OfType<HNMO.GameServer.GameServer>().Select(x => x.Context.Restrictions).ToList();
            Assert.That(rules, Is.Not.Empty.And.All.SameAs(realm.Services.GetRequiredService<IPlayerRestrictions>()));
            var account = new HNMO.Persistence.BasicModel.Account { LoginName = "test0" };
            Assert.That(rules[0].IsTestAccount(account), Is.False);
            await File.WriteAllTextAsync(Path.Combine(saveFolder, TestAccountList.FileName), """["test0"]""").ConfigureAwait(false);
            Assert.That(rules[0].IsTestAccount(account), Is.True);
        }

        File.Delete(Path.Combine(saveFolder, TestAccountList.FileName));
        Directory.Delete(folder, true);
    }

    /// <summary>What goes wrong before there's a log is written to the console, with all its details.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task UnreadableSettingsAsync()
    {
        var folder = Directory.CreateTempSubdirectory("hnmo").FullName;
        await File.WriteAllTextAsync(Path.Combine(folder, "appsettings.json"), "{ no settings").ConfigureAwait(false);
        using var error = new StringWriter();
        Assert.That(await new RealmHost(this._extensions) { Error = error, GetVariable = _ => null, SettingsFolder = folder }.RunAsync(["-demo"]).ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(error.ToString(), Does.Contain("appsettings.json").And.Contain("   at "));
        Assert.That(this._extensions.Log, Is.Empty);
        Directory.Delete(folder, true);
    }

    [Test]
    public async Task MissingKeysAsync()
    {
        ProtocolKeyStore.Reset();
        try
        {
            Assert.That(await this.RunAsync().ConfigureAwait(false), Is.EqualTo(1));
            Assert.That(this._extensions.Problems.Single(), Does.Contain("keys of the protocol"));
        }
        finally
        {
            ProtocolKeysSetUp.Configure();
        }
    }

    private static async Task StoreResolverAsync(IServiceProvider services)
    {
        using var context = services.GetRequiredService<IPersistenceContextProvider>().CreateNewContext();
        var stored = (await context.GetAsync<HNMO.DataModel.Configuration.SystemConfiguration>().ConfigureAwait(false)).Single();
        (stored.IpResolver, stored.IpResolverParameter) = (IpResolverType.Custom, "127.0.0.7");
        await context.SaveChangesAsync().ConfigureAwait(false);
    }

    private static async Task<string> GetAddressAsync(RunningRealm realm) => (await realm.Services.GetRequiredService<IIpAddressResolver>().ResolveIPv4Async().ConfigureAwait(false)).ToString();

    private static async Task CheckChangeAsync(IServiceProvider services, string name)
    {
        var plugIns = services.GetRequiredService<PlugInManager>();
        using var context = services.GetRequiredService<IPersistenceContextProvider>().CreateNewContext();
        var configuration = (await context.GetAsync<PlugInConfiguration>().ConfigureAwait(false)).Single(x => x.TypeId == typeof(WeatherUpdatePlugIn).GUID);
        Assert.That(plugIns.IsPlugInActive(configuration.TypeId), Is.EqualTo(configuration.IsActive), name);
        configuration.IsActive = !configuration.IsActive;
        Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.True);
        Assert.That(plugIns.IsPlugInActive(configuration.TypeId), Is.EqualTo(configuration.IsActive), $"{name}, after the change");
    }

    private Task<int> RunAsync() => new RealmHost(this._extensions) { GetVariable = _ => null, SettingsFolder = TestContext.CurrentContext.WorkDirectory }.RunAsync(["-demo"]);
}
