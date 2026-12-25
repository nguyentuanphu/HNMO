// <copyright file="RealmHostTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using System.IO;
using System.Net.Sockets;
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
        this._extensions.DatabasePortOffset = 0;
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
        Assert.That(realm.Services.GetRequiredService<RealmProfile>().Kind, Is.EqualTo(kind));

        Assert.That(await realm.EndAsync().ConfigureAwait(false), Is.Zero);
        Assert.That(servers.Select(x => x.ServerState), Is.All.EqualTo(ServerState.Stopped));
        Assert.ThrowsAsync<SocketException>(() => realm.ConnectAsync(44405, 1));
        Assert.That(this._extensions.Problems.Where(x => !x.Contains("new characters don't get it", StringComparison.Ordinal)), Is.Empty, "The small game has few items and skills.");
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
        Assert.That(extensions.Problems.Where(x => !x.StartsWith("Unknown plug-in identifier", StringComparison.Ordinal)), Is.Empty, "The rows also have plug-ins which aren't in Core.");
    }

    /// <summary>The first start makes the database, and the second one uses it: same ports, and changes reach the servers.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DatabaseAsync()
    {
        if (Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES") is not { Length: > 0 } server)
        {
            Assert.Ignore("HNMO_TEST_POSTGRES isn't set.");
            return;
        }

        var suffix = Guid.NewGuid().ToString("N");
        var owner = new NpgsqlConnectionStringBuilder(server) { Database = $"hnmo_test_{suffix}", Pooling = false };
        var file = Path.Combine(TestContext.CurrentContext.WorkDirectory, $"{suffix}.xml");
        await File.WriteAllTextAsync(file, CreateConnectionSettings(owner, suffix)).ConfigureAwait(false);
        var offset = RunningRealm.FindPortOffset();
        this._extensions.DatabasePortOffset = offset;
        try
        {
            for (var start = 1; start <= 2; start++)
            {
                await using var realm = await RunningRealm.StartAsync("s9", this._extensions, offset, file, args: "-autostart").ConfigureAwait(false);
                Assert.That(realm.Services.GetRequiredService<IServerProvider>().Servers.Select(x => x.ServerState), Is.All.EqualTo(ServerState.Started), $"Start {start}: {string.Join(Environment.NewLine, this._extensions.Problems)}");
                Assert.That(await realm.ConnectAsync(44406, 4).ConfigureAwait(false), Is.EqualTo(Hello));
                await CheckChangeAsync(realm.Services, $"Start {start}").ConfigureAwait(false);
                Assert.That(await realm.EndAsync().ConfigureAwait(false), Is.Zero);
            }

            Assert.That(this._extensions.Problems.Count(x => x.Contains("HNMO_PORT_OFFSET is ignored", StringComparison.Ordinal)), Is.EqualTo(2), "Once for each start.");
            Assert.That(this._extensions.Log.Count(x => x.RenderMessage(null).Contains("first data", StringComparison.Ordinal)), Is.EqualTo(1));
        }
        finally
        {
            File.Delete(file);
            foreach (var name in new[] { $"{owner.Database}_s9", owner.Database })
            {
                owner.Database = name;
                await PostgresBootstrap.DeleteDatabaseAsync(owner.ConnectionString, CancellationToken.None).ConfigureAwait(false);
            }

            await using var connection = new NpgsqlConnection(server);
            await connection.OpenAsync().ConfigureAwait(false);
            foreach (var role in new[] { "account", "config", "guild", "friend" })
            {
#pragma warning disable CA2100 // The name comes from the test.
                await using var command = new NpgsqlCommand($"DROP ROLE IF EXISTS {role}_{suffix}", connection);
#pragma warning restore CA2100
                await command.ExecuteNonQueryAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>In the background, the realm only has its connect servers.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BackgroundAsync()
    {
        this._extensions.ShouldStartGameServers = false;
        await using var realm = await RunningRealm.StartAsync("s6", this._extensions, RunningRealm.FindPortOffset(), args: "-demo").ConfigureAwait(false);
        Assert.That(
            realm.Services.GetRequiredService<IServerProvider>().Servers.Where(x => x.ServerState == ServerState.Started).Select(x => x.Type),
            Is.EqualTo(new[] { ServerType.ConnectServer, ServerType.ConnectServer }));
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
        Assert.That(error.ToString(), Does.Contain("s7"));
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

    private static string CreateConnectionSettings(NpgsqlConnectionStringBuilder owner, string suffix)
    {
        var connections = new[]
        {
            ("EntityDataContext", null), ("AdminAuth.AdminPanelContext", null), ("TypedContext", null), ("ConfigurationContext", "config"),
            ("AccountContext", "account"), ("TradeContext", "account"), ("GuildContext", "guild"), ("FriendContext", "friend"),
        }.Select(x =>
        {
            var login = x.Item2 is null ? owner : new NpgsqlConnectionStringBuilder(owner.ConnectionString) { Username = $"{x.Item2}_{suffix}", Password = suffix };
            return $"<ConnectionSetting><ContextTypeName>HNMO.Persistence.EntityFramework.{x.Item1}</ContextTypeName><ConnectionString>{System.Security.SecurityElement.Escape(login.ConnectionString)}</ConnectionString><DatabaseEngine>Npgsql</DatabaseEngine></ConnectionSetting>";
        });
        return $"<ConnectionSettings xmlns=\"urn:hnmo:connection-settings\"><Connections>{string.Concat(connections)}</Connections></ConnectionSettings>";
    }

    private Task<int> RunAsync() => new RealmHost(this._extensions) { GetVariable = _ => null, SettingsFolder = TestContext.CurrentContext.WorkDirectory }.RunAsync(["-demo"]);
}
