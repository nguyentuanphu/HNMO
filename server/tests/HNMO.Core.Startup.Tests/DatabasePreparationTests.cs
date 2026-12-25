// <copyright file="DatabasePreparationTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.Persistence.Initialization.Updates;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>Tests for <see cref="DatabasePreparation"/>, <see cref="DatabaseInitializationDecision"/> and <see cref="ServerPorts"/>.</summary>
[TestFixture]
internal class DatabasePreparationTests
{
    private readonly Dictionary<string, string?> _variables = [];
    private FakeDatabase _database = null!;
    private FakeInitialization _seasonSix = null!;
    private JumpingTime _time = null!;

    [SetUp]
    public void SetUp()
    {
        this._variables.Clear();
        this._database = new();
        this._seasonSix = new(this._database, "season6");
        this._time = new();
    }

    [Test]
    public void Decisions()
    {
        var actual = Cases.Input("DB-01").GetProperty("cases").EnumerateArray().Select(x => DatabaseInitializationDecision.Decide(
            x.GetProperty("databaseExists").GetBoolean(),
            x.GetProperty("reinit").GetBoolean(),
            x.GetProperty("isInstalled").GetBoolean()));
        var expected = Cases.Expected("DB-01").GetProperty("decisions").EnumerateArray().Select(x => new DatabaseInitializationDecision(
            x.GetProperty("recreateSchema").GetBoolean(),
            x.GetProperty("shouldInitializeData").GetBoolean()));
        Assert.That(actual, Is.EqualTo(expected));
    }

    [Test]
    public async Task DatabaseComesLateAsync()
    {
        this._database.FailedChecks = 4;
        await this.PrepareAsync().ConfigureAwait(false);
        Assert.That(this._database.Checks, Is.EqualTo(Cases.Expected("DB-01").GetProperty("maxConnectionAttempts").GetInt32()));
        Assert.That(DatabasePreparation.RetryDelays.Select(x => (long)x.TotalSeconds), Is.EqualTo(Cases.Expected("DB-01").Numbers("retryDelaysSeconds")));
        Assert.That(this._time.Now, Is.EqualTo(TimeSpan.FromSeconds(15)));
    }

    [Test]
    public void DatabaseDoesNotCome()
    {
        this._database.FailedChecks = 5;
        Assert.ThrowsAsync<StartupCancelledException>(() => this.PrepareAsync());
        Assert.That((this._database.Checks, this._time.Now), Is.EqualTo((5, TimeSpan.FromSeconds(15))));
        Assert.That(this._database.Calls, Is.Empty);
    }

    [Test]
    public async Task NewDatabaseAsync()
    {
        this._database.Exists = false;
        await this.PrepareAsync().ConfigureAwait(false);
        Assert.That(this._database.Calls, Is.EqualTo(new[] { "recreate", "season6 servers=3 accounts=False" }));
        await this.CheckPortsAsync([44405, 44406], [45901, 45902], 45980).ConfigureAwait(false);
    }

    [Test]
    public async Task EmptyDatabaseIsNotDeletedAsync()
    {
        this._variables["HNMO_TEST_ACCOUNTS"] = "1";
        await this.PrepareAsync().ConfigureAwait(false);
        Assert.That(this._database.Calls, Is.EqualTo(new[] { "update", "season6 servers=3 accounts=True" }));
    }

    [Test]
    public async Task DatabaseWithDataIsKeptAsync()
    {
        await this.PrepareAsync().ConfigureAwait(false);
        this._database.Calls.Clear();
        await this.PrepareAsync().ConfigureAwait(false);
        Assert.That(this._database.Calls, Is.EqualTo(new[] { "update" }));
        await this.PrepareAsync("s6", "-reinit").ConfigureAwait(false);
        Assert.That(this._database.Calls, Is.EqualTo(new[] { "update", "recreate", "season6 servers=3 accounts=False" }));
    }

    [Test]
    public void DatabaseWhichCannotBeReadIsKept()
    {
        this._database.IsBroken = true;
        Assert.ThrowsAsync<StartupCancelledException>(() => this.PrepareAsync());
        Assert.That(this._database.Calls, Is.EqualTo(new[] { "update" }));
    }

    [Test]
    public async Task DemoAsync()
    {
        this._variables["HNMO_PORT_OFFSET"] = "3000";
        await this.PrepareAsync("s9", "-demo").ConfigureAwait(false);
        Assert.That(this._database.Calls, Is.EqualTo(new[] { "recreate", "season6 servers=3 accounts=True" }));
        await this.CheckPortsAsync([47505, 47506], [49001, 49002], 49080).ConfigureAwait(false);
    }

    [Test]
    public async Task VersionsAsync()
    {
        await this.PrepareAsync("classic").ConfigureAwait(false);
        await this.PrepareAsync("classic", "-reinit", "-version:Season6").ConfigureAwait(false);
        Assert.That(this._database.Calls, Is.EqualTo(new[] { "update", "0.97d servers=3 accounts=False", "recreate", "season6 servers=3 accounts=False" }));
    }

    /// <summary>A mistake of the host must be found before the old data is gone.</summary>
    /// <param name="argument">The argument.</param>
    /// <param name="offset">The offset of the ports.</param>
    [TestCase("-version:8.0", null)]
    [TestCase("-autostart", "x")]
    public void MistakeDeletesNothing(string argument, string? offset)
    {
        this._variables["HNMO_PORT_OFFSET"] = offset;
        Assert.ThrowsAsync<StartupCancelledException>(() => this.PrepareAsync("s6", "-reinit", argument));
        Assert.That(this._database.Calls, Is.Empty);
    }

    [TestCase("s6", 0)]
    [TestCase("s9", 100)]
    [TestCase("arena", 200)]
    [TestCase("classic", 300)]
    public async Task PortsOfTheRealmsAsync(string realm, int offset)
    {
        for (var i = 0; i < 2; i++)
        {
            await this.PrepareAsync(realm).ConfigureAwait(false);
            await this.CheckPortsAsync([44405 + offset, 44406 + offset], [45901 + offset, 45902 + offset], 45980 + offset).ConfigureAwait(false);
        }
    }

    [Test]
    public async Task PortsMoveOnlyOnceAsync()
    {
        var (input, expected) = (Cases.Input("PRT-02"), Cases.Expected("PRT-02"));
        foreach (var (before, after) in new[] { ("firstBoot", "afterFirstBoot"), ("secondBoot", "afterSecondBoot") })
        {
            this._database = new();
            this._seasonSix = new(this._database, "season6") { ConnectPorts = Ports(input.GetProperty(before), "connectPorts"), GamePorts = Ports(input.GetProperty(before), "gamePorts") };
            await this._seasonSix.CreateInitialDataAsync(1, false).ConfigureAwait(false);
            var moved = expected.GetProperty(after).GetProperty("persisted").GetBoolean();
            Assert.That(await ServerPorts.MoveOnceAsync(this._database, 100).ConfigureAwait(false), Is.EqualTo(moved));
            await this.CheckPortsAsync(Ports(expected.GetProperty(after), "connectPorts"), Ports(expected.GetProperty(after), "gamePorts"), moved ? 46080 : 45980).ConfigureAwait(false);
        }

        static int[] Ports(System.Text.Json.JsonElement parent, string name) => [.. parent.Numbers(name).Select(x => (int)x)];
    }

    [TestCase(19555, true)]
    [TestCase(19556, false)]
    [TestCase(-44404, true)]
    [TestCase(-44405, false)]
    [TestCase(int.MaxValue, false)]
    public async Task PortsStayPossibleAsync(int offset, bool isPossible)
    {
        // The chat server has the highest port: 45980 + 19555 = 65535.
        await this._seasonSix.CreateInitialDataAsync(1, false).ConfigureAwait(false);
        var move = () => ServerPorts.MoveOnceAsync(this._database, offset);
        if (isPossible)
        {
            Assert.That(await move().ConfigureAwait(false), Is.True);
        }
        else
        {
            Assert.ThrowsAsync<StartupCancelledException>(() => move());
        }
    }

    private async Task PrepareAsync(string realm = "s6", params string[] args)
    {
        using var services = new ServiceCollection().BuildServiceProvider();
        var updates = new DataUpdateService(this._database, new PlugInManager(null, NullLoggerFactory.Instance, services, null));
        FakeInitialization[] versions = [this._seasonSix, new(this._database, "0.97d")];
        await new DatabasePreparation(this._database, new(realm), new(args, this._variables.GetValueOrDefault), versions, updates, NullLogger<DatabasePreparation>.Instance, this._time)
            .PrepareAsync().ConfigureAwait(false);
    }

    private async Task CheckPortsAsync(int[] connect, int[] game, int chat)
    {
        using var context = this._database.CreateNewContext();
        var connectServers = await context.GetAsync<ConnectServerDefinition>().ConfigureAwait(false);
        var gameServers = await context.GetAsync<GameServerDefinition>().ConfigureAwait(false);
        var chatServers = await context.GetAsync<ChatServerDefinition>().ConfigureAwait(false);
        Assert.That(connectServers.Select(x => x.ClientListenerPort), Is.EquivalentTo(connect));
        Assert.That(gameServers.SelectMany(x => x.Endpoints).Select(x => x.NetworkPort), Is.EquivalentTo(game));
        Assert.That(chatServers.SelectMany(x => x.Endpoints).Select(x => x.NetworkPort), Is.EqualTo(new[] { chat }));
    }
}
