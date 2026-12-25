// <copyright file="GameServerAdministrationTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Administration;

using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.Social;
using HNMO.GameLogic.Tests.World;
using HNMO.Interfaces;
using HNMO.Persistence;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for <see cref="GameServerAdministration"/> and what it uses.</summary>
[TestFixture]
internal sealed class GameServerAdministrationTests : MiniGameRunTestBase
{
    private readonly TestChatRules _rules = new();
    private GameServerAdministration _administration = null!;
    private Model.ItemDefinition _sword = null!;

    /// <summary>Makes the game with an item and an effect.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task SetUpAdministrationAsync()
    {
        this._rules.Log.Clear();
        this._rules.WhileGranting = null;
        await this.Game.DisposeAsync().ConfigureAwait(false);
        this.World.StoredValues.Add((Stats.Level, 50));
        this.World.StoredValues.Add((Stats.MasterLevel, 3));
        this.Game = new(this.World.Configuration, this.World.PersistenceContextProvider, this.World.PlugInManager, this.World, RealmKind.SeasonSix, this.World.Clock)
        {
            ChatRules = this._rules,
            ServerTimeZone = TimeZoneInfo.Utc,
        };
        this._administration = new(this.Game);
        foreach (var map in new[] { this.World.FirstMap, this.World.SecondMap }.Select(x => x.Definition).Where(x => !this.World.Configuration.Maps.Contains(x)))
        {
            this.World.Configuration.Maps.Add(map);
        }

        this._sword = ModelBuilder.Definition(0, 1);
        (this._sword.Group, this._sword.Number, this._sword.Name, this._sword.Width, this._sword.Height, this._sword.Durability, this._sword.MaximumItemLevel) = (0, 3, "Sword", 1, 1, 20, 11);
        this._sword.QualifiedCharacters.Add(this.World.Class);
        this._sword.Skill = new Model.Skill { Id = Guid.NewGuid(), Number = 20, Name = "Lunge" };
        this._sword.PossibleItemOptions.Add(ModelBuilder.Options(ModelBuilder.Option(ItemOptionTypes.Luck)));
        this._sword.PossibleItemOptions.Add(ModelBuilder.Options(ModelBuilder.Option(ItemOptionTypes.Option, null, 0, (1, null), (2, null))));
        this.World.Configuration.Items.Add(this._sword);

        var effect = new Model.MagicEffectDefinition { Id = Guid.NewGuid(), Number = 7, Name = "Strong", InformObservers = true, Chance = ModelBuilder.PowerUp(Stats.DefenseBase, 0).Boost };
        effect.PowerUpDefinitions.Add(ModelBuilder.PowerUp(Stats.DefenseBase, 30));
        this.World.Configuration.MagicEffects.Add(effect);
    }

    /// <summary>Everybody in the game is listed, by name, and also in parts.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ListPlayersAsync()
    {
        var bob = await this.EnterAsync("bob").ConfigureAwait(false);
        var alice = await this.EnterAsync("Alice").ConfigureAwait(false);
        var carol = await this.EnterAsync("Carol").ConfigureAwait(false);
        Assert.That(this.Game.TryAddPlayer(new Player(this.Game, new PlayerViews())), Is.True, "Nobody lists who has no character yet.");
        await this.EnterAsync(new OfflinePlayer(this.Game), "Helper").ConfigureAwait(false);
        Assert.That(await this._administration.GetPlayerAsync("Helper", default).ConfigureAwait(false), Is.Null, "Nobody plays with a client there.");
        alice.SelectedCharacter!.CharacterStatus = CharacterStatus.GameMaster;
        carol.Account!.State = AccountState.GameMasterInvisible;
        bob.GuildStatus = new GuildMemberStatus(5, GuildPosition.NormalMember);

        var all = await this._administration.GetPlayerSnapshotAsync(default).ConfigureAwait(false);
        Assert.That(all.Select(x => (x.Character, x.Privileged, x.GuildId)), Is.EqualTo(new[] { ("Alice", true, (uint?)null), ("bob", false, 5u), ("Carol", true, null) }));
        var expected = new LivePlayerInfo(bob.SelectedCharacter!.GetId(), "login", "bob", 0, bob.Position.X, bob.Position.Y, 50, 3, 5, false);
        Assert.That(all[1], Is.EqualTo(expected));
        Assert.That(await this._administration.GetPlayerAsync("BOB", default).ConfigureAwait(false), Is.EqualTo(expected));
        Assert.That(await this._administration.GetPlayerAsync("Dave", default).ConfigureAwait(false), Is.Null);

        await GoAsync(carol, this.World.SecondMap.Definition).ConfigureAwait(false);
        Assert.That(await PageAsync(null, null, 0, 100).ConfigureAwait(false), Is.EqualTo("Alice bob Carol/3"));
        Assert.That(await PageAsync(null, null, 1, 1).ConfigureAwait(false), Is.EqualTo("bob/3"));
        Assert.That(await PageAsync(0, null, 0, 100).ConfigureAwait(false), Is.EqualTo("Alice bob/2"));
        Assert.That(await PageAsync(1, null, 0, 100).ConfigureAwait(false), Is.EqualTo("Carol/1"));
        Assert.That(await PageAsync(null, 5, 0, 100).ConfigureAwait(false), Is.EqualTo("bob/1"));
        Assert.That(await PageAsync(1, 5, 0, 100).ConfigureAwait(false), Is.EqualTo("/0"));

        await bob.DisconnectAsync().ConfigureAwait(false);
        Assert.That(await this._administration.GetPlayerAsync("bob", default).ConfigureAwait(false), Is.Null);

        async Task<string> PageAsync(int? map, int? guild, int offset, int limit)
        {
            var page = await this._administration.GetPlayersAsync((ushort?)map, (uint?)guild, offset, limit, default).ConfigureAwait(false);
            return $"{string.Join(' ', page.Items.Select(x => x.Character))}/{page.Total}";
        }
    }

    /// <summary>A page has at most 100 players.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PageLimitAsync()
    {
        for (var i = 0; i < 102; i++)
        {
            await this.EnterAsync($"Player{i}").ConfigureAwait(false);
        }

        var page = await this._administration.GetPlayersAsync(null, null, 0, 1000, default).ConfigureAwait(false);
        Assert.That((page.Items.Count, page.Total), Is.EqualTo((100, 102)));
    }

    /// <summary>The levels change within their limits.</summary>
    /// <param name="level">The new level.</param>
    /// <param name="master">Whether it's the master level.</param>
    /// <param name="error">The expected error.</param>
    /// <returns>The task.</returns>
    [TestCase(1, false, null)]
    [TestCase(400, false, null)]
    [TestCase(200, true, null)]
    [TestCase(0, false, "The level has to be between 1 and 400.")]
    [TestCase(401, false, "The level has to be between 1 and 400.")]
    [TestCase(201, true, "The level has to be between 1 and 200.")]
    public async Task SetLevelAsync(int level, bool master, string? error)
    {
        var player = await this.EnterAsync().ConfigureAwait(false);
        var result = await this._administration.SetLevelAsync("tester", player.SelectedCharacter!.GetId(), level, master, default).ConfigureAwait(false);
        Assert.That(result, Is.EqualTo(new GameServerAdminResult(error is null, error)));
        var expected = error is not null ? (50, 3) : master ? (50, level) : (level, 3);
        Assert.That(((int)player.Attributes![Stats.Level], (int)player.Attributes[Stats.MasterLevel]), Is.EqualTo(expected));
    }

    /// <summary>Nothing happens to another character with the same name, or to somebody who has left.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WrongCharacterAsync()
    {
        var player = await this.EnterAsync().ConfigureAwait(false);
        var id = player.SelectedCharacter!.GetId();
        var missing = new GameServerAdminResult(false, "The character isn't in the game.");
        Assert.That(await this._administration.SetLevelAsync("Tester", Guid.NewGuid(), 60, false, default).ConfigureAwait(false), Is.EqualTo(missing));
        Assert.That(await this._administration.SetLevelAsync("Other", id, 60, false, default).ConfigureAwait(false), Is.EqualTo(missing));
        Assert.That(player.Attributes![Stats.Level], Is.EqualTo(50));

        await player.DisconnectAsync().ConfigureAwait(false);
        Assert.That(await this._administration.SetLevelAsync("Tester", id, 60, false, default).ConfigureAwait(false), Is.EqualTo(missing));
        Assert.That(await GameMasterActions.SetLevelAsync(player, 60, false).ConfigureAwait(false), Is.EqualTo(missing));
        Assert.That(await GameMasterActions.TeleportAsync(player, 1, 20, 30).ConfigureAwait(false), Is.EqualTo(missing));
        Assert.That(await GameMasterActions.GiveItemAsync(player, new(0, 3)).ConfigureAwait(false), Is.EqualTo(missing));
        Assert.That(await GameMasterActions.ApplyBuffAsync(player, 7, 60).ConfigureAwait(false), Is.EqualTo(missing));
        Assert.That(await GameMasterActions.ClearBuffsAsync(player).ConfigureAwait(false), Is.EqualTo(missing));
    }

    /// <summary>A player goes to a free tile of a map which exists.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TeleportAsync()
    {
        var player = await this.EnterAsync().ConfigureAwait(false);
        var id = player.SelectedCharacter!.GetId();
        Assert.That(await this._administration.TeleportAsync("Tester", id, 99, 20, 30, default).ConfigureAwait(false), Is.EqualTo(new GameServerAdminResult(false, "The map isn't available.")));
        Assert.That(await this._administration.TeleportAsync("Tester", id, 1, 50, 30, default).ConfigureAwait(false), Is.EqualTo(new GameServerAdminResult(false, "The player can't go there now.")));
        Assert.That(player.CurrentMap!.Definition.Number, Is.Zero);

        Assert.That(await this._administration.TeleportAsync("Tester", id, 1, 20, 30, default).ConfigureAwait(false), Is.EqualTo(GameServerAdminResult.Success));
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That((player.CurrentMap!.Definition.Number, player.Position), Is.EqualTo(((short)1, new HNMO.Pathfinding.Point(20, 30))));
    }

    /// <summary>An item comes into the bag, and it's written down who gave it.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GiveItemAsync()
    {
        var player = await this.EnterAsync().ConfigureAwait(false);
        var id = player.SelectedCharacter!.GetId();
        ((PlayerViews)player.ViewPlugIns).TakeLog();
        var wish = new ItemSpecification(0, 3, 9, true, true, 2) { GrantedBy = "Boss", GrantReason = "prize", Bound = true };
        Assert.That(await this._administration.GiveItemAsync("Tester", id, wish, default).ConfigureAwait(false), Is.EqualTo(GameServerAdminResult.Success));
        var item = player.Inventory!.Items.Single();
        Assert.That((item.Level, item.HasSkill, item.ItemSlot, item.ItemOptions.Count, item.Durability), Is.EqualTo(((byte)9, true, (byte)12, 2, this.Game.ItemPrices.GetMaximumDurability(item))));
        Assert.That(this._rules.Log, Is.EqualTo(new[] { "granted Tester True False Boss prize True" }));

        Assert.That(await this._administration.GiveItemAsync("Tester", id, new(0, 4), default).ConfigureAwait(false), Is.EqualTo(new GameServerAdminResult(false, "The item doesn't exist.")));
        Assert.That(await this._administration.GiveItemAsync("Tester", id, new(0, 3, 12), default).ConfigureAwait(false), Is.EqualTo(new GameServerAdminResult(false, "The item can't have these values.")));
        while (player.Inventory.CheckInvSpace(item) is not null)
        {
            Assert.That((await this._administration.GiveItemAsync("Tester", id, new(0, 3), default).ConfigureAwait(false)).Succeeded, Is.True);
        }

        var count = player.Inventory.Items.Count();
        Assert.That(await this._administration.GiveItemAsync("Tester", id, new(0, 3), default).ConfigureAwait(false), Is.EqualTo(new GameServerAdminResult(false, "The bag has no room for this item.")));
        Assert.That((player.Inventory.Items.Count(), this._rules.Log.Count), Is.EqualTo((count, count)));
        Assert.That(this._rules.Log[^1], Is.EqualTo("granted Tester True False unknown  "));
        Assert.That(player.Inventory.Items.Select(x => x.Serial), Is.Unique.And.All.Not.Null);
        this._sword.IsActive = false;
        Assert.That(await this._administration.GiveItemAsync("Tester", id, new(0, 3), default).ConfigureAwait(false), Is.EqualTo(new GameServerAdminResult(false, "The item doesn't exist.")));
    }

    /// <summary>The item is stored exactly once. Nothing stays of it if its place was taken while it was written down, or if that failed.</summary>
    /// <param name="problem">What happens meanwhile.</param>
    /// <returns>The task.</returns>
    [TestCase(null)]
    [TestCase("full")]
    [TestCase("failure")]
    public async Task GivenItemIsStoredAsync(string? problem)
    {
        var player = await this.EnterAsync().ConfigureAwait(false);
        Item? given = null;
        this._rules.WhileGranting = async (receiver, item) =>
        {
            given = item;
            while (problem == "full" && receiver.Inventory!.CheckInvSpace(item) is not null)
            {
                Assert.That(await receiver.Inventory.AddItemAsync(ModelBuilder.Item(this._sword)).ConfigureAwait(false), Is.True);
            }

            if (problem == "failure")
            {
                throw new InvalidOperationException("no");
            }
        };
        var result = this._administration.GiveItemAsync("Tester", player.SelectedCharacter!.GetId(), new(0, 3), default);
        if (problem == "failure")
        {
            Assert.That(async () => await result.ConfigureAwait(false), Throws.InvalidOperationException);
        }
        else
        {
            Assert.That(await result.ConfigureAwait(false), Is.EqualTo(new GameServerAdminResult(problem is null, problem is null ? null : "The bag has no room for this item.")));
        }

        Assert.That(player.Inventory!.Items.Contains(given), Is.EqualTo(problem is null));
        Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);
        using var context = this.World.PersistenceContextProvider.CreateNewPlayerContext(this.World.Configuration);
        Assert.That(await context.GetByIdAsync<Item>(given!.GetId()).ConfigureAwait(false), problem is null ? Is.Not.Null : Is.Null);
    }

    /// <summary>Only what the kind of item can have is possible.</summary>
    /// <param name="level">The level.</param>
    /// <param name="skill">Whether it has the skill.</param>
    /// <param name="luck">Whether it has luck.</param>
    /// <param name="option">The level of the option.</param>
    /// <param name="ancient">The ancient set.</param>
    /// <param name="ofSword">Whether the sword can be like that.</param>
    /// <param name="ofRing">Whether a plain item can be like that.</param>
    [TestCase(0, false, false, 0, 0, true, true)]
    [TestCase(11, false, false, 0, 0, true, false)]
    [TestCase(12, false, false, 0, 0, false, false)]
    [TestCase(0, true, false, 0, 0, true, false)]
    [TestCase(0, false, true, 0, 0, true, false)]
    [TestCase(0, false, false, 2, 0, true, false)]
    [TestCase(0, false, false, 3, 0, false, false)]
    [TestCase(0, false, false, 0, 1, false, false)]
    public void ValidItems(int level, bool skill, bool luck, int option, int ancient, bool ofSword, bool ofRing)
    {
        var ring = ModelBuilder.Definition(10);
        (ring.Group, ring.Number, ring.MaximumItemLevel) = (13, 8, 4);
        var wish = new ItemSpecification(0, 3, (byte)level, skill, luck, (byte)option, 0, (byte)ancient);
        Assert.That((GameMasterItemFactory.IsValid(this._sword, wish), GameMasterItemFactory.IsValid(ring, wish)), Is.EqualTo((ofSword, ofRing)));
    }

    /// <summary>The factory makes a whole item, but only one piece of a stack.</summary>
    [Test]
    public void CreateItem()
    {
        var item = GameMasterItemFactory.CreateItem(this._sword, new(0, 3, 5, true, true, 1));
        Assert.That((item.Definition, item.Level, item.HasSkill, item.Durability), Is.EqualTo(((ItemDefinition)this._sword, (byte)5, true, 20d)));
        Assert.That(item.ItemOptions.Select(x => (x.ItemOption!.OptionType!.Id, x.Level)), Is.EqualTo(new[] { (ItemOptionTypes.Luck.Id, 0), (ItemOptionTypes.Option.Id, 1) }));

        var jewel = ModelBuilder.Definition();
        (jewel.Group, jewel.Number, jewel.Durability) = (14, 13, 30);
        Assert.That(GameMasterItemFactory.CreateItem(jewel, new(14, 13)).Durability, Is.EqualTo(1));
    }

    /// <summary>An effect lasts as long as the administrator says, whatever its chance and time are.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BuffsAsync()
    {
        var player = await this.EnterAsync().ConfigureAwait(false);
        var id = player.SelectedCharacter!.GetId();
        var defense = player.Attributes![Stats.DefenseBase];
        Assert.That(await BuffAsync(8, 60).ConfigureAwait(false), Is.EqualTo("The effect doesn't exist."));
        Assert.That(await BuffAsync(7, 9).ConfigureAwait(false), Is.EqualTo("The duration has to be between 10 and 86400 seconds."));
        Assert.That(await BuffAsync(7, 86_401).ConfigureAwait(false), Is.EqualTo("The duration has to be between 10 and 86400 seconds."));
        this.World.Configuration.MagicEffects.Add(new Model.MagicEffectDefinition { Id = Guid.NewGuid(), Number = 9 });
        this.World.Configuration.MagicEffects.Add(new Model.MagicEffectDefinition { Id = Guid.NewGuid(), Number = 256 });
        Assert.That(await BuffAsync(9, 60).ConfigureAwait(false), Is.EqualTo("The effect changes nothing. Choose another one."));
        Assert.That(await BuffAsync(256, 60).ConfigureAwait(false), Is.EqualTo("The effect doesn't exist."));
        Assert.That(player.MagicEffectList.ActiveEffects, Is.Empty);

        Assert.That(await BuffAsync(7, 86_400).ConfigureAwait(false), Is.Null);
        Assert.That(await BuffAsync(7, 10).ConfigureAwait(false), Is.Null);
        Assert.That(player.MagicEffectList.ActiveEffects.Select(x => (x.Id, x.Duration)), Is.EqualTo(new[] { ((short)7, TimeSpan.FromSeconds(10)) }));
        Assert.That(player.Attributes[Stats.DefenseBase], Is.EqualTo(defense + 30));

        var endless = new MagicEffect(new() { Number = 11 }, Timeout.InfiniteTimeSpan, []);
        await player.MagicEffectList.AddEffectAsync(endless).ConfigureAwait(false);
        Assert.That(await this._administration.ClearBuffsAsync("Tester", id, default).ConfigureAwait(false), Is.EqualTo(GameServerAdminResult.Success));
        Assert.That((player.MagicEffectList.ActiveEffects.Single(), player.Attributes[Stats.DefenseBase]), Is.EqualTo((endless, defense)));

        await player.KillInstantlyAsync().ConfigureAwait(false);
        Assert.That(await BuffAsync(7, 60).ConfigureAwait(false), Is.EqualTo("The character is dead."));

        async Task<string?> BuffAsync(short number, int seconds)
        {
            var result = await this._administration.ApplyBuffAsync("Tester", id, number, seconds, default).ConfigureAwait(false);
            Assert.That(result.Succeeded, Is.EqualTo(result.Error is null));
            return result.Error;
        }
    }

    /// <summary>The events are listed, and start only as the administrator has seen them.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EventsAsync()
    {
        Assert.That(await this._administration.GetEventsAsync(default).ConfigureAwait(false), Is.Empty);
        var square = new DevilSquareStartPlugIn { Configuration = DevilSquareStartConfiguration.Default };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IPeriodicMiniGameStartPlugIn>(new ChaosCastleStartPlugIn());
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IPeriodicMiniGameStartPlugIn>(square);
        this.World.Configuration.MiniGameDefinitions.Add(this.Define(MiniGameType.DevilSquare, x => (x.MapCreationPolicy, x.EnterDuration) = (MiniGameMapCreationPolicy.Shared, TimeSpan.FromMinutes(3))));

        // Seven minutes later nothing begins by the timetable.
        this.World.Clock.Advance(7 * Minute);
        await TickAsync().ConfigureAwait(false);
        var events = await this._administration.GetEventsAsync(default).ConfigureAwait(false);
        var next = square.GetNextStartUtc(this.World.Clock.UtcNow, TimeZoneInfo.Utc) - this.World.Clock.UtcNow;
        Assert.That(next, Is.Not.Null);
        Assert.That(events, Is.EquivalentTo(new[]
        {
            new LiveEventInfo("DevilSquare", string.Empty, true, false, next),
            new LiveEventInfo("ChaosCastle", string.Empty, false, false, null),
        }).Using<LiveEventInfo>((x, y) => x with { Name = string.Empty } == y with { Name = string.Empty }));
        Assert.That(events.Select(x => x.Name), Has.All.Not.Empty.And.All.Not.Contains("PlugIn"));
        var seen = events.Single(x => x.Type == "DevilSquare");

        Assert.That(await StartAsync("Nothing", false, seen).ConfigureAwait(false), Is.EqualTo("The event doesn't exist."));
        Assert.That(await StartAsync("3", false, seen).ConfigureAwait(false), Is.EqualTo("The event doesn't exist."));
        Assert.That(await StartAsync("ChaosCastle", false, events.Single(x => x.Type == "ChaosCastle")).ConfigureAwait(false), Is.EqualTo("The event can't be started on this server."));
        Assert.That(await StartAsync("DevilSquare", false, seen with { Active = true }).ConfigureAwait(false), Is.EqualTo("The event has changed meanwhile. Ask for a new preview."));
        Assert.That(await StartAsync("DevilSquare", false, seen with { Enabled = false }).ConfigureAwait(false), Is.EqualTo("The event has changed meanwhile. Ask for a new preview."));
        Assert.That(await StartAsync("DevilSquare", false, seen with { Type = "ChaosCastle" }).ConfigureAwait(false), Is.EqualTo("The event has changed meanwhile. Ask for a new preview."));
        await TickAsync().ConfigureAwait(false);
        Assert.That(square.IsEventActive(this.Game), Is.False);

        Assert.That(await StartAsync("DevilSquare", false, seen).ConfigureAwait(false), Is.Null);
        await TickAsync().ConfigureAwait(false);
        var first = this.Game.MiniGames.GetRunningMiniGames(MiniGameType.DevilSquare).Single();
        await this.JoinAsync(first.Definition).ConfigureAwait(false);
        var running = (await this._administration.GetEventsAsync(default).ConfigureAwait(false)).Single(x => x.Type == "DevilSquare");
        Assert.That((running.Active, running.Participants), Is.EqualTo((true, 1)));
        Assert.That(await StartAsync("DevilSquare", true, seen).ConfigureAwait(false), Is.EqualTo("The event has changed meanwhile. Ask for a new preview."));
        Assert.That(await StartAsync("DevilSquare", false, running).ConfigureAwait(false), Is.EqualTo("The event is already running."));
        Assert.That(await StartAsync("DevilSquare", true, running with { Participants = 0 }).ConfigureAwait(false), Is.EqualTo("The event has changed meanwhile. Ask for a new preview."));
        Assert.That(first.State, Is.Not.EqualTo(MiniGameState.Disposed));

        Assert.That(await StartAsync("DevilSquare", true, running).ConfigureAwait(false), Is.Null);
        Assert.That(first.State, Is.EqualTo(MiniGameState.Disposed));
        await TickAsync().ConfigureAwait(false);
        Assert.That(this.Game.MiniGames.GetRunningMiniGames(MiniGameType.DevilSquare).Single(), Is.Not.SameAs(first));

        async Task<string?> StartAsync(string type, bool restart, LiveEventInfo expected)
            => (await this._administration.StartEventAsync(type, restart, expected, default).ConfigureAwait(false)).Error;

        async Task TickAsync()
        {
            for (var i = 0; i < 3; i++)
            {
                await square.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Two starts at the same time run one after the other.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OneStartAtATimeAsync()
    {
        this.World.Configuration.MiniGameDefinitions.Add(this.Define(MiniGameType.DevilSquare, x => x.MapCreationPolicy = MiniGameMapCreationPolicy.Shared));
        var plugIn = new SlowStart();
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IPeriodicMiniGameStartPlugIn>(plugIn);
        var first = GameMasterEventActions.StartAsync(this.Game, MiniGameType.DevilSquare, true, default).AsTask();
        var second = GameMasterEventActions.StartAsync(this.Game, MiniGameType.DevilSquare, true, default).AsTask();
        Assert.That((plugIn.Stops, plugIn.Starts, second.IsCompleted), Is.EqualTo((1, 0, false)));
        plugIn.Stopped.SetResult();
        Assert.That(((await first.ConfigureAwait(false)).Succeeded, (await second.ConfigureAwait(false)).Succeeded), Is.EqualTo((true, true)));
        Assert.That((plugIn.Stops, plugIn.Starts), Is.EqualTo((2, 2)));
    }

    /// <summary>What changes while an action waits for its turn counts.</summary>
    /// <param name="isOther">Whether the player has another character then.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task TurnAsync(bool isOther)
    {
        var player = await this.EnterAsync().ConfigureAwait(false);
        var id = player.SelectedCharacter!.GetId();
        var end = new TaskCompletionSource();
        var work = player.RunPersistenceExclusiveAsync(async () => await end.Task.ConfigureAwait(false)).AsTask();
        var action = this._administration.SetLevelAsync("Tester", id, 60, false, default).AsTask();
        Assert.That((action.IsCompleted, (int)player.Attributes![Stats.Level]), Is.EqualTo((false, 50)));
        if (isOther)
        {
            ((Model.Character)player.SelectedCharacter!).Id = Guid.NewGuid();
        }

        end.SetResult();
        await work.ConfigureAwait(false);
        Assert.That(((await action.ConfigureAwait(false)).Succeeded, (int)player.Attributes[Stats.Level]), Is.EqualTo((!isOther, isOther ? 50 : 60)));
    }

    /// <summary>Game masters are known by their character or their account.</summary>
    /// <param name="state">The state of the account.</param>
    /// <param name="expected">Whether it's somebody special.</param>
    /// <returns>The task.</returns>
    [TestCase(AccountState.Normal, false)]
    [TestCase(AccountState.Spectator, true)]
    [TestCase(AccountState.GameMaster, true)]
    [TestCase(AccountState.GameMasterInvisible, true)]
    [TestCase(AccountState.Banned, false)]
    [TestCase(AccountState.TemporarilyBanned, false)]
    public async Task PrivilegedAsync(AccountState state, bool expected)
    {
        var player = await this.EnterAsync().ConfigureAwait(false);
        player.Account!.State = state;
        Assert.That((await this._administration.GetPlayerAsync("Tester", default).ConfigureAwait(false))!.Privileged, Is.EqualTo(expected));
    }

    /// <summary>Arguments and results have a limit.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OperationLimitsAsync()
    {
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IAdminOperationPlugIn>(new SizeOperation());
        Assert.That(await RunAsync(Sized(16_384, 'x')).ConfigureAwait(false), Is.EqualTo(16_384));
        Assert.That(async () => await RunAsync(Sized(16_385, 'x')).ConfigureAwait(false), Throws.ArgumentException);
        Assert.That(async () => await RunAsync("{\"a\":\"" + new string('é', 8_192) + "\"}").ConfigureAwait(false), Throws.ArgumentException, "Bytes count, not letters.");
        Assert.That(await RunAsync(Deep(15)).ConfigureAwait(false), Is.Positive);
        Assert.That(async () => await RunAsync(Deep(16)).ConfigureAwait(false), Throws.ArgumentException);
        Assert.That(async () => await RunAsync("""{"more":1}""").ConfigureAwait(false), Throws.InvalidOperationException.With.Message.Contains("16 KiB"));

        async Task<int> RunAsync(string arguments)
            => System.Text.Encoding.UTF8.GetByteCount((await this._administration.ReadAdminOperationAsync(typeof(SizeOperation).GUID, "size", arguments, default).ConfigureAwait(false)).ToJsonString());

        static string Sized(int length, char letter) => $"{{\"a\":\"{new string(letter, length - 8)}\"}}";
        static string Deep(int arrays) => $"{{\"a\":{new string('[', arrays)}{new string(']', arrays)}}}";
    }

    /// <summary>The next events come in their order, with names in the wanted language.</summary>
    [Test]
    public void UpcomingEvents()
    {
        var now = new DateTime(2026, 12, 25, 10, 0, 0, DateTimeKind.Utc);
        var plugIns = this.World.PlugInManager;
        plugIns.RegisterPlugInAtPlugInPoint<IPeriodicTaskPlugIn>(new LaterTask(now.AddMinutes(30)));
        plugIns.RegisterPlugInAtPlugInPoint<IPeriodicTaskPlugIn>(new DevilSquareStartPlugIn { Configuration = new() { Timetable = [new TimeOnly(10, 20)] } });
        plugIns.RegisterPlugInAtPlugInPoint<IPeriodicTaskPlugIn>(new NeverTask());
        plugIns.RegisterPlugIn<IPeriodicTaskPlugIn, WeatherUpdatePlugIn>();

        Assert.That(Get(29, "en"), Is.EqualTo(new[] { (PlugInResourcesName("en"), now.AddMinutes(20)) }));
        Assert.That(Get(30, "vi"), Is.EqualTo(new[] { ("Quảng Trường Quỷ", now.AddMinutes(20)), (nameof(LaterTask), now.AddMinutes(30)) }));
        Assert.That(Get(19, "vi"), Is.Empty);

        IReadOnlyList<(string Name, DateTime StartsAtUtc)> Get(int minutes, string language)
            => HNMO.GameLogic.PlugIns.PeriodicTasks.UpcomingEvents.Get(plugIns, now, TimeZoneInfo.Utc, TimeSpan.FromMinutes(minutes), CultureInfo.GetCultureInfo(language));

        static string PlugInResourcesName(string language)
            => HNMO.GameLogic.Properties.PlugInResources.ResourceManager.GetString("DevilSquareStartPlugIn_Name", CultureInfo.GetCultureInfo(language))!;
    }

    /// <summary>Operations are found by their name and their plug-in, and only those which change nothing run without a preview.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OperationsAsync()
    {
        Assert.That(await this._administration.GetAdminOperationsAsync(default).ConfigureAwait(false), Is.Empty);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IAdminOperationPlugIn>(new WriteOperation());
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IAdminOperationPlugIn>(new ReadOperation());
        Assert.That((await this._administration.GetAdminOperationsAsync(default).ConfigureAwait(false)).Select(x => x.Name), Is.EqualTo(new[] { "a_read", "b_write" }));

        var read = typeof(ReadOperation).GUID;
        var write = typeof(WriteOperation).GUID;
        var preview = JsonNode.Parse("""{"was":1}""")!.AsObject();
        const string Arguments = """{"x":2}""";
        Assert.That((await this._administration.ReadAdminOperationAsync(read, "a_read", Arguments, default).ConfigureAwait(false)).ToJsonString(), Is.EqualTo("""{"did":"a_read {\u0022x\u0022:2} "}"""));
        Assert.That((await this._administration.PreviewAdminOperationAsync(write, "b_write", Arguments, default).ConfigureAwait(false)).ToJsonString(), Is.EqualTo("""{"would":"b_write {\u0022x\u0022:2}"}"""));
        Assert.That((await this._administration.ExecuteAdminOperationAsync(write, "b_write", Arguments, preview, default).ConfigureAwait(false)).ToJsonString(), Is.EqualTo("""{"did":"b_write {\u0022x\u0022:2} {\u0022was\u0022:1}"}"""));

        Assert.That(async () => await this._administration.ReadAdminOperationAsync(write, "b_write", Arguments, default).ConfigureAwait(false), Throws.ArgumentException);
        Assert.That(async () => await this._administration.PreviewAdminOperationAsync(read, "a_read", Arguments, default).ConfigureAwait(false), Throws.ArgumentException);
        Assert.That(async () => await this._administration.ExecuteAdminOperationAsync(read, "a_read", Arguments, preview, default).ConfigureAwait(false), Throws.ArgumentException);
        Assert.That(async () => await this._administration.PreviewAdminOperationAsync(read, "b_write", Arguments, default).ConfigureAwait(false), Throws.ArgumentException);
        Assert.That(async () => await this._administration.PreviewAdminOperationAsync(read, "c", Arguments, default).ConfigureAwait(false), Throws.ArgumentException);
        Assert.That(async () => await this._administration.ReadAdminOperationAsync(read, "a_read", "[1]", default).ConfigureAwait(false), Throws.ArgumentException);
        Assert.That(async () => await this._administration.ReadAdminOperationAsync(read, "a_read", "{", default).ConfigureAwait(false), Throws.ArgumentException);
    }

    /// <summary>Whoever has given up gets nothing any more, and nothing happens.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CancelledAsync()
    {
        var player = await this.EnterAsync().ConfigureAwait(false);
        var cancelled = new CancellationToken(true);
        Assert.That(async () => await this._administration.GetPlayerSnapshotAsync(cancelled).ConfigureAwait(false), Throws.InstanceOf<OperationCanceledException>());
        Assert.That(async () => await this._administration.GetEventsAsync(cancelled).ConfigureAwait(false), Throws.InstanceOf<OperationCanceledException>());
        Assert.That(async () => await this._administration.GetAdminOperationsAsync(cancelled).ConfigureAwait(false), Throws.InstanceOf<OperationCanceledException>());
        Assert.That(async () => await this._administration.StartEventAsync("DevilSquare", true, new("DevilSquare", string.Empty, true, false, null), cancelled).ConfigureAwait(false), Throws.InstanceOf<OperationCanceledException>());
        Assert.That(async () => await this._administration.SetLevelAsync("Tester", player.SelectedCharacter!.GetId(), 60, false, cancelled).ConfigureAwait(false), Throws.InstanceOf<OperationCanceledException>());
        Assert.That(player.Attributes![Stats.Level], Is.EqualTo(50));
    }

    private static async Task GoAsync(Player player, GameMapDefinition map)
    {
        Assert.That(await player.WarpToAsync(new() { Map = map, X1 = 20, X2 = 20, Y1 = 30, Y2 = 30 }).ConfigureAwait(false), Is.True);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
    }

    [Guid("6F0E4B1C-3D52-4C7A-9A81-5B7D2E90C413")]
    [PlugIn]
    private sealed class LaterTask(DateTime start) : IPeriodicTaskPlugIn, IScheduledPlugIn
    {
        public ValueTask ExecuteTaskAsync(GameContext gameContext) => default;

        public void ForceStart()
        {
        }

        public DateTime? GetNextStartUtc(DateTime utcNow, TimeZoneInfo serverTimeZone) => start;
    }

    [Guid("0B9A7C25-8E16-4F3D-B2C4-71D5E6F80A92")]
    [PlugIn]
    private sealed class NeverTask : IPeriodicTaskPlugIn, IScheduledPlugIn
    {
        public ValueTask ExecuteTaskAsync(GameContext gameContext) => default;

        public void ForceStart()
        {
        }

        public DateTime? GetNextStartUtc(DateTime utcNow, TimeZoneInfo serverTimeZone) => null;
    }

    [Guid("C1D2A3B4-5E6F-4781-92A3-B4C5D6E7F801")]
    [PlugIn]
    private sealed class ReadOperation() : Operation("a_read", true);

    [Guid("D2E3B4C5-6F70-4892-A3B4-C5D6E7F80912")]
    [PlugIn]
    private sealed class WriteOperation() : Operation("b_write", false);

    [Guid("E3F4C5D6-7081-49A3-B4C5-D6E7F8091A23")]
    [PlugIn]
    private sealed class SizeOperation : IAdminOperationPlugIn
    {
        public string Key => "size";

        public AdminPluginOperationInfo Operation => new(this.GetType().GUID, "size", "size", "Operator", true, false, true, []);

        public ValueTask<JsonObject> PreviewAsync(IGameContext context, JsonObject arguments, CancellationToken cancellationToken) => throw new NotSupportedException();

        public ValueTask<JsonObject> ExecuteAsync(IGameContext context, JsonObject arguments, JsonObject? expectedPreview, CancellationToken cancellationToken)
            => new(arguments.ContainsKey("more") ? new JsonObject { ["a"] = new string('x', 16_377) } : arguments);
    }

    [Guid("F4A5D6E7-8192-4AB4-85D6-E7F8091A2B34")]
    [PlugIn]
    private sealed class SlowStart : IPeriodicMiniGameStartPlugIn
    {
        public TaskCompletionSource Stopped { get; } = new();

        public int Stops { get; private set; }

        public int Starts { get; private set; }

        public MiniGameType Key => MiniGameType.DevilSquare;

        public ValueTask<TimeSpan?> GetDurationUntilNextStartAsync(IGameContext gameContext, MiniGameDefinition miniGameDefinition) => default;

        public ValueTask<MiniGameContext?> GetMiniGameContextAsync(IGameContext gameContext, MiniGameDefinition miniGameDefinition) => default;

        public bool IsEventActive(IGameContext gameContext) => true;

        public bool IsEnabledOn(IGameContext gameContext) => true;

        public async ValueTask DisposeRunningGamesAsync(IGameContext gameContext)
        {
            this.Stops++;
            await this.Stopped.Task.ConfigureAwait(false);
        }

        public ValueTask ExecuteTaskAsync(GameContext gameContext) => default;

        public void ForceStart() => this.Starts++;

        public DateTime? GetNextStartUtc(DateTime utcNow, TimeZoneInfo serverTimeZone) => null;
    }

    private abstract class Operation(string name, bool isReadOnly) : IAdminOperationPlugIn
    {
        public string Key => name;

        AdminPluginOperationInfo IAdminOperationPlugIn.Operation => new(this.GetType().GUID, name, name, "Operator", isReadOnly, false, true, []);

        public ValueTask<JsonObject> PreviewAsync(IGameContext context, JsonObject arguments, CancellationToken cancellationToken)
            => new(new JsonObject { ["would"] = $"{name} {arguments.ToJsonString()}" });

        public ValueTask<JsonObject> ExecuteAsync(IGameContext context, JsonObject arguments, JsonObject? expectedPreview, CancellationToken cancellationToken)
            => new(new JsonObject { ["did"] = $"{name} {arguments.ToJsonString()} {expectedPreview?.ToJsonString()}" });
    }
}
