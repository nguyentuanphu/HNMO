// <copyright file="BotMiniGameTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Bots;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlayerActions.MiniGames;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.World;
using HNMO.Interfaces;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests what bots do in mini games.</summary>
[TestFixture]
internal sealed class BotMiniGameTests : MiniGameRunTestBase
{
    private const byte Bag = 20;

    private readonly BotManager _manager = new();
    private readonly OpenRules _rules = new();
    private Model.ItemDefinition _ticket = null!;

    private Model.GameMapDefinition Town => (Model.GameMapDefinition)this.World.FirstMap.Definition;

    /// <summary>Makes bots of level 100 strong.</summary>
    [SetUp]
    public void SetUpBots()
    {
        foreach (var (stat, value) in new[]
        {
            (Stats.MaximumHealth, 1000f), (Stats.MinimumPhysBaseDmg, 100f), (Stats.MaximumPhysBaseDmg, 100f), (Stats.AttackRatePvm, 100000f), (Stats.AttackRatePvp, 100000f),
            (Stats.AttackDamageIncrease, 1f), (Stats.DamageReceiveDecrement, 1f),
        })
        {
            this.World.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(value, ModelBuilder.Stored(stat)) { Id = Guid.NewGuid() });
        }

        this.World.StoredValues.Add((Stats.Level, 100));
        this._rules.AreBotsAllowed = true;
        this.World.Configuration.ItemDropDuration = TimeSpan.FromMinutes(1);
        this.Game = new(this.World.Configuration, this.World.PersistenceContextProvider, this.World.PlugInManager, this.World, RealmKind.SeasonSix, this.World.Clock) { MiniGameRules = this._rules };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(new BotFeaturePlugIn { Configuration = new() });
        this.World.PlugInManager.RegisterPlugIn<IPlayerTalkToNpcPlugIn, BloodCastleArchangelTalkPlugIn>();
        this._ticket = this.AddItem(13, 18);
        foreach (var map in new[] { this.Town, this.World.SecondMap.Definition, this.EventMap }.Where(x => !this.World.Configuration.Maps.Contains(x)))
        {
            this.World.Configuration.Maps.Add(map);
        }
    }

    /// <summary>All bots leave.</summary>
    /// <returns>The task.</returns>
    [TearDown]
    public async Task StopBotsAsync()
    {
        var stopping = this._manager.StopAllAsync().AsTask();
        while (!stopping.IsCompleted)
        {
            this.World.Clock.Advance(100);
            await Task.Delay(2).ConfigureAwait(false);
        }

        await stopping.ConfigureAwait(false);
        Assert.That(this.World.Logger.Errors, Is.Empty);
    }

    /// <summary>A bot goes to the messenger, kills the monsters, the gate and the statue, and brings the weapon to the archangel.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BloodCastleAsync()
    {
        this.AddItem(13, 19).IsQuestItem = true;
        var definition = this.AddGame(MiniGameType.BloodCastle, NpcWindow.BloodCastle);
        this.AddArea(this.EventMap, Npc(232), NpcObjectKind.PassiveNpc, 11, 11);
        this.AddArea(this.EventMap, Npc(84), NpcObjectKind.Monster, 40, 12).SpawnTrigger = SpawnTrigger.OnceAtEventStart;
        this.AddArea(this.EventMap, Npc(84), NpcObjectKind.Monster, 30, 12).SpawnTrigger = SpawnTrigger.OnceAtEventStart;
        var (gate, statue) = (Npc(131), Npc(132));
        var gateArea = this.AddArea(null, gate, NpcObjectKind.Destructible, 55, 12);
        var statueArea = this.AddArea(null, statue, NpcObjectKind.Destructible, 70, 12);
        gateArea.SpawnTrigger = statueArea.SpawnTrigger = SpawnTrigger.ManuallyForEvent;
        definition.ChangeEvents.Add(new Model.MiniGameChangeEvent { Id = Guid.NewGuid(), Index = 0, Target = KillTarget.AnyMonster, NumberOfKills = 2, SpawnArea = gateArea });
        definition.ChangeEvents.Add(new Model.MiniGameChangeEvent { Id = Guid.NewGuid(), Index = 1, Target = KillTarget.Specific, TargetDefinition = gate, NumberOfKills = 1, SpawnArea = statueArea });

        var bot = await this.SpawnAsync().ConfigureAwait(false);
        await this.GiveAsync(bot, this._ticket).ConfigureAwait(false);
        await this.PassUntilAsync(() => bot.CurrentMiniGame is not null, 60).ConfigureAwait(false);
        var game = (HostedMiniGame)bot.CurrentMiniGame!;
        Assert.That(bot.Inventory!.Items, Is.Empty);
        await this.PassUntilAsync(() => game.Map.GetObjects().Contains(bot), 5).ConfigureAwait(false);
        var place = bot.Position;
        await this.PassAsync(20).ConfigureAwait(false);
        Assert.That((game.IsEventRunning, bot.Position), Is.EqualTo((false, place)), "It waits for the beginning.");
        await this.PassUntilAsync(() => game.IsEventRunning, 120).ConfigureAwait(false);
        await this.PassUntilAsync(() => game.Winner == bot, 240).ConfigureAwait(false);

        await this.PassUntilAsync(() => bot.CurrentMiniGame is null && bot.CurrentMap?.Definition == this.World.SecondMap.Definition, 240).ConfigureAwait(false);
        Assert.That(bot.Inventory.Items, Is.Empty);
    }

    /// <summary>When a bot leaves a mini game, it clears its errand cooldown and resumes hunting on another map right away.</summary>
    /// <returns>The task.</returns>
    [Test]
    public Task LeavingMiniGameResumesNavigationAsync()
    {
        return RunAsync().WaitAsync(TimeSpan.FromSeconds(60));

        async Task RunAsync()
        {
            this.AddGame(MiniGameType.DevilSquare, NpcWindow.DevilSquare);
            this.AddArea(this.EventMap, Npc(17, (Stats.MaximumHealth, 1_000_000)), NpcObjectKind.Monster, 40, 12).SpawnTrigger = SpawnTrigger.OnceAtEventStart;
            var bot = await this.SpawnAsync().ConfigureAwait(false);
            await this.GiveAsync(bot, this._ticket).ConfigureAwait(false);
            await this.PassUntilAsync(() => bot.CurrentMiniGame is not null, 180).ConfigureAwait(false);
            var game = bot.CurrentMiniGame!;
            await this.PassUntilAsync(() => game.Map.GetObjects().Contains(bot), 5).ConfigureAwait(false);
            await this.PassAsync(2).ConfigureAwait(false);

            this.World.Configuration.WarpList.Add(new Model.WarpInfo
            {
                Id = Guid.NewGuid(),
                Costs = 0,
                LevelRequirement = 1,
                Gate = HNMO.GameLogic.Tests.Players.PlayerWorld.Gate(this.World.SecondMap, 110, 110, 110, 110),
            });
            var secondArea = new Model.MonsterSpawnArea
            {
                Id = Guid.NewGuid(),
                GameMap = this.World.SecondMap.Definition,
                MonsterDefinition = Npc(84, (Stats.Level, 50), (Stats.MaximumHealth, 1000)),
                X1 = 150,
                Y1 = 150,
                X2 = 150,
                Y2 = 150,
                Quantity = 1,
            };
            secondArea.MonsterDefinition!.IsActive = true;
            secondArea.MonsterDefinition.ObjectKind = NpcObjectKind.Monster;
            this.World.SecondMap.Definition.MonsterSpawns.Add(secondArea);

            Assert.That(await bot.WarpToAsync(HNMO.GameLogic.Tests.Players.PlayerWorld.Gate(this.World.FirstMap, 100, 100, 100, 100)).ConfigureAwait(false), Is.True);
            await bot.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
            await this.PassUntilAsync(() => bot.CurrentMiniGame is null && bot.CurrentMap?.Definition == this.World.SecondMap.Definition && bot.Navigator.Spot is not null, 20).ConfigureAwait(false);
            Assert.That(bot.Navigator.Spot!.Area, Is.SameAs(secondArea));

            Assert.That(await game.TryEnterAsync(bot).ConfigureAwait(false), Is.EqualTo(EnterResult.Success));
            Assert.That(await bot.WarpToAsync(game.Definition.Entrance!).ConfigureAwait(false), Is.True);
            await bot.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
            await this.PassUntilAsync(() => bot.CurrentMiniGame == game && bot.Navigator.Spot is null, 10).ConfigureAwait(false);
        }
    }

    /// <summary>In Devil Square a bot goes to the largest pack. If there is no way, it takes another one.</summary>
    /// <param name="isClosed">Whether there are walls around the largest pack.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task DevilSquareAsync(bool isClosed)
    {
        this.AddGame(MiniGameType.DevilSquare, NpcWindow.DevilSquare);
        var (small, large) = (Npc(17), Npc(18, (Stats.MaximumHealth, 1_000_000)));
        small.Attributes.First(x => x.AttributeDefinition == Stats.MaximumHealth).Value = 1_000_000;
        var smallArea = this.AddArea(this.EventMap, small, NpcObjectKind.Monster, 30, 12);
        var largeArea = this.AddArea(this.EventMap, large, NpcObjectKind.Monster, 70, 12);
        (largeArea.X2, largeArea.Quantity) = (72, 3);
        smallArea.SpawnTrigger = largeArea.SpawnTrigger = SpawnTrigger.OnceAtEventStart;
        if (isClosed)
        {
            for (var i = 0; i <= 20; i++)
            {
                foreach (var (x, y) in new[] { (60 + i, 2), (60 + i, 22), (60, 2 + i), (80, 2 + i) })
                {
                    this.EventMap.TerrainData![3 + (y * 256) + x] = 4;
                }
            }
        }

        var bot = await this.SpawnAsync().ConfigureAwait(false);
        await this.GiveAsync(bot, this._ticket).ConfigureAwait(false);
        await this.PassUntilAsync(() => bot.CurrentMiniGame is { IsEventRunning: true }, 180).ConfigureAwait(false);
        var expected = isClosed ? new Point(30, 12) : new(71, 12);
        await this.PassUntilAsync(() => MovementHandler.GetDistance(bot.Position, expected) <= 5, 90).ConfigureAwait(false);
        await this.PassUntilAsync(() => bot.CurrentMap!.GetObjects().OfType<Monster>().Any(x => x.CurrentHealth < 1_000_000), 20).ConfigureAwait(false);
        Assert.That(bot.CurrentMap!.GetObjects().OfType<Monster>().Where(x => x.CurrentHealth < 1_000_000).Select(x => x.Definition), Is.All.EqualTo(isClosed ? small : large));
    }

    /// <summary>In Chaos Castle, which a bot enters from anywhere, it fights against the nearest player or monster.</summary>
    /// <param name="column">The column of the player.</param>
    /// <param name="isPlayerFirst">Whether the player is nearer than the monster.</param>
    /// <returns>The task.</returns>
    [TestCase(25, true)]
    [TestCase(45, false)]
    public async Task ChaosCastleAsync(byte column, bool isPlayerFirst)
    {
        var definition = this.AddGame(MiniGameType.ChaosCastle, null);
        definition.MapCreationPolicy = MiniGameMapCreationPolicy.Shared;
        this.AddArea(this.EventMap, Npc(162, (Stats.MaximumHealth, 1_000_000)), NpcObjectKind.Monster, 35, 12).SpawnTrigger = SpawnTrigger.Automatic;
        var bot = await this.SpawnAsync().ConfigureAwait(false);
        await this.GiveAsync(bot, this._ticket).ConfigureAwait(false);
        await this.PassAsync(40).ConfigureAwait(false);
        Assert.That(bot.CurrentMiniGame, Is.Null, "It's not open.");
        var (player, _, game) = await this.JoinAsync(definition, "Human").ConfigureAwait(false);
        await this.PassUntilAsync(() => bot.CurrentMiniGame == game, 35).ConfigureAwait(false);
        player.Attributes![Stats.CurrentHealth] = 1000;
        await player.MoveAsync(new(column, 12)).ConfigureAwait(false);
        Assert.That(game.Map.GetObjects().OfType<Monster>().Count(), Is.EqualTo(1), "A bot which sees no monster yet would go for the player.");
        await this.PassUntilAsync(() => game.IsEventRunning, 180).ConfigureAwait(false);
        await player.MoveAsync(new(column, 12)).ConfigureAwait(false);
        await this.PassUntilAsync(IsHurt, 60).ConfigureAwait(false);
        Assert.That(player.Attributes[Stats.CurrentHealth] < 1000, Is.EqualTo(isPlayerFirst));

        bool IsHurt() => player.Attributes[Stats.CurrentHealth] < 1000 || game.Map.GetObjects().OfType<Monster>().Any(x => x.CurrentHealth < 1_000_000);
    }

    /// <summary>What a bot needs to enter.</summary>
    /// <param name="problem">What is wrong.</param>
    /// <param name="isExpected">Whether it can enter.</param>
    /// <returns>The task.</returns>
    [TestCase(null, true)]
    [TestCase("rules", false)]
    [TestCase("ticket", false)]
    [TestCase("ticket level", false)]
    [TestCase("no ticket needed", true)]
    [TestCase("low", false)]
    [TestCase("high", false)]
    [TestCase("lowest", true)]
    [TestCase("highest", true)]
    [TestCase("master", false)]
    [TestCase("money", false)]
    [TestCase("enough money", true)]
    [TestCase("outlaw", false)]
    [TestCase("welcome outlaw", true)]
    [TestCase("inactive", false)]
    [TestCase("closed", false)]
    [TestCase("other event", false)]
    public async Task ConditionsAsync(string? problem, bool isExpected)
    {
        var definition = this.AddGame(MiniGameType.ChaosCastle, null);
        var bot = await this.SpawnAsync().ConfigureAwait(false);
        Assert.That(bot.TryAddMoney(1000), Is.True);
        if (problem is not ("ticket" or "no ticket needed"))
        {
            await this.GiveAsync(bot, this._ticket).ConfigureAwait(false);
        }

        switch (problem)
        {
            case "rules":
                this._rules.AreBotsAllowed = false;
                break;
            case "no ticket needed":
                definition.TicketItem = null;
                break;
            case "ticket level":
                definition.TicketItemLevel = 1;
                break;
            case "low" or "lowest":
                definition.MinimumCharacterLevel = problem == "low" ? 101 : 100;
                break;
            case "high" or "highest":
                definition.MaximumCharacterLevel = problem == "high" ? 99 : 100;
                break;
            case "master":
                definition.RequiresMasterClass = true;
                break;
            case "money" or "enough money":
                definition.EntranceFee = problem == "money" ? 1001 : 1000;
                break;
            case "outlaw" or "welcome outlaw":
                bot.SelectedCharacter!.State = HeroState.PlayerKillWarning;
                definition.ArePlayerKillersAllowedToEnter = problem != "outlaw";
                break;
            case "inactive":
                definition.IsActive = false;
                break;
            case "closed":
                definition.MapCreationPolicy = MiniGameMapCreationPolicy.Shared;
                break;
            case "other event":
                definition.Type = MiniGameType.IllusionTemple;
                break;
            default:
                break;
        }

        var handler = new BotMiniGameHandler();
        await handler.LookAsync(bot).ConfigureAwait(false);
        Assert.That((handler.CanEnterAtOnce, handler.IsNeeded(bot)), Is.EqualTo((isExpected, false)));
    }

    /// <summary>The highest level counts, and the NPC has to be the one of the event.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ChoiceAsync()
    {
        this.AddGame(MiniGameType.DevilSquare, null);
        this.AddGame(MiniGameType.BloodCastle, null).GameLevel = 2;
        this.AddGame(MiniGameType.ChaosCastle, null);
        var bot = await this.SpawnAsync().ConfigureAwait(false);
        await this.GiveAsync(bot, this._ticket).ConfigureAwait(false);
        var handler = new BotMiniGameHandler();
        var (castle, square) = (Npc(1), Npc(2));
        (castle.NpcWindow, square.NpcWindow) = (NpcWindow.BloodCastle, NpcWindow.DevilSquare);
        Assert.That((handler.IsNeeded(bot), handler.GetUse(bot, castle)), Is.EqualTo((false, 0)));
        await handler.LookAsync(bot).ConfigureAwait(false);
        Assert.That((handler.CanEnterAtOnce, handler.IsNeeded(bot), handler.GetUse(bot, castle), handler.GetUse(bot, square)), Is.EqualTo((false, true, 1, 0)));
    }

    /// <summary>As long as the rules don't allow it, a bot with a ticket stays where it hunts and isn't let in.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ClosedForBotsAsync()
    {
        this._rules.AreBotsAllowed = false;
        var definition = this.AddGame(MiniGameType.ChaosCastle, null);
        var bot = await this.SpawnAsync().ConfigureAwait(false);
        await this.GiveAsync(bot, this._ticket).ConfigureAwait(false);
        await this.PassAsync(40).ConfigureAwait(false);
        var game = await this.Game.MiniGames.GetOrCreateAsync(definition, bot).ConfigureAwait(false);
        Assert.That(await game!.TryEnterAsync(bot).ConfigureAwait(false), Is.EqualTo(EnterResult.Failed));
        Assert.That((bot.CurrentMiniGame, bot.Inventory!.Items.Count()), Is.EqualTo(((MiniGameContext?)null, 1)));
    }

    private Model.ItemDefinition AddItem(byte group, short number)
    {
        var result = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = group, Number = number, Name = "Item", Width = 1, Height = 1, Durability = 1, IsActive = true, MaximumItemLevel = 15 };
        this.World.Configuration.Items.Add(result);
        return result;
    }

    private Model.MiniGameDefinition AddGame(MiniGameType type, NpcWindow? window)
    {
        var result = this.Define(type, x => x.TicketItem = this._ticket);
        this.World.Configuration.MiniGameDefinitions.Add(result);
        if (window is { } entrance)
        {
            var npc = Npc(233);
            npc.NpcWindow = entrance;
            this.AddArea(this.Town, npc, NpcObjectKind.PassiveNpc, 115, 100);
        }

        return result;
    }

    private Model.MonsterSpawnArea AddArea(Model.GameMapDefinition? map, Model.MonsterDefinition kind, NpcObjectKind objectKind, byte x, byte y)
    {
        (kind.ObjectKind, kind.IsActive) = (objectKind, true);
        var result = new Model.MonsterSpawnArea { Id = Guid.NewGuid(), GameMap = map ?? this.EventMap, MonsterDefinition = kind, X1 = x, X2 = x, Y1 = y, Y2 = y, Quantity = 1 };
        map?.MonsterSpawns.Add(result);
        return result;
    }

    private async Task GiveAsync(BotPlayer bot, Model.ItemDefinition kind)
    {
        var item = ModelBuilder.Item(kind);
        item.Durability = 1;
        Assert.That(await bot.Inventory!.AddItemAsync(Bag, item).ConfigureAwait(false), Is.True);
    }

    private async Task<BotPlayer> SpawnAsync()
    {
        using (var context = this.World.PersistenceContextProvider.CreateNewPlayerContext(this.World.Configuration))
        {
            var account = context.CreateNew<Account>();
            (account.LoginName, account.PasswordHash, account.IsBot) = ("bot0001", "-", true);
            var character = this.World.Character();
            (character.Name, character.CurrentMap) = ("Robot", this.Town);
            account.Characters.Add(character);
            Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.True);
        }

        Assert.That(await this._manager.SpawnBotAsync(this.Game, "bot0001").ConfigureAwait(false), Is.True);
        return this._manager.Bots.Single();
    }

    private async Task PassAsync(int seconds)
    {
        for (var i = 0; i < seconds * 10; i++)
        {
            this.World.Clock.Advance(100);
            await YieldTickAsync(i).ConfigureAwait(false);
        }
    }

    private async Task PassUntilAsync(Func<bool> isDone, int seconds)
    {
        for (var i = 0; i < seconds * 10 && !isDone(); i++)
        {
            this.World.Clock.Advance(100);
            await YieldTickAsync(i).ConfigureAwait(false);
        }

        Assert.That(isDone(), Is.True, string.Join(", ", this._manager.Bots.Select(x => $"{x.CurrentMap?.Definition.Number}: {x.Position} alive {x.IsAlive} in {x.CurrentMiniGame?.State} origin {x.HuntingOrigin} state {x.PlayerState.CurrentState}")) + " Errors: " + string.Join(", ", this.World.Logger.Errors));
    }

    private static async Task YieldTickAsync(int tick)
    {
        // On Windows, Task.Delay(2) rounds up to the 15.6 ms timer tick; sleeping every virtual second keeps background work drained without turning long mini-game waits into 35s+ wall time.
        if (tick % 10 == 0)
        {
            await Task.Delay(2).ConfigureAwait(false);
        }
        else
        {
            await Task.Yield();
        }
    }

    private sealed class OpenRules : IMiniGameRules
    {
        public bool AreBotsAllowed { get; set; } = true;

        public bool IsMiniGameAllowed(RealmKind realm, MiniGameDefinition definition) => true;

        public Item? FindFreeTicket(Player player, MiniGameDefinition miniGameDefinition, byte ticketInventoryIndex) => null;

        public ValueTask<RewardCaseResult> KeepRewardAsync(Player player, Item item, MiniGameType source, int days) => new(RewardCaseResult.Refused);
    }
}
