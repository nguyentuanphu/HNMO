// <copyright file="BotManagerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Bots;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.NPC;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;
using HNMO.Interfaces;
using HNMO.Pathfinding;
using HNMO.Persistence;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests how bots come and go.</summary>
[TestFixture]
internal sealed class BotManagerTests
{
    private const string Login = "bot0001";

    private readonly HashSet<string> _accounts = [];
    private readonly Gate _gate = new();
    private PlayerWorld _world = null!;
    private BotManager _manager = null!;

    /// <summary>Makes a world with a login server which knows who is connected.</summary>
    [SetUp]
    public void SetUp()
    {
        this._accounts.Clear();
        this._manager = new();
        this._world = new() { HubFeatureGate = this._gate };
        (this._gate.IsClosed, this._gate.Asked) = (false, null);
        this._world.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(100, ModelBuilder.Stored(Stats.MaximumHealth)) { Id = Guid.NewGuid() });
        this._world.StoredValues.Add((Stats.Level, 100));
        this._world.Servers.Answers[nameof(ILoginServer.TryLoginAsync)] = x => this._accounts.Add((string)x[0]!);
        this._world.Servers.Answers[nameof(ILoginServer.LogOffAsync)] = x => this._accounts.Remove((string)x[0]!);
    }

    /// <summary>All leave, and nothing goes on.</summary>
    /// <returns>The task.</returns>
    [TearDown]
    public async Task TearDownAsync()
    {
        await this._manager.StopAllAsync().ConfigureAwait(false);
        this._world.Clock.Advance(10_000);
        Assert.That(() => this._world.Clock.RunningDelays, Is.Zero.After(5000, 5));
        Assert.That((this._world.Logger.Errors.Count, this._accounts.Count, this._manager.BotCount), Is.EqualTo((0, 0, 0)));
    }

    /// <summary>Several characters of an account play at the same time. The login server doesn't know them.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SpawnAsync()
    {
        await this.StoreAsync(Login, 2, 0).ConfigureAwait(false);
        Assert.That(await this._manager.SpawnBotAsync(this._world, Login).ConfigureAwait(false), Is.True);
        Assert.That(this._gate.Asked, Is.EqualTo("scale-bots:ai-bots"));
        var bot = this._manager.Bots.Single();
        Assert.That((bot.Name, bot.Position, bot.CurrentMap, bot.AccountLoginName), Is.EqualTo(($"{Login}-0", new Point(100, 100), this._world.FirstMap, Login)));
        Assert.That((bot.RespawnAndContinue, bot.AwaitsFaultRestart, bot.AwaitsMasterRestart, bot.MuHelperSettings), Is.EqualTo((true, false, false, (IMuHelperSettings)BotMuHelperSettings.Instance)));
        Assert.That(await this._manager.SpawnBotAsync(this._world, Login).ConfigureAwait(false), Is.False, "It's there already.");
        Assert.That(await this._manager.SpawnBotAsync(this._world, "BOT0001", 2).ConfigureAwait(false), Is.True);
        Assert.That(this._manager.Bots.Select(x => x.Name), Is.EquivalentTo(new[] { $"{Login}-0", $"{Login}-2" }));
        Assert.That((this._manager.BotCount, this._manager.IsActive("Bot0001", 2), this._manager.IsActive(Login, 1), this._manager.IsActive("bot0002", 0)), Is.EqualTo((2, true, false, false)));
        Assert.That(this._world.Servers.TakeLog().Where(x => x.StartsWith("Try", StringComparison.Ordinal)), Is.Empty);
    }

    /// <summary>What can't be a bot.</summary>
    /// <param name="reason">What is wrong.</param>
    /// <returns>The task.</returns>
    [TestCase("gate")]
    [TestCase("account")]
    [TestCase("slot")]
    [TestCase("player")]
    [TestCase("taken")]
    [TestCase("map")]
    public async Task RefusalAsync(string reason)
    {
        await this.StoreAsync("alice", isBot: false, slots: 0).ConfigureAwait(false);
        await this.StoreAsync(Login, 0).ConfigureAwait(false);
        await this.StoreAsync("nowhere", true, x => x.CurrentMap = null, 0).ConfigureAwait(false);
        this._gate.IsClosed = reason == "gate";
        if (reason == "taken")
        {
            this._accounts.Add("alice");
        }

        var result = reason switch
        {
            "account" => this._manager.SpawnBotAsync(this._world, "nobody"),
            "slot" => this._manager.SpawnBotAsync(this._world, Login, 1),
            "player" => this._manager.SpawnBotAsync(this._world, "alice"),
            "taken" => this._manager.SpawnBotAsync(this._world, "alice", null, true),
            "map" => this._manager.SpawnBotAsync(this._world, "nowhere"),
            _ => this._manager.SpawnBotAsync(this._world, Login),
        };
        Assert.That(await result.ConfigureAwait(false), Is.False);
        Assert.That((this._manager.BotCount, this._manager.IsActive("nowhere", 0), this._accounts.Count), Is.EqualTo((0, false, reason == "taken" ? 1 : 0)));
        Assert.That(await this._manager.RespawnDisconnectedAsync(this._world).ConfigureAwait(false), Is.Zero);
        Assert.That((this._manager.BotCount, this._world.Logger.Errors.Count), Is.EqualTo((0, reason == "map" ? 1 : 0)));
        this._world.Logger.Errors.Clear();
        this._accounts.Clear();
    }

    /// <summary>When a player account fails before entering the world, the login server account is logged off.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LogsOffPlayerAccountWhenStartFailsBeforeWorldAsync()
    {
        await this.StoreAsync("alice", isBot: false, slots: 0).ConfigureAwait(false);
        Assert.That(await this._manager.SpawnBotAsync(this._world, "alice", 1, allowNonBotAccount: true).ConfigureAwait(false), Is.False);
        Assert.That((this._manager.BotCount, this._accounts.Count, this._world.Players.Count), Is.EqualTo((0, 0, 0)));

        await this.StoreAsync("bob", isBot: false, slots: 0).ConfigureAwait(false);
        var enteredMap = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseMap = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        this._world.BeforeMap = async () =>
        {
            enteredMap.TrySetResult();
            await releaseMap.Task.ConfigureAwait(false);
        };
        try
        {
            var spawning = this._manager.SpawnBotAsync(this._world, "bob", 0, allowNonBotAccount: true).AsTask();
            await enteredMap.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            await this._manager.StopAllAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            releaseMap.SetResult();
            Assert.That(await spawning.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false), Is.False);
            Assert.That((this._manager.BotCount, this._accounts.Count, this._world.FirstMap.GetObjects().OfType<Player>().Count()), Is.EqualTo((0, 0, 0)));
        }
        finally
        {
            releaseMap.TrySetResult();
            this._world.BeforeMap = null;
        }
    }

    /// <summary>The character of a player can be a bot, too. Then the login server knows it.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PlayerAccountAsync()
    {
        await this.StoreAsync("alice", isBot: false, slots: [0, 1]).ConfigureAwait(false);
        Assert.That(await this._manager.SpawnBotAsync(this._world, "alice", 1, true).ConfigureAwait(false), Is.True);
        Assert.That(this._accounts, Is.EqualTo(new[] { "alice" }));
        Assert.That(await this._manager.SpawnBotAsync(this._world, "alice", 0, true).ConfigureAwait(false), Is.False);
        Assert.That(this._accounts, Is.EqualTo(new[] { "alice" }));
        Assert.That(await this._manager.RestartBotAsync(this._world, this._manager.Bots.Single()).ConfigureAwait(false), Is.True);
        Assert.That((this._manager.IsActive("alice", 1), this._accounts.Count), Is.EqualTo((true, 1)));
        Assert.That(await this._manager.StopRandomBotAsync().ConfigureAwait(false), Is.EqualTo("alice"));
        Assert.That(this._accounts, Is.Empty);
    }

    /// <summary>Everybody who ends the bots waits until the account is free, not only the first one.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task StopWaitsForAccountAsync()
    {
        await this.StoreAsync("alice", isBot: false, slots: [0]).ConfigureAwait(false);
        Assert.That(await this._manager.SpawnBotAsync(this._world, "alice", 0, true).ConfigureAwait(false), Is.True);
        var answer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        this._world.Servers.Answers[nameof(ILoginServer.LogOffAsync)] = _ => answer.Task;
        var stops = new[] { this._manager.StopAllAsync().AsTask(), this._manager.StopAllAsync().AsTask() };
        await Task.Delay(100).ConfigureAwait(false);
        Assert.That((stops.Count(x => x.IsCompleted), this._manager.BotCount), Is.EqualTo((0, 1)));
        answer.SetResult();
        await Task.WhenAll(stops).WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        Assert.That(this._manager.BotCount, Is.Zero);
        this._accounts.Clear();
    }

    /// <summary>Who is ended doesn't come again by itself, but it's saved.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task StopRandomAsync()
    {
        Assert.That(await this._manager.StopRandomBotAsync().ConfigureAwait(false), Is.Null);
        await this.StoreAsync("bot0001", 0).ConfigureAwait(false);
        await this.StoreAsync("bot0002", 0).ConfigureAwait(false);
        Assert.That(await this._manager.SpawnBotAsync(this._world, "bot0001").ConfigureAwait(false), Is.True);
        Assert.That(await this._manager.SpawnBotAsync(this._world, "bot0002").ConfigureAwait(false), Is.True);
        foreach (var bot in this._manager.Bots)
        {
            Assert.That(bot.TryAddMoney(7), Is.True);
        }

        var logins = new[] { await this._manager.StopRandomBotAsync().ConfigureAwait(false), await this._manager.StopRandomBotAsync().ConfigureAwait(false) };
        Assert.That(logins, Is.EquivalentTo(new[] { "bot0001", "bot0002" }));
        Assert.That((this._manager.BotCount, await this._manager.RespawnDisconnectedAsync(this._world).ConfigureAwait(false)), Is.EqualTo((0, 0)));
        Assert.That(await this.GetMoneyAsync("bot0001").ConfigureAwait(false), Is.EqualTo(507));
    }

    /// <summary>Another object plays the same character afterwards.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RestartAsync()
    {
        await this.StoreAsync(Login, 0, 1).ConfigureAwait(false);
        Assert.That(await this._manager.SpawnBotAsync(this._world, Login, 1).ConfigureAwait(false), Is.True);
        var bot = this._manager.Bots.Single();
        Assert.That(bot.TryAddMoney(7), Is.True);
        Assert.That(await this._manager.RestartBotAsync(this._world, bot).ConfigureAwait(false), Is.True);
        var next = this._manager.Bots.Single();
        Assert.That((next == bot, next.Name, next.Money, bot.PlayerState.CurrentState), Is.EqualTo((false, bot.Name, 507, PlayerState.Finished)));
        Assert.That(await this._manager.RestartBotAsync(this._world, bot).ConfigureAwait(false), Is.False, "It's gone.");
        this._gate.IsClosed = true;
        Assert.That(await this._manager.RestartBotAsync(this._world, next).ConfigureAwait(false), Is.False);
        Assert.That(this._manager.BotCount, Is.Zero);
        this._gate.IsClosed = false;
        Assert.That(await this._manager.RespawnDisconnectedAsync(this._world).ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(this._manager.IsActive(Login, 1), Is.True);
    }

    /// <summary>Whom somebody else disconnects comes back.</summary>
    /// <param name="isCollected">Whether the caller wants to know who doesn't come.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task RespawnAsync(bool isCollected)
    {
        await this.StoreAsync(Login, 3).ConfigureAwait(false);
        Assert.That(await this._manager.SpawnBotAsync(this._world, Login).ConfigureAwait(false), Is.True);
        var bot = this._manager.Bots.Single();
        Assert.That(bot.TryAddMoney(7), Is.True);
        await bot.DisconnectAsync().ConfigureAwait(false);
        Assert.That((this._manager.BotCount, this._manager.IsActive(Login, 3)), Is.EqualTo((0, false)));
        this._gate.IsClosed = true;
        var failed = new List<(string, byte)>();
        Assert.That(await this._manager.RespawnDisconnectedAsync(this._world, isCollected ? failed : null).ConfigureAwait(false), Is.Zero);
        Assert.That(failed, Is.EqualTo(isCollected ? [(Login, (byte)3)] : Array.Empty<(string, byte)>()));
        this._gate.IsClosed = false;
        Assert.That(await this._manager.RespawnDisconnectedAsync(this._world).ConfigureAwait(false), Is.EqualTo(isCollected ? 0 : 1));
        Assert.That(this._manager.Bots.Select(x => x.Money), Is.EqualTo(isCollected ? [] : new[] { 507 }));
    }

    /// <summary>A disconnected bot that was already manually spawned is skipped without being reported as failed.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RespawnSkipsAlreadyActiveSlotWithoutFailureAsync()
    {
        await this.StoreAsync(Login, 3).ConfigureAwait(false);
        Assert.That(await this._manager.SpawnBotAsync(this._world, Login, 3).ConfigureAwait(false), Is.True);
        var bot = this._manager.Bots.Single();
        await bot.DisconnectAsync().ConfigureAwait(false);
        Assert.That(await this._manager.SpawnBotAsync(this._world, Login, 3).ConfigureAwait(false), Is.True);
        var failed = new List<(string, byte)>();
        Assert.That(await this._manager.RespawnDisconnectedAsync(this._world, failed).ConfigureAwait(false), Is.Zero);
        Assert.That(failed, Is.Empty);
        Assert.That(this._manager.IsActive(Login, 3), Is.True);
    }

    /// <summary>All leave, and nobody comes back; also when the plug-in is switched off.</summary>
    /// <param name="isPlugIn">Whether the plug-in is switched off.</param>
    /// <returns>The task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task StopAllAsync(bool isPlugIn)
    {
        this._world.PlugInManager.RegisterPlugIn<IFeaturePlugIn, BotFeaturePlugIn>();
        this._world.PlugInManager.RegisterPlugIn<IFeaturePlugIn, MuHelperFeaturePlugIn>();
        this._manager.EnsurePolicyWatcher(this._world.PlugInManager);
        if (!isPlugIn)
        {
            this._manager.EnsurePolicyWatcher(this._world.PlugInManager);
        }

        await this.StoreAsync(Login, 0, 1, 2).ConfigureAwait(false);
        for (byte i = 0; i < 3; i++)
        {
            Assert.That(await this._manager.SpawnBotAsync(this._world, Login, i).ConfigureAwait(false), Is.True);
        }

        await this._manager.Bots.First().DisconnectAsync().ConfigureAwait(false);
        this._world.PlugInManager.DeactivatePlugIn<MuHelperFeaturePlugIn>();
        await Task.Delay(50).ConfigureAwait(false);
        Assert.That(this._manager.BotCount, Is.EqualTo(2));
        if (isPlugIn)
        {
            this._world.PlugInManager.DeactivatePlugIn<BotFeaturePlugIn>();
        }
        else
        {
            await this._manager.StopAllAsync().ConfigureAwait(false);
        }

        Assert.That(() => this._manager.BotCount, Is.Zero.After(5000, 5));
        await Task.Delay(50).ConfigureAwait(false);
        Assert.That(await this._manager.RespawnDisconnectedAsync(this._world).ConfigureAwait(false), Is.Zero);
    }

    /// <summary>Who is just coming when all have to leave doesn't stay.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task StopWhileComingAsync()
    {
        await this.StoreAsync("alice", isBot: false, slots: 0).ConfigureAwait(false);
        this._world.Servers.Answers[nameof(ILoginServer.TryLoginAsync)] = _ =>
        {
            this._accounts.Add("alice");
            this._manager.StopAllAsync().AsTask().GetAwaiter().GetResult();
            return true;
        };
        Assert.That(await this._manager.SpawnBotAsync(this._world, "alice", null, true).ConfigureAwait(false), Is.False);
        Assert.That((this._manager.BotCount, this._manager.IsActive("alice", 0)), Is.EqualTo((0, false)));
    }

    /// <summary>A bot gets up again after its death, and does what is left to do then.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DeathAsync()
    {
        await this.StoreAsync(Login, 0).ConfigureAwait(false);
        Assert.That(await this._manager.SpawnBotAsync(this._world, Login).ConfigureAwait(false), Is.True);
        var bot = this._manager.Bots.Single();
        await bot.KillInstantlyAsync().ConfigureAwait(false);
        var isAlive = true;
        bot.AddPendingAction(() =>
        {
            isAlive = bot.IsAlive;
            return default;
        });
        await this.TickAsync().ConfigureAwait(false);
        Assert.That((isAlive, this._manager.BotCount), Is.EqualTo((false, 1)));
        for (var i = 0; i < 10; i++)
        {
            await this.TickAsync().ConfigureAwait(false);
        }

        Assert.That(() => bot.IsAlive, Is.True.After(5000, 5));
        Assert.That(this._manager.BotCount, Is.EqualTo(1));
    }

    /// <summary>What is left to do is done in its order. A failure isn't the end, and what an action adds is for the next step.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PendingActionsAsync()
    {
        await this.StoreAsync(Login, 0).ConfigureAwait(false);
        Assert.That(await this._manager.SpawnBotAsync(this._world, Login).ConfigureAwait(false), Is.True);
        var bot = this._manager.Bots.Single();
        var log = new List<int>();
        bot.AddPendingAction(() => throw new InvalidOperationException("no"));
        bot.AddPendingAction(() =>
        {
            log.Add(1);
            bot.AddPendingAction(() =>
            {
                log.Add(3);
                return default;
            });
            return default;
        });
        bot.AddPendingAction(() =>
        {
            log.Add(2);
            return default;
        });
        Assert.That(log, Is.Empty);
        await this.TickAsync().ConfigureAwait(false);
        Assert.That(log, Is.EqualTo(new[] { 1, 2 }));
        await this.TickAsync().ConfigureAwait(false);
        Assert.That(log, Is.EqualTo(new[] { 1, 2, 3 }));
        Assert.That(this._world.Logger.Errors, Has.Count.EqualTo(1));
        this._world.Logger.Errors.Clear();
    }

    /// <summary>After too many failures, a bot stands there until somebody starts it anew.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FaultAsync()
    {
        await this.StoreAsync(Login, 0).ConfigureAwait(false);
        Assert.That(await this._manager.SpawnBotAsync(this._world, Login).ConfigureAwait(false), Is.True);
        var bot = this._manager.Bots.Single();
        var kind = MonsterAttributeTests.CreateDefinition((Stats.Level, 1), (Stats.MaximumHealth, 1_000_000));
        (kind.MoveDelay, kind.RespawnDelay) = (TimeSpan.FromHours(1), TimeSpan.FromHours(1));
        using var monster = new Monster(new Model.MonsterSpawnArea { X1 = 101, X2 = 101, Y1 = 100, Y2 = 100 }, kind, this._world.FirstMap, this._world.Realm, clock: this._world.Clock);
        await monster.SpawnAsync().ConfigureAwait(false);
        this._world.BossRules = new BrokenRules();
        for (var i = 1; i < 20; i++)
        {
            await this.TickAsync().ConfigureAwait(false);
            Assert.That((bot.AwaitsFaultRestart, this._world.Logger.Errors.Count), Is.EqualTo((false, i)));
        }

        this._world.Clock.Advance(500);
        Assert.That(() => bot.AwaitsFaultRestart, Is.True.After(5000, 1));
        await Task.Delay(50).ConfigureAwait(false);
        Assert.That((this._world.Clock.IsWaiting(500), this._manager.BotCount, bot.PlayerState.CurrentState), Is.EqualTo((false, 1, PlayerState.EnteredWorld)));
        this._world.BossRules = BossRules.Instance;
        this._world.Logger.Errors.Clear();
        Assert.That(await this._manager.RestartBotAsync(this._world, bot).ConfigureAwait(false), Is.True);
        Assert.That(this._manager.Bots.Single().AwaitsFaultRestart, Is.False);
    }

    /// <summary>A running game has the bots among its players, and ends them.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GameEndAsync()
    {
        await this.StoreAsync(Login, 0).ConfigureAwait(false);
        this._world.Configuration.Maps.Add((Model.GameMapDefinition)this._world.FirstMap.Definition);
        var game = new ServerGame(this._world, 3, RealmKind.SeasonSix);
        await using var gone = game.ConfigureAwait(false);
        Assert.That(await this._manager.SpawnBotAsync(game, Login).ConfigureAwait(false), Is.True);
        Assert.That(await game.GetPlayersAsync().ConfigureAwait(false), Is.EqualTo(this._manager.Bots));
        Assert.That((game.LoggedInPlayerCount, game.HumanLoggedInPlayerCount), Is.EqualTo((1, 0)));
        await game.DisposeAsync().ConfigureAwait(false);
        Assert.That(() => this._manager.BotCount, Is.Zero.After(5000, 5));
        Assert.That(await this._manager.SpawnBotAsync(game, Login).ConfigureAwait(false), Is.False);
    }

    /// <summary>How bots play.</summary>
    [Test]
    public void Settings()
    {
        var settings = (IMuHelperSettings)BotMuHelperSettings.Instance;
        var values = typeof(IMuHelperSettings).GetProperties().ToDictionary(x => x.Name, x => x.GetValue(settings));
        Assert.That(
            string.Join(' ', values.Where(x => x.Value is > 0).Select(x => $"{x.Key}={x.Value}").Order()),
            Is.EqualTo("HealPartyThresholdPercent=60 HealThresholdPercent=60 HuntingRange=8 MaxSecondsAway=30 ObtainRange=6 PotionThresholdPercent=60"));
        Assert.That(
            string.Join(' ', values.Where(x => x.Value is true).Select(x => x.Key).Order()),
            Is.EqualTo("AutoAcceptAnyone AutoHeal AutoHealParty AutoSelectBestSkill AutoSelectBuffs FallbackBasicAttack OnlyHuntSafeMonsters PickAncient PickExcellent PickJewel PickSelectItems PickUpgradeItems PickZen SupportParty UseHealPotion UseManaPotion UseSelfDefense"));
        Assert.That(settings.ExtraItemNames, Is.Empty);
    }

    /// <summary>Lets the time go on by one step.</summary>
    private async Task TickAsync()
    {
        Assert.That(() => this._world.Clock.IsWaiting(500), Is.True.After(5000, 1));
        this._world.Clock.Advance(500);
        Assert.That(() => this._world.Clock.IsWaiting(500), Is.True.After(5000, 1));
        await Task.Yield();
    }

    private Task StoreAsync(string login, params byte[] slots) => this.StoreAsync(login, true, null, slots);

    private async Task StoreAsync(string login, bool isBot, Action<Character>? change = null, params byte[] slots)
    {
        using var context = this._world.PersistenceContextProvider.CreateNewPlayerContext(this._world.Configuration);
        var account = context.CreateNew<Account>();
        (account.LoginName, account.PasswordHash, account.IsBot) = (login, "-", isBot);
        foreach (var slot in slots)
        {
            var character = this._world.Character();
            (character.Name, character.CharacterSlot, character.Inventory!.Money) = ($"{login}-{slot}", slot, 500);
            change?.Invoke(character);
            account.Characters.Add(character);
        }

        Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.True);
    }

    private async Task<int> GetMoneyAsync(string login)
    {
        using var context = this._world.PersistenceContextProvider.CreateNewPlayerContext(this._world.Configuration);
        return (await context.GetAccountByLoginNameAsync(login).ConfigureAwait(false))!.Characters.Single().Inventory!.Money;
    }

    private sealed class BrokenRules : IBossRules
    {
        public bool IsBoss(MonsterDefinition definition, Monster? monster) => throw new InvalidOperationException("broken");
    }

    private sealed class Gate : IHubFeatureGate
    {
        public bool IsClosed { get; set; }

        public string? Asked { get; set; }

        public bool IsAllowed(string feature)
        {
            this.Asked = feature;
            return !this.IsClosed;
        }
    }
}
