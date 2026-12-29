// <copyright file="BotLifeCycleTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Bots;

using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Resets;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;
using HNMO.Interfaces;
using HNMO.Persistence;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests when the bots of a server come and go.</summary>
[TestFixture]
internal sealed class BotLifeCycleTests
{
    private readonly HashSet<string> _accounts = [];
    private readonly List<ServerGame> _games = [];
    private PlayerWorld _world = null!;
    private BotFeaturePlugIn _plugIn = null!;
    private BotConfiguration _settings = null!;
    private Model.PlugInConfiguration _stored = null!;
    private ServerGame _game = null!;

    /// <summary>Makes a server on which two accounts with two characters each have space.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task SetUpAsync()
    {
        this._accounts.Clear();
        this._games.Clear();
        this._world = new();
        var map = (Model.GameMapDefinition)this._world.FirstMap.Definition;
        map.ExitGates.Add(new Model.ExitGate { Id = Guid.NewGuid(), Map = map, X1 = 100, X2 = 101, Y1 = 100, Y2 = 101, IsSpawnGate = true });
        this._world.Configuration.Maps.Add(map);
        this._world.Configuration.MaximumLevel = 400;
        this._world.Configuration.MaximumCharactersPerAccount = 2;
        (this._world.Class.CanGetCreated, this._world.Class.IsActive, this._world.Class.HomeMap) = (true, true, map);
        this._world.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(100, ModelBuilder.Stored(Stats.MaximumHealth)) { Id = Guid.NewGuid() });
        foreach (var (stat, value) in new[] { (Stats.Level, 1f), (Stats.CurrentHealth, 50f), (Stats.MovementSpeed, 12f), (Stats.MovementSpeedFactor, 1f) })
        {
            this._world.Class.StatAttributes.Add(new Model.StatAttributeDefinition(ModelBuilder.Stored(stat), value, false) { Id = Guid.NewGuid() });
        }

        this._world.Configuration.CharacterClasses.Add(this._world.Class);
        this._world.Servers.Answers[nameof(ILoginServer.TryLoginAsync)] = x => this._accounts.Add((string)x[0]!);
        this._world.Servers.Answers[nameof(ILoginServer.LogOffAsync)] = x => this._accounts.Remove((string)x[0]!);
        this._stored = new() { Id = Guid.NewGuid(), TypeId = typeof(BotFeaturePlugIn).GUID, IsActive = true };
        this._world.Configuration.PlugInConfigurations.Add(this._stored);
        using (var context = this._world.PersistenceContextProvider.CreateNewContext())
        {
            ((Model.PlugInConfiguration)context.CreateNew<PlugInConfiguration>()).Id = this._stored.Id;
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        this._settings = new() { Enabled = true, NumberOfAccounts = 2, PresenceRotation = false };
        this._plugIn = new() { Configuration = this._settings };
        this._world.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(this._plugIn);
        this._game = this.CreateGame(3);
    }

    /// <summary>All leave, and nothing goes on.</summary>
    /// <returns>The task.</returns>
    [TearDown]
    public async Task TearDownAsync()
    {
        foreach (var game in this._games)
        {
            await this._plugIn.GetManager(game).StopAllAsync().ConfigureAwait(false);
            await game.DisposeAsync().ConfigureAwait(false);
        }

        this._world.Clock.Advance(10_000);
        Assert.That(() => this._world.Clock.RunningDelays, Is.Zero.After(5000, 5));
        Assert.That((this._world.Logger.Errors.Count, this._accounts.Count), Is.EqualTo((0, 0)));
    }

    /// <summary>After 15 seconds, the bots are made and come. They are veterans.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task StartAsync()
    {
        await this.PulseAsync().ConfigureAwait(false);
        this._world.Clock.Shift += TimeSpan.FromSeconds(14.9);
        await this.PulseAsync().ConfigureAwait(false);
        Assert.That((this.Count(), await this.ExistsAsync("bot0001").ConfigureAwait(false)), Is.EqualTo((0, false)));
        this._world.Clock.Shift += TimeSpan.FromSeconds(0.1);
        await this.PulseAsync().ConfigureAwait(false);
        Assert.That(this.Names(), Is.EqualTo(new[] { "bot0001", "bot0001", "bot0002", "bot0002" }));
        Assert.That(this._plugIn.GetManager(this._game).Bots.Select(x => x.Attributes![Stats.Level]), Is.All.InRange(10, 250));
        Assert.That(this._world.Servers.TakeLog().Where(x => x.StartsWith("Try", StringComparison.Ordinal)), Is.Empty);
    }

    /// <summary>A forced start doesn't wait.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ForceAsync()
    {
        this._settings.StartAsFreshCharacters = true;
        this._plugIn.ForceStart();
        var other = this.CreateGame(4);
        await this.PulseAsync(other).ConfigureAwait(false);
        Assert.That(this.Count(other), Is.Zero, "It has begun after the forced start.");
        await this.PulseAsync().ConfigureAwait(false);
        Assert.That(this.Count(), Is.Zero);
        this._plugIn.ForceStart();
        await this.PulseAsync().ConfigureAwait(false);
        Assert.That(this._plugIn.GetManager(this._game).Bots.Select(x => x.Attributes![Stats.Level]), Is.EqualTo(new[] { 1, 1, 1, 1 }));
    }

    /// <summary>An optional host-level <see cref="BotFeaturePlugIn.BotLimit"/> clamps active bots, including 0 and null.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BotLimitClampsActiveBotsAsync()
    {
        Assert.Multiple(() =>
        {
            Assert.That(BotServerPartition.ApplyBotLimit(10, null), Is.EqualTo(10));
            Assert.That(BotServerPartition.ApplyBotLimit(10, 4), Is.EqualTo(4));
            Assert.That(BotServerPartition.ApplyBotLimit(3, 10), Is.EqualTo(3));
            Assert.That(BotServerPartition.ApplyBotLimit(10, 0), Is.EqualTo(0));
            Assert.That(BotServerPartition.ApplyBotLimit(10, -5), Is.EqualTo(0));
        });

        this._settings.StartAsFreshCharacters = true;
        this._plugIn.BotLimit = 2;
        await this.PulseAsync().ConfigureAwait(false);
        Assert.That(this.Count(), Is.Zero);
        this._plugIn.ForceStart();
        await this.PulseAsync().ConfigureAwait(false);
        Assert.That(this.Count(), Is.EqualTo(2));

        // Reset with BotLimit = 0 spawns zero bots.
        var zeroGame = this.CreateGame(4);
        this._plugIn.BotLimit = 0;
        await this.PulseAsync(zeroGame).ConfigureAwait(false);
        this._plugIn.ForceStart();
        await this.PulseAsync(zeroGame).ConfigureAwait(false);
        Assert.That(this.Count(zeroGame), Is.EqualTo(0));
    }

    /// <summary>What isn't switched on doesn't come, but it can be switched on later; and off again.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SwitchAsync()
    {
        this._settings.Enabled = false;
        await this.BeginAsync().ConfigureAwait(false);
        Assert.That((this.Count(), await this.ExistsAsync("bot0001").ConfigureAwait(false)), Is.EqualTo((0, false)));
        this._settings.Enabled = true;
        this._world.Clock.Shift += TimeSpan.FromSeconds(59);
        await this.PulseAsync().ConfigureAwait(false);
        Assert.That(this.Count(), Is.Zero);
        await this.MaintainAsync(1).ConfigureAwait(false);
        Assert.That(this.Count(), Is.EqualTo(4));
        this._settings.Enabled = false;
        await this.MaintainAsync().ConfigureAwait(false);
        Assert.That((this.Count(), await this.ExistsAsync("bot0001").ConfigureAwait(false)), Is.EqualTo((0, true)));
    }

    /// <summary>Without the permission of the hub, nobody comes, and who is there leaves at once.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task HubAsync()
    {
        var gate = new Gate { IsClosed = true };
        this._game = this.CreateGame(3, gate);
        await this.BeginAsync().ConfigureAwait(false);
        Assert.That((this.Count(), await this.ExistsAsync("bot0001").ConfigureAwait(false)), Is.EqualTo((0, false)));
        gate.IsClosed = false;
        await this.PulseAsync().ConfigureAwait(false);
        Assert.That(this.Count(), Is.EqualTo(4));
        gate.IsClosed = true;
        await this.PulseAsync().ConfigureAwait(false);
        Assert.That(this.Count(), Is.Zero);
    }

    /// <summary>When the plug-in is switched off, nobody calls it any more, but the bots leave.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PlugInAsync()
    {
        await this.BeginAsync().ConfigureAwait(false);
        Assert.That(this.Count(), Is.EqualTo(4));
        this._world.PlugInManager.DeactivatePlugIn<BotFeaturePlugIn>();
        Assert.That(() => this.Count(), Is.Zero.After(5000, 5));
        await this.MaintainAsync().ConfigureAwait(false);
        Assert.That(this.Count(), Is.Zero);
    }

    /// <summary>Each server plays its part. Only the first one makes the bots.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PartitionAsync()
    {
        await this.StoreServersAsync((3, 10), (5, 20), (7, 1)).ConfigureAwait(false);
        this._settings.NumberOfAccounts = 3;
        var (second, third, unknown) = (this.CreateGame(5), this.CreateGame(7), this.CreateGame(9));
        await this.BeginAsync(second).ConfigureAwait(false);
        Assert.That((this.Count(second), await this.ExistsAsync("bot0001").ConfigureAwait(false)), Is.EqualTo((0, false)));
        foreach (var game in new[] { this._game, third, unknown })
        {
            await this.PulseAsync(game).ConfigureAwait(false);
            this._world.Clock.Shift += TimeSpan.FromSeconds(15);
            await this.PulseAsync(game).ConfigureAwait(false);
        }

        await this.MaintainAsync(60, second).ConfigureAwait(false);
        Assert.That(this.Names(), Is.EqualTo(new[] { "bot0001", "bot0001" }));
        Assert.That(this.Names(second), Is.EqualTo(new[] { "bot0002", "bot0002", "bot0003", "bot0003" }));
        Assert.That((this.Count(third), this.Count(unknown)), Is.EqualTo((0, 0)));
    }

    /// <summary>A server without settings has no space. So the next one makes the bots.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PartitionWithoutSettingsAsync()
    {
        await this.StoreServersAsync((2, null), (3, 2)).ConfigureAwait(false);
        (this._settings.NumberOfAccounts, this._settings.MaxCharactersPerAccount, this._settings.BotCapacityPercent) = (2, 1, 100);
        await this.BeginAsync().ConfigureAwait(false);
        Assert.That(this.Names(), Is.EqualTo(new[] { "bot0001", "bot0002" }));
    }

    /// <summary>A game which isn't a server plays the part of server 0.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PartitionWithoutServerAsync()
    {
        await this.StoreServersAsync((0, 10), (1, 20)).ConfigureAwait(false);
        this._settings.NumberOfAccounts = 3;
        var game = new GameContext(this._world.Configuration, this._world.PersistenceContextProvider, this._world.PlugInManager, this._world, RealmKind.SeasonSix, this._world.Clock);
        await using var end = game.ConfigureAwait(false);
        var manager = this._plugIn.GetManager(game);
        for (var i = 0; i < 2; i++)
        {
            await this._plugIn.ExecuteTaskAsync(game).ConfigureAwait(false);
            Assert.That(() => this._plugIn.IsBusy(game), Is.False.After(20_000, 2));
            this._world.Clock.Shift += TimeSpan.FromSeconds(15);
        }

        var names = manager.Bots.Select(x => x.AccountLoginName).ToList();
        await manager.StopAllAsync().ConfigureAwait(false);
        Assert.That(names, Is.EqualTo(new[] { "bot0001", "bot0001" }));
    }

    /// <summary>Further accounts are played too, also those of players, as long as there is space.</summary>
    /// <param name="maximumPlayers">The size of the server.</param>
    /// <param name="expected">The bots.</param>
    /// <returns>The task.</returns>
    [TestCase(100, "alice bob bot0001")]
    [TestCase(3, "alice bot0001")]
    [TestCase(1, "bot0001")]
    public async Task OtherAccountsAsync(int maximumPlayers, string expected)
    {
        ((IGameServerContext)this._world).ServerConfiguration.MaximumPlayers = (short)maximumPlayers;
        await this.StoreAccountAsync("alice", false).ConfigureAwait(false);
        await this.StoreAccountAsync("bob", false).ConfigureAwait(false);
        (this._settings.ProofOfConceptAccounts, this._settings.NumberOfAccounts, this._settings.MaxCharactersPerAccount) = ("alice, nobody, bob", 1, 1);
        await this.BeginAsync().ConfigureAwait(false);
        Assert.That(string.Join(' ', this.Names()), Is.EqualTo(expected));
        Assert.That(this._accounts, Has.Count.EqualTo(expected.Split(' ').Length - 1));
        this._world.Servers.TakeLog();
    }

    /// <summary>All bots are made anew, once.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ResetAsync()
    {
        await this.StoreAccountAsync("bot0001", true).ConfigureAwait(false);
        await this.StoreAccountAsync("bot0050", true).ConfigureAwait(false);
        var proxy = System.Reflection.DispatchProxy.Create<IPersistenceContextProvider, FailingProvider>();
        var provider = (FailingProvider)(object)proxy;
        (provider.Inner, provider.Root, provider.HasTypedContexts) = (this._world.PersistenceContextProvider, provider, true);
        this._world.PersistenceContextProvider = proxy;
        this._game = this.CreateGame(4);
        this._settings.ResetBots = true;
        await this.BeginAsync().ConfigureAwait(false);
        Assert.That((this.Count(), await this.ExistsAsync("bot0050").ConfigureAwait(false)), Is.EqualTo((4, false)));
        Assert.That(this._plugIn.GetManager(this._game).Bots.Select(x => x.Name), Has.None.EqualTo("Bbot0001"));
        await this.CheckStoredAsync(x => (x.ResetBots, x.Enabled), (false, true)).ConfigureAwait(false);
        Assert.That(provider.Log[provider.Log.IndexOf(nameof(IContext.GetByIdAsync)) + 1], Is.EqualTo(nameof(IContext.SaveChangesAsync)));
    }

    /// <summary>All bots are deleted, and switched off. A server which doesn't make them only ends its own.</summary>
    /// <param name="isRunning">Whether they are there before.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task PurgeAsync(bool isRunning)
    {
        await this.StoreServersAsync((3, 10), (5, 20)).ConfigureAwait(false);
        await this.StoreAccountAsync("bot0050", true).ConfigureAwait(false);
        var second = this.CreateGame(5);
        if (isRunning)
        {
            await this.BeginAsync().ConfigureAwait(false);
            await this.BeginAsync(second).ConfigureAwait(false);
            Assert.That((this.Count(), this.Count(second)), Is.EqualTo((0, 4)));
        }

        (this._settings.PurgeBots, this._settings.ResetBots) = (true, true);
        await this.PulseAsync(second).ConfigureAwait(false);
        await this.MaintainAsync(60, second).ConfigureAwait(false);
        Assert.That((this.Count(second), this._settings.PurgeBots, await this.ExistsAsync("bot0050").ConfigureAwait(false)), Is.EqualTo((0, true, true)));
        await this.PulseAsync().ConfigureAwait(false);
        await this.MaintainAsync().ConfigureAwait(false);
        Assert.That((await this.ExistsAsync("bot0050").ConfigureAwait(false), await this.ExistsAsync("bot0001").ConfigureAwait(false)), Is.EqualTo((false, false)));
        await this.CheckStoredAsync(x => (x.PurgeBots, x.ResetBots, x.Enabled), (false, false, false)).ConfigureAwait(false);
        await this.MaintainAsync().ConfigureAwait(false);
        Assert.That(await this.ExistsAsync("bot0001").ConfigureAwait(false), Is.False);
    }

    /// <summary>Without a place for the settings, there is a warning.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NotStoredAsync()
    {
        this._world.Configuration.PlugInConfigurations.Clear();
        this._settings.ResetBots = true;
        await this.BeginAsync().ConfigureAwait(false);
        Assert.That((this.Count(), this._settings.ResetBots, this._world.Logger.Errors.Count), Is.EqualTo((4, false, 1)));
        this._world.Logger.Errors.Clear();
    }

    /// <summary>Each minute, who is gone comes back, and who has failed or become a master comes anew.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MaintenanceAsync()
    {
        await this.BeginAsync().ConfigureAwait(false);
        var bots = this._plugIn.GetManager(this._game).Bots.ToList();
        await bots[0].DisconnectAsync().ConfigureAwait(false);
        bots[1].AwaitsMasterRestart = true;
        bots[2].AwaitsMasterRestart = true;
        this._world.Clock.Shift += TimeSpan.FromSeconds(59);
        await this.PulseAsync().ConfigureAwait(false);
        Assert.That(this.Count(), Is.EqualTo(3));
        await this.MaintainAsync(1).ConfigureAwait(false);
        var next = this._plugIn.GetManager(this._game).Bots;
        Assert.That(next.Select(x => x.Name), Is.EquivalentTo(bots.Select(x => x.Name)));
        Assert.That(next.Intersect(bots), Is.EqualTo(new[] { bots[3] }));
    }

    /// <summary>What was ended by hand comes back only if the number of bots doesn't follow the time of the day, or if there are too few.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MissingAsync()
    {
        await this.BeginAsync().ConfigureAwait(false);
        var manager = this._plugIn.GetManager(this._game);
        await manager.StopRandomBotAsync().ConfigureAwait(false);
        await manager.StopRandomBotAsync().ConfigureAwait(false);
        await this.MaintainAsync().ConfigureAwait(false);
        Assert.That(this.Count(), Is.EqualTo(4));
    }

    /// <summary>The number of bots follows the time of the day at the place of the server, by one bot each minute.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RotationAsync()
    {
        await this.StoreAccountAsync("alice", false).ConfigureAwait(false);
        (this._settings.PresenceRotation, this._settings.MinOnlineSharePercent, this._settings.NumberOfAccounts, this._settings.ProofOfConceptAccounts) = (true, 0, 5, "alice");
        this.SetHour(12);
        await this.BeginAsync().ConfigureAwait(false);
        Assert.That(this.Count(), Is.EqualTo(1 + 5), "Half of ten at noon.");
        this.SetHour(19);
        for (var expected = 6; expected <= 10; expected++)
        {
            await this.MaintainAsync().ConfigureAwait(false);
            Assert.That(this.Count(), Is.EqualTo(1 + expected));
        }

        await this.MaintainAsync().ConfigureAwait(false);
        Assert.That(this.Count(), Is.EqualTo(1 + 10));
        this.SetHour(3);
        for (var expected = 9; expected >= 0; expected--)
        {
            await this.MaintainAsync().ConfigureAwait(false);
            Assert.That(this.Count(), Is.EqualTo(1 + expected));
        }

        await this.MaintainAsync().ConfigureAwait(false);
        Assert.That(this.Names(), Is.EqualTo(new[] { "alice" }), "It doesn't belong to the bots of the server.");
    }

    /// <summary>Also a bot of an account which doesn't belong to the server's own ones comes back.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OtherAccountReturnsAsync()
    {
        await this.StoreAccountAsync("alice", false).ConfigureAwait(false);
        this._settings.ProofOfConceptAccounts = "alice";
        await this.BeginAsync().ConfigureAwait(false);
        var bot = this._plugIn.GetManager(this._game).Bots.Single(x => x.AccountLoginName == "alice");
        await bot.DisconnectAsync().ConfigureAwait(false);
        Assert.That(this.Names(), Has.None.EqualTo("alice"));
        await this.MaintainAsync().ConfigureAwait(false);
        Assert.That(this.Names(), Has.One.EqualTo("alice"));
    }

    /// <summary>New bots can have as many resets as the server allows; without a limit, they have none.</summary>
    /// <param name="limit">The limit.</param>
    /// <param name="hasResets">Whether some have resets.</param>
    /// <returns>The task.</returns>
    [TestCase(null, false)]
    [TestCase(0, false)]
    [TestCase(-1, false)]
    [TestCase(3, true)]
    public async Task ResetsAsync(int? limit, bool hasResets)
    {
        this._world.PlugInManager.RegisterPlugIn<IFeaturePlugIn, ResetFeaturePlugIn>();
        new FeaturePlugInContainer(this._world.PlugInManager).GetPlugIn<ResetFeaturePlugIn>()!.Configuration = new() { PointsPerReset = 1000, ResetLimit = limit };
        this._settings.NumberOfAccounts = 10;
        await this.BeginAsync().ConfigureAwait(false);
        var bots = this._plugIn.GetManager(this._game).Bots.ToList();
        Assert.That(bots, Has.Count.EqualTo(20));
        var resets = bots.SelectMany(x => x.SelectedCharacter!.Attributes).Where(x => x.Definition == Stats.Resets).Select(x => x.Value).ToList();
        Assert.That((resets.Sum() > 0, resets.All(x => x <= 3)), Is.EqualTo((hasResets, true)));
    }

    /// <summary>The bots go together at the start, and anew each hour.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PartiesAsync()
    {
        foreach (var number in new byte[] { 0, 4, 8, 12, 16 })
        {
            var other = new Model.CharacterClass { Id = Guid.NewGuid(), Number = number, CanGetCreated = true, IsActive = true, HomeMap = this._world.Class.HomeMap };
            this._world.Class.StatAttributes.ToList().ForEach(other.StatAttributes.Add);
            this._world.Class.BaseAttributeValues.ToList().ForEach(other.BaseAttributeValues.Add);
            this._world.Configuration.CharacterClasses.Add(other);
        }

        (this._settings.StartAsFreshCharacters, this._settings.NumberOfAccounts) = (true, 5);
        await this.BeginAsync().ConfigureAwait(false);
        var bots = this._plugIn.GetManager(this._game).Bots.ToList();
        Assert.That(bots.Select(x => x.Party), Has.Some.Not.Null);
        bots.ForEach(x => x.Party?.Remove(x));
        Assert.That(bots.Select(x => x.Party), Is.All.Null);
        await this.MaintainAsync((60 * 60) - 1).ConfigureAwait(false);
        Assert.That(this._plugIn.GetManager(this._game).Bots.Select(x => x.Party), Is.All.Null);
        await this.MaintainAsync().ConfigureAwait(false);
        Assert.That(this._plugIn.GetManager(this._game).Bots.Select(x => x.Party), Has.Some.Not.Null);
    }

    /// <summary>After a failure, the next minute is a new chance.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FailureAsync()
    {
        this._settings.ProofOfConceptAccounts = null!;
        await this.BeginAsync().ConfigureAwait(false);
        Assert.That((this.Count(), this._world.Logger.Errors.Count), Is.EqualTo((0, 1)));
        this._world.Logger.Errors.Clear();
        this._settings.ProofOfConceptAccounts = string.Empty;
        await this.MaintainAsync().ConfigureAwait(false);
        Assert.That(this.Count(), Is.EqualTo(4));
    }

    private int Count(ServerGame? game = null) => this._plugIn.GetManager(game ?? this._game).BotCount;

    private IEnumerable<string> Names(ServerGame? game = null) => this._plugIn.GetManager(game ?? this._game).Bots.Select(x => x.AccountLoginName!).Order(StringComparer.Ordinal);

    private ServerGame CreateGame(byte id, IHubFeatureGate? gate = null)
    {
        var result = new ServerGame(this._world, id, RealmKind.SeasonSix) { HubFeatureGate = gate, ServerTimeZone = TimeZoneInfo.CreateCustomTimeZone("test", TimeSpan.FromHours(5), "test", "test") };
        this._games.Add(result);
        return result;
    }

    /// <summary>Lets it be a time of the day at the place of the server, which is five hours ahead.</summary>
    private void SetHour(int hour)
    {
        var now = this._world.Clock.UtcNow.AddHours(5);
        this._world.Clock.Shift += now.Date.AddDays(1).AddHours(hour) - now;
    }

    /// <summary>Calls the plug-in, and waits until it has nothing to do any more.</summary>
    private async Task PulseAsync(ServerGame? game = null)
    {
        await this._plugIn.ExecuteTaskAsync(game ?? this._game).ConfigureAwait(false);
        Assert.That(() => this._plugIn.IsBusy(game ?? this._game), Is.False.After(20_000, 2));
    }

    private async Task BeginAsync(ServerGame? game = null)
    {
        await this.PulseAsync(game).ConfigureAwait(false);
        this._world.Clock.Shift += TimeSpan.FromSeconds(15);
        await this.PulseAsync(game).ConfigureAwait(false);
    }

    private async Task MaintainAsync(int seconds = 60, ServerGame? game = null)
    {
        this._world.Clock.Shift += TimeSpan.FromSeconds(seconds);
        await this.PulseAsync(game).ConfigureAwait(false);
    }

    private async Task StoreServersAsync(params (byte Id, short? MaximumPlayers)[] servers)
    {
        using var context = this._world.PersistenceContextProvider.CreateNewContext();
        foreach (var (id, maximumPlayers) in servers)
        {
            var server = context.CreateNew<GameServerDefinition>();
            server.ServerID = id;
            if (maximumPlayers is { } maximum)
            {
                server.ServerConfiguration = context.CreateNew<GameServerConfiguration>();
                server.ServerConfiguration.MaximumPlayers = maximum;
            }
        }

        await context.SaveChangesAsync().ConfigureAwait(false);
    }

    private async Task StoreAccountAsync(string login, bool isBot)
    {
        using var context = this._world.PersistenceContextProvider.CreateNewPlayerContext(this._world.Configuration);
        var account = context.CreateNew<Account>();
        (account.LoginName, account.PasswordHash, account.IsBot) = (login, "-", isBot);
        var character = this._world.Character();
        character.Name = "B" + login;
        account.Characters.Add(character);
        Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.True);
    }

    private async Task<bool> ExistsAsync(string login)
    {
        using var context = this._world.PersistenceContextProvider.CreateNewPlayerContext(this._world.Configuration);
        return await context.GetAccountByLoginNameAsync(login).ConfigureAwait(false) is not null;
    }

    /// <summary>Checks the settings which count now, those of the configuration, and those which are stored.</summary>
    private async Task CheckStoredAsync<T>(Func<BotConfiguration, T> select, T expected)
    {
        using var context = this._world.PersistenceContextProvider.CreateNewContext();
        var stored = await context.GetByIdAsync<PlugInConfiguration>(this._stored.Id).ConfigureAwait(false);
        Assert.That(new[] { this._settings, this._stored.GetConfiguration<BotConfiguration>()!, stored!.GetConfiguration<BotConfiguration>()! }.Select(select), Is.All.EqualTo(expected));
    }

    private sealed class Gate : IHubFeatureGate
    {
        public bool IsClosed { get; set; }

        public bool IsAllowed(string feature) => !this.IsClosed;
    }
}
