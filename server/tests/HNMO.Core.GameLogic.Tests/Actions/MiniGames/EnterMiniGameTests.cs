// <copyright file="EnterMiniGameTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions.MiniGames;

using System.Globalization;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.GuildWar;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.Duel;
using HNMO.GameLogic.PlayerActions.Guild;
using HNMO.GameLogic.PlayerActions.MiniGames;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.Interfaces;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests who can enter a mini game, and what it costs.</summary>
[TestFixture]
internal sealed class EnterMiniGameTests : MiniGameTestBase
{
    private const MiniGameType BC = MiniGameType.BloodCastle;
    private const MiniGameType DS = MiniGameType.DevilSquare;
    private const MiniGameType CC = MiniGameType.ChaosCastle;
    private const MiniGameType IT = MiniGameType.IllusionTemple;
    private const MiniGameType KA = MiniGameType.Kanturu;

    /// <summary>Sets the language back.</summary>
    [TearDown]
    public void ResetCulture() => PlayerMessage.Culture = null;

    /// <summary>ELT-01 to ELT-10, ELT-12 to ELT-17 and ELT-19 to ELT-24 of the vectors.</summary>
    /// <param name="id">The vector.</param>
    /// <param name="realms">The realms: 6, 9 and C.</param>
    /// <param name="type">The type.</param>
    /// <param name="level">The level of the mini game.</param>
    /// <param name="kind">S for a special class, M for a master class.</param>
    /// <param name="characterLevel">The level of the character.</param>
    /// <param name="ticket">The ticket.</param>
    /// <param name="durability">How often it can be used.</param>
    /// <param name="money">The money.</param>
    /// <param name="result">The answer.</param>
    /// <param name="map">The map and its discriminator.</param>
    /// <param name="left">What is left of the ticket.</param>
    [TestCase("ELT-01", "69C", BC, 1, "", 14, "13:18+1", 1, 0, EnterResult.CharacterLevelTooLow, "", 1)]
    [TestCase("ELT-02", "69C", BC, 1, "", 15, "13:18+1", 1, 0, EnterResult.Success, "11/0", 0)]
    [TestCase("ELT-03", "69C", BC, 1, "S", 10, "13:18+1", 1, 0, EnterResult.Success, "11/0", 0)]
    [TestCase("ELT-04", "69C", BC, 1, "S", 61, "13:18+1", 1, 0, EnterResult.CharacterLevelTooHigh, "", 1)]
    [TestCase("ELT-05", "69C", BC, 6, "", 330, "13:18+6", 1, 0, EnterResult.Success, "16/0", 0)]
    [TestCase("ELT-06", "C", BC, 6, "", 331, "13:18+6", 1, 0, EnterResult.CharacterLevelTooHigh, "", 1)]
    [TestCase("ELT-07", "C", BC, 6, "S", 311, "13:18+6", 1, 0, EnterResult.CharacterLevelTooHigh, "", 1)]
    [TestCase("ELT-08", "69", BC, 7, "", 400, "13:18+7", 1, 0, EnterResult.Success, "17/0", 0)]
    [TestCase("ELT-09", "69", BC, 8, "", 400, "13:18+8", 1, 0, EnterResult.Failed, "", 1)]
    [TestCase("ELT-10", "69", BC, 8, "SM", 200, "13:47+0", 3, 0, EnterResult.Success, "52/0", 2)]
    [TestCase("ELT-12", "69C", DS, 4, "", 280, "14:19+4", 1, 0, EnterResult.Success, "9/4", 0)]
    [TestCase("ELT-13", "C", DS, 4, "", 281, "14:19+4", 1, 0, EnterResult.CharacterLevelTooHigh, "", 1)]
    [TestCase("ELT-15", "69", DS, 7, "M", 400, "14:19+7", 1, 0, EnterResult.Success, "32/7", 0)]
    [TestCase("ELT-16", "C", CC, 1, "", 20, "13:29+0", 1, 25000, EnterResult.Failed, "", 1)]
    [TestCase("ELT-17", "69", CC, 3, "", 150, "13:29+0", 1, 149999, EnterResult.NotEnoughMoney, "", 1)]
    [TestCase("ELT-19", "69", CC, 7, "SM", 400, "13:121+0", 2, 1000000, EnterResult.Success, "53/0", 1)]
    [TestCase("ELT-21", "69", IT, 1, "S", 220, "13:51+1", 1, 3000000, EnterResult.Success, "45/0", 0)]
    [TestCase("ELT-22", "69", IT, 5, "", 400, "13:51+5", 1, 7000000, EnterResult.CharacterLevelTooHigh, "", 1)]
    [TestCase("ELT-23", "69", IT, 6, "", 400, "13:51+6", 1, 8000000, EnterResult.Failed, "", 1)]
    [TestCase("ELT-24", "69", IT, 3, "", 340, "13:50+3", 1, 5000000, EnterResult.Failed, "", 1)]
    [TestCase("Classic without BC7", "C", BC, 7, "", 331, "13:18+7", 1, 0, EnterResult.Failed, "", 1)]
    [TestCase("Classic without DS5", "C", DS, 5, "", 281, "14:19+5", 1, 0, EnterResult.Failed, "", 1)]
    public async Task VectorAsync(string id, string realms, MiniGameType type, int level, string kind, int characterLevel, string ticket, double durability, int money, EnterResult result, string map, double left)
    {
        foreach (var realm in realms)
        {
            await this.RenewPlayerAsync().ConfigureAwait(false);
            this.World.Realm = ToRealm(realm);
            this.World.Class.LevelWarpRequirementReductionPercent = kind.Contains('S') ? 33 : 0;
            this.World.Class.IsMasterClass = kind.Contains('M');
            this.SetLevel(characterLevel);
            this.Money = money;
            var item = await this.AddTicketAsync(Bag, ticket, durability).ConfigureAwait(false);
            if (type == IT)
            {
                await this.TalkAsync(NpcWindow.IllusionTemple).ConfigureAwait(false);
            }

            var log = await this.EnterGameAsync(type, level, Bag).ConfigureAwait(false);
            var isIn = result == EnterResult.Success;
            var fee = isIn ? this.Get(type, level).EntranceFee : 0;
            var ticketLog = left > 0 ? $"durability {left} by use" : "removed 12";
            var dialogLog = type == IT ? "closed 7, " : string.Empty;
            Assert.That(log, Is.EqualTo(isIn ? $"{(fee > 0 ? $"money {money - fee}, " : string.Empty)}{ticketLog}, {dialogLog}map, {type} Success" : $"{type} {result}"), $"{id} {realm}");
            Assert.That((this.Player.Money, this.Player.Inventory!.GetItem(Bag)?.Durability ?? 0), Is.EqualTo((money - fee, left)));
            Assert.That(this.Player.Inventory.GetItem(Bag), left > 0 ? Is.SameAs(item) : Is.Null);
            await this.Player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
            var current = this.Player.CurrentMap!;
            Assert.That(isIn ? $"{current.Definition.Number}/{current.Definition.Discriminator}" : string.Empty, Is.EqualTo(map));
            Assert.That(current, Is.SameAs(isIn ? this.Player.CurrentMiniGame!.Map : this.World.FirstMap));
            Assert.That(this.Player.CurrentMiniGame, isIn ? Is.SameAs(this.Games.All[this.Get(type, level)]) : Is.Null);
            Assert.That(this.Games.All.Values.Sum(x => x.PlayerCount), Is.EqualTo(isIn ? 1 : 0));
        }
    }

    /// <summary>ELT-11 of the vectors: a free ticket is only taken if there is no other, and other choices.</summary>
    /// <param name="slot">The slot which the client names.</param>
    /// <param name="tickets">The tickets from slot 12 on, with their durability.</param>
    /// <param name="used">The slot of the ticket which is used; 0 if nobody can enter.</param>
    [TestCase((byte)0xFF, "13:47+0/5 13:18+4/1", 13)]
    [TestCase((byte)12, "13:47+0/5 13:18+4/1", 13)]
    [TestCase((byte)13, "13:18+4/1 13:18+4/1", 13)]
    [TestCase((byte)0xFF, "13:18+4/1 13:18+4/1", 12)]
    [TestCase((byte)12, "13:18+3/1 13:18+4/1", 13)]
    [TestCase((byte)12, "13:18+4/0 13:18+4/1", 13)]
    [TestCase((byte)12, "13:46+4/1 13:47+7/2", 13)]
    [TestCase((byte)13, "13:47+0/1 13:47+0/1", 13)]
    [TestCase((byte)0xFF, "13:47+0/1 13:47+0/1", 12)]
    [TestCase((byte)12, "13:47+0/0 13:18+3/1", 0)]
    [TestCase((byte)12, "", 0)]
    public async Task TicketAsync(byte slot, string tickets, int used)
    {
        this.SetLevel(200);
        var all = new List<Model.Item>();
        foreach (var parts in tickets.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(x => x.Split('/')))
        {
            all.Add(await this.AddTicketAsync((byte)(Bag + all.Count), parts[0], double.Parse(parts[1], CultureInfo.InvariantCulture)).ConfigureAwait(false));
        }

        var before = all.Select(x => x.Durability).ToArray();
        var log = await this.EnterGameAsync(BC, 4, slot).ConfigureAwait(false);
        Assert.That(log, Does.EndWith(used == 0 ? "BloodCastle Failed" : "map, BloodCastle Success"));
        for (var i = 0; i < all.Count; i++)
        {
            Assert.That(this.Player.Inventory!.GetItem((byte)(Bag + i))?.Durability ?? 0, Is.EqualTo(before[i] - (Bag + i == used ? 1 : 0)));
        }
    }

    /// <summary>ELT-14 of the vectors, and ELT-12 with the last free place: the game is full at its maximum.</summary>
    /// <param name="others">The players who are already in.</param>
    /// <param name="result">The answer.</param>
    [TestCase(15, EnterResult.Full)]
    [TestCase(14, EnterResult.Success)]
    public async Task FullAsync(int others, EnterResult result)
    {
        var game = this.Run(DS, 6);
        var all = new List<Player>();
        for (var i = 0; i < others; i++)
        {
            all.Add((await this.EnterAsync($"P{i}").ConfigureAwait(false)).Player);
            Assert.That(await game.TryEnterAsync(all[i]).ConfigureAwait(false), Is.EqualTo(EnterResult.Success));
        }

        this.World.Class.LevelWarpRequirementReductionPercent = 33;
        this.SetLevel(350);
        await this.AddTicketAsync(Bag, "14:19+6").ConfigureAwait(false);
        Assert.That(await this.EnterGameAsync(DS, 6).ConfigureAwait(false), Is.EqualTo(result == EnterResult.Full ? "DevilSquare Full" : "removed 12, map, DevilSquare Success"));
        Assert.That((game.PlayerCount, this.Player.Inventory!.GetItem(Bag) is null), Is.EqualTo((15, result == EnterResult.Success)));
        foreach (var player in all)
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }

        Assert.That(game.PlayerCount, Is.EqualTo(15 - others));
    }

    /// <summary>ELT-18 of the vectors: nobody rides or is transformed in a chaos castle. Elsewhere it's possible.</summary>
    /// <param name="worn">What the player wears.</param>
    /// <param name="type">The type.</param>
    /// <param name="level">The level.</param>
    /// <param name="ticket">The ticket.</param>
    /// <param name="isIn">Whether the player enters.</param>
    [TestCase("13:37", CC, 6, "13:29+0", false)]
    [TestCase("13:2", CC, 6, "13:29+0", false)]
    [TestCase("13:3", CC, 6, "13:29+0", false)]
    [TestCase("13:10", CC, 6, "13:29+0", false)]
    [TestCase("13:39", CC, 6, "13:29+0", false)]
    [TestCase("13:40", CC, 6, "13:29+0", false)]
    [TestCase("13:41", CC, 6, "13:29+0", false)]
    [TestCase("13:42", CC, 6, "13:29+0", false)]
    [TestCase("13:68", CC, 6, "13:29+0", false)]
    [TestCase("13:76", CC, 6, "13:29+0", false)]
    [TestCase("13:122", CC, 6, "13:29+0", false)]
    [TestCase("13:4", CC, 6, "13:29+0", true)]
    [TestCase("12:37", CC, 6, "13:29+0", true)]
    [TestCase("13:37", BC, 7, "13:18+7", true)]
    public async Task WornItemAsync(string worn, MiniGameType type, int level, string ticket, bool isIn)
    {
        this.SetLevel(350);
        this.Money = 700000;
        await this.AddTicketAsync(Bag, ticket).ConfigureAwait(false);
        await this.AddAsync(8, this.Kind(worn)).ConfigureAwait(false);
        var log = await this.EnterGameAsync(type, level).ConfigureAwait(false);
        Assert.That(log, isIn ? Does.EndWith("map, " + type + " Success") : Is.EqualTo($"BlueNormal: You can't enter the event while you wear {this.Player.Inventory!.GetItem(8)!.Definition!.Name}., ChaosCastle Failed"));
        Assert.That((this.Player.Money == 50000, this.Player.Inventory!.GetItem(Bag) is null), Is.EqualTo((isIn && type == CC, isIn)));
    }

    /// <summary>What can't be worn at the entrance can't be put on inside either.</summary>
    [Test]
    public async Task PutOnInsideAsync()
    {
        this.SetLevel(350);
        this.Money = 700000;
        await this.AddTicketAsync(Bag, "13:29+0").ConfigureAwait(false);
        await this.AddAsync(Bag + 1, this.Kind("13:37")).ConfigureAwait(false);
        await this.EnterGameAsync(CC, 6).ConfigureAwait(false);
        await this.Player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        this.Views.TakeLog();
        await this.MoveAsync(Bag + 1, 8).ConfigureAwait(false);
        Assert.That(this.Player.Inventory!.GetItem(8), Is.Null);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "not moved", "BlueNormal: You can't put on this item during the event." }));
        await this.Player.WarpToAsync(PlayerWorld.Gate(this.World.FirstMap, 60, 60, 60, 60)).ConfigureAwait(false);
        await this.Player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        await this.MoveAsync(Bag + 1, 8).ConfigureAwait(false);
        Assert.That(this.Player.Inventory!.GetItem(8), Is.Not.Null);
    }

    /// <summary>ELT-20 of the vectors, and the other states.</summary>
    /// <param name="state">The state.</param>
    /// <param name="isAllowed">Whether the mini game lets outlaws in.</param>
    /// <param name="result">The answer.</param>
    [TestCase(HeroState.PlayerKillWarning, false, EnterResult.PlayerKillerCantEnter)]
    [TestCase(HeroState.PlayerKiller2ndStage, false, EnterResult.PlayerKillerCantEnter)]
    [TestCase(HeroState.PlayerKiller2ndStage, true, EnterResult.Success)]
    [TestCase(HeroState.Normal, false, EnterResult.Success)]
    public async Task OutlawAsync(HeroState state, bool isAllowed, EnterResult result)
    {
        this.Get(CC, 2).ArePlayerKillersAllowedToEnter = isAllowed;
        this.SetLevel(100);
        this.Money = 80000;
        this.Player.SelectedCharacter!.State = state;
        await this.AddTicketAsync(Bag, "13:29+0").ConfigureAwait(false);
        Assert.That(await this.EnterGameAsync(CC, 2).ConfigureAwait(false), Does.EndWith($"ChaosCastle {result}"));
        Assert.That(this.Player.Money, Is.EqualTo(result == EnterResult.Success ? 0 : 80000));
    }

    /// <summary>ELT-30 and ELT-31 of the vectors: only the open tower can be entered without the pendant which the map needs.</summary>
    /// <param name="level">The level of the character.</param>
    /// <param name="isTower">Whether the tower is open.</param>
    /// <param name="result">The answer.</param>
    [TestCase(360, false, EnterResult.Failed)]
    [TestCase(350, true, EnterResult.Success)]
    public async Task PendantAsync(int level, bool isTower, EnterResult result)
    {
        var game = this.Run(KA, 0);
        (game.IsOpenForever, game.NeedsNoPendant) = (isTower, isTower);
        game.Set(isTower ? MiniGameState.Playing : MiniGameState.Open);
        this.Get(KA, 0).Entrance!.Map!.MapRequirements.Add(ModelBuilder.Requirement(Stats.CurrentHealth, 1000));
        this.SetLevel(level);
        await this.TalkAsync(NpcWindow.DevilSquare).ConfigureAwait(false);
        Assert.That(await this.EnterGameAsync(KA, 0).ConfigureAwait(false), Is.EqualTo(isTower ? "closed 7, map, Kanturu Success" : "Kanturu Failed"));
        Assert.That(result == EnterResult.Success, Is.EqualTo(this.Player.CurrentMiniGame is not null));
    }

    /// <summary>ELT-32 of the vectors: nobody enters during a guild war, also not before its answer.</summary>
    /// <param name="realm">The realm.</param>
    /// <param name="isAccepted">Whether the war has begun.</param>
    [TestCase('6', true)]
    [TestCase('9', true)]
    [TestCase('C', true)]
    [TestCase('6', false)]
    public async Task GuildWarAsync(char realm, bool isAccepted)
    {
        this.World.Realm = ToRealm(realm);
        var other = (await this.EnterAsync("B").ConfigureAwait(false)).Player;
        this.World.Players.AddRange([this.Player, other]);
        this.Player.GuildStatus = new(1, GuildPosition.GuildMaster);
        other.GuildStatus = new(2, GuildPosition.GuildMaster);
        this.World.Servers.Answers["GetGuildIdByNameAsync"] = _ => 2u;
        this.World.Servers.Answers["GetGuildAsync"] = args => new HNMO.Interfaces.Guild { Name = args[0] is 1u ? "Lions" : "Bears" };
        await new GuildWarRequestAction().RequestWarAsync(this.Player, "Bears").ConfigureAwait(false);
        if (isAccepted)
        {
            await new GuildWarAnswerAction().ProcessAnswerAsync(other, true).ConfigureAwait(false);
        }

        Assert.That(this.Player.GuildWarContext!.State, Is.EqualTo(isAccepted ? GuildWarState.Started : GuildWarState.Requested));
        this.SetLevel(150);
        await this.AddTicketAsync(Bag, "13:18+3").ConfigureAwait(false);
        Assert.That(await this.EnterGameAsync(BC, 3).ConfigureAwait(false), Is.EqualTo("BloodCastle Failed"));
        Assert.That(this.Player.Inventory!.GetItem(Bag), Is.Not.Null);
        await other.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>ELT-33 of the vectors: whoever does something else can't enter.</summary>
    /// <param name="realm">The realm.</param>
    /// <param name="obstacle">What the player does.</param>
    [TestCase('6', "trade")]
    [TestCase('9', "trade")]
    [TestCase('C', "trade")]
    [TestCase('6', "dead")]
    [TestCase('6', "duel")]
    [TestCase('6', "party")]
    [TestCase('6', "other")]
    public async Task BusyAsync(char realm, string obstacle)
    {
        this.World.Realm = ToRealm(realm);
        this.SetLevel(150);
        await this.AddTicketAsync(Bag, "14:19+2").ConfigureAwait(false);
        Player? other = null;
        switch (obstacle)
        {
            case "trade":
                await this.Player.PlayerState.TryAdvanceToAsync(PlayerState.TradeRequested).ConfigureAwait(false);
                await this.Player.PlayerState.TryAdvanceToAsync(PlayerState.TradeOpened).ConfigureAwait(false);
                break;
            case "party":
                await this.Player.PlayerState.TryAdvanceToAsync(PlayerState.PartyRequest).ConfigureAwait(false);
                break;
            case "dead":
                await this.KillAsync().ConfigureAwait(false);
                break;
            case "duel":
                other = (await this.EnterAsync("B").ConfigureAwait(false)).Player;
                this.SetLevel(150, other);
                this.World.Configuration.DuelConfiguration = DuelConfiguration(this.World);
                await new DuelActions().HandleDuelRequestAsync(this.Player, other).ConfigureAwait(false);
                Assert.That(this.Player.DuelRoom, Is.Not.Null);
                break;
            default:
                await this.EnterGameAsync(BC, 1).ConfigureAwait(false);
                Assert.That(await this.Run(BC, 3).TryEnterAsync(this.Player).ConfigureAwait(false), Is.EqualTo(EnterResult.Success));
                break;
        }

        Assert.That(await this.EnterGameAsync(DS, 2).ConfigureAwait(false), Is.EqualTo("DevilSquare Failed"));
        Assert.That(this.Player.Inventory!.GetItem(Bag), Is.Not.Null);
        await (other?.DisposeAsync() ?? default).ConfigureAwait(false);
    }

    /// <summary>Any dialog is right for the tower, but not a trade. Nothing of the player ends then.</summary>
    [Test]
    public async Task TowerDuringTradeAsync()
    {
        this.SetLevel(360);
        this.Player.ShopStorage!.StoreOpen = true;
        await this.Player.PlayerState.TryAdvanceToAsync(PlayerState.TradeRequested).ConfigureAwait(false);
        Assert.That(await this.EnterGameAsync(KA, 0).ConfigureAwait(false), Is.EqualTo("Kanturu Failed"));
        Assert.That((this.Player.ShopStorage.StoreOpen, this.Games.Requests), Is.EqualTo((true, 0)));
    }

    /// <summary>The dialog of another NPC keeps the player outside.</summary>
    /// <param name="type">The type.</param>
    /// <param name="level">The level.</param>
    /// <param name="window">The window of the NPC.</param>
    /// <param name="isIn">Whether the player enters.</param>
    [TestCase(BC, 1, NpcWindow.BloodCastle, true)]
    [TestCase(BC, 1, NpcWindow.DevilSquare, false)]
    [TestCase(DS, 1, NpcWindow.DevilSquare, true)]
    [TestCase(DS, 1, NpcWindow.BloodCastle, false)]
    [TestCase(CC, 2, NpcWindow.BloodCastle, false)]
    [TestCase(IT, 1, NpcWindow.IllusionTemple, true)]
    [TestCase(IT, 1, NpcWindow.DevilSquare, false)]
    [TestCase(KA, 0, NpcWindow.BloodCastle, true)]
    [TestCase(MiniGameType.Doppelganger, 1, NpcWindow.LugardDoppelgangerEntry, true)]
    [TestCase(MiniGameType.Doppelganger, 1, NpcWindow.JerintGaionEvententry, false)]
    [TestCase(MiniGameType.ImperialGuardian, 1, NpcWindow.JerintGaionEvententry, true)]
    [TestCase(MiniGameType.ImperialGuardian, 1, NpcWindow.LugardDoppelgangerEntry, false)]
    public async Task DialogAsync(MiniGameType type, int level, NpcWindow window, bool isIn)
    {
        var definition = this.Get(type, level);
        (definition.TicketItem, definition.EntranceFee) = (null, -5);
        if (type == MiniGameType.Doppelganger)
        {
            // It always needs one.
            await this.AddTicketAsync(Bag, "14:111+0").ConfigureAwait(false);
        }

        this.SetLevel(definition.MinimumCharacterLevel);
        await this.TalkAsync(window).ConfigureAwait(false);
        Assert.That(await this.EnterGameAsync(type, level).ConfigureAwait(false), Is.EqualTo(isIn ? $"{(type == MiniGameType.Doppelganger ? "removed 12, " : null)}closed 7, map, {type} Success" : $"{type} Failed"));
        Assert.That(this.Player.Money, Is.EqualTo(500));
    }

    /// <summary>A shared game must be open by its timetable, or because it runs.</summary>
    /// <param name="minutes">The time until it opens; less than zero without a time.</param>
    /// <param name="state">The state of the running game; <c>Undefined</c> for none.</param>
    /// <param name="isOpenForever">Whether players can enter after the beginning.</param>
    /// <param name="result">The answer.</param>
    [TestCase(0, MiniGameState.Undefined, false, EnterResult.Success)]
    [TestCase(5, MiniGameState.Undefined, false, EnterResult.NotOpen)]
    [TestCase(-1, MiniGameState.Undefined, false, EnterResult.NotOpen)]
    [TestCase(5, MiniGameState.Open, false, EnterResult.Success)]
    [TestCase(5, MiniGameState.Closed, false, EnterResult.NotOpen)]
    [TestCase(5, MiniGameState.Closed, true, EnterResult.Success)]
    [TestCase(5, MiniGameState.Playing, false, EnterResult.NotOpen)]
    [TestCase(5, MiniGameState.Playing, true, EnterResult.Success)]
    [TestCase(5, MiniGameState.Ended, true, EnterResult.NotOpen)]
    [TestCase(5, MiniGameState.Disposed, true, EnterResult.NotOpen)]
    [TestCase(0, MiniGameState.Playing, false, EnterResult.NotOpen)]
    public async Task OpenAsync(int minutes, MiniGameState state, bool isOpenForever, EnterResult result)
    {
        this.Start(BC).Time = minutes < 0 ? null : TimeSpan.FromMinutes(minutes);
        if (state != MiniGameState.Undefined)
        {
            var game = this.Run(BC, 1);
            game.IsOpenForever = isOpenForever;
            game.Set(state);
        }

        this.SetLevel(20);
        await this.AddTicketAsync(Bag, "13:18+1").ConfigureAwait(false);
        Assert.That(await this.EnterGameAsync(BC, 1).ConfigureAwait(false), Does.EndWith($"BloodCastle {result}"));
        Assert.That((this.Player.Inventory!.GetItem(Bag) is null, this.Games.Requests), Is.EqualTo((result == EnterResult.Success, minutes == 0 || result == EnterResult.Success ? 1 : 0)));
    }

    /// <summary>A game of the player or its party needs no timetable. Without a manager which runs it, nobody can enter.</summary>
    /// <param name="policy">For whom the game is made.</param>
    /// <param name="isBroken">Whether it can't be made.</param>
    /// <param name="result">The answer.</param>
    [TestCase(MiniGameMapCreationPolicy.OnePerPlayer, false, EnterResult.Success)]
    [TestCase(MiniGameMapCreationPolicy.OnePerParty, false, EnterResult.Success)]
    [TestCase(MiniGameMapCreationPolicy.OnePerParty, true, EnterResult.NotOpen)]
    [TestCase(MiniGameMapCreationPolicy.Shared, false, EnterResult.NotOpen)]
    public async Task OwnGameAsync(MiniGameMapCreationPolicy policy, bool isBroken, EnterResult result)
    {
        this.Get(MiniGameType.Doppelganger, 1).MapCreationPolicy = policy;
        this.Games.IsBroken = isBroken;
        this.SetLevel(20);
        await this.AddTicketAsync(Bag, "14:111+0").ConfigureAwait(false);
        Assert.That(await this.EnterGameAsync(MiniGameType.Doppelganger, 1).ConfigureAwait(false), Does.EndWith($"Doppelganger {result}"));
        this.World.MiniGames = NoMiniGames.Instance;
        await this.RenewPlayerAsync().ConfigureAwait(false);
        this.SetLevel(20);
        await this.AddTicketAsync(Bag, "14:111+0").ConfigureAwait(false);
        Assert.That(await this.EnterGameAsync(MiniGameType.Doppelganger, 1).ConfigureAwait(false), Is.EqualTo("Doppelganger NotOpen"));
    }

    /// <summary>ELT-19: the player leaves the party if the mini game doesn't allow it, and what else ends at the entrance.</summary>
    /// <param name="isPartyAllowed">Whether the mini game allows parties.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task WhatEndsAsync(bool isPartyAllowed)
    {
        this.Get(BC, 1).AllowParty = isPartyAllowed;
        var (other, _) = await this.EnterAsync("B").ConfigureAwait(false);
        var party = this.World.PartyManager.CreateParty(this.Player, other)!;
        this.Player.ShopStorage!.StoreOpen = true;
        await this.Player.SummonAsync(new Model.MonsterDefinition { Id = Guid.NewGuid(), Number = 26 }).ConfigureAwait(false);
        Assert.That(this.Player.Summon, Is.Not.Null);
        foreach (var (number, stops) in new[] { ((short)1, true), ((short)2, false) })
        {
            await this.Player.MagicEffectList.AddEffectAsync(new(new Model.MagicEffectDefinition { Id = Guid.NewGuid(), Number = number, StopByDeath = stops }, TimeSpan.FromMinutes(5), [new(Stats.DefenseBase, new SimpleElement(5))])).ConfigureAwait(false);
        }

        this.SetLevel(20);
        await this.AddTicketAsync(Bag, "13:18+1").ConfigureAwait(false);
        Assert.That(await this.EnterGameAsync(BC, 1).ConfigureAwait(false), Does.EndWith("map, BloodCastle Success"));
        Assert.That((this.Player.Party == party, this.Player.ShopStorage.StoreOpen, this.Player.Summon), Is.EqualTo((isPartyAllowed, false, (Monster?)null)));
        Assert.That((this.Player.HasEffect(1), this.Player.HasEffect(2)), Is.EqualTo((false, true)));

        await this.Player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        this.Player.Party?.Remove(this.Player);
        await other.DisposeAsync().ConfigureAwait(false);
        (other, _) = await this.EnterAsync("C").ConfigureAwait(false);
        this.Views.TakeLog();
        await new GameLogic.PlayerActions.Party.PartyRequestAction().HandlePartyRequestAsync(this.Player, other).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog().Contains($"BlueNormal: {PlayerMessage.PartyNotPossibleDuringEvent}"), Is.EqualTo(!isPartyAllowed));
        Assert.That(other.LastPartyRequester, Is.EqualTo(isPartyAllowed ? this.Player : null));
        await other.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>If the player can't get to the entrance, or if the ticket can't be saved as used, everything comes back.</summary>
    /// <param name="durability">How often the ticket can be used.</param>
    /// <param name="isSaved">Whether it can be saved.</param>
    /// <param name="log">What the client is told before the answer.</param>
    [TestCase(1, true, "money 0, removed 12, 1 gone, money 25000, new 12 x1")]
    [TestCase(2, true, "money 0, durability 1 by use, 1 gone, money 25000, durability 2 by use")]
    [TestCase(1, false, "money 0, money 25000")]
    [TestCase(2, false, "money 0, money 25000")]
    public async Task NoWayAsync(double durability, bool isSaved, string log)
    {
        var provider = await this.ReplacePlayerAsync().ConfigureAwait(false);
        var entrance = this.Get(CC, 1).Entrance!;
        (entrance.X1, entrance.X2) = isSaved ? ((byte)50, (byte)50) : ((byte)60, (byte)60);
        this.SetLevel(20);
        this.Money = 25000;
        await this.AddTicketAsync(Bag, "13:29+0", durability).ConfigureAwait(false);
        await this.Player.SummonAsync(new Model.MonsterDefinition { Id = Guid.NewGuid(), Number = 26 }).ConfigureAwait(false);
        this.Views.TakeLog();
        provider.IsFailing = !isSaved;
        Assert.That(await this.EnterGameAsync(CC, 1, Bag).ConfigureAwait(false), Is.EqualTo($"{log}, ChaosCastle Failed"));
        Assert.That(this.Player.Summon is null, Is.EqualTo(isSaved), "The summon is sent away before the player goes.");
        provider.IsFailing = false;
        Assert.That(this.World.Logger.Errors, Has.Count.EqualTo(isSaved ? 0 : 1));
        this.World.Logger.Errors.Clear();
        Assert.That((this.Player.Money, this.Player.Inventory!.GetItem(Bag)?.Durability, this.Player.CurrentMap), Is.EqualTo((25000, (double?)durability, this.World.FirstMap)));
        Assert.That((this.Player.CurrentMiniGame, this.Games.All.Values.Single().PlayerCount), Is.EqualTo(((MiniGameContext?)null, 0)));

        // The next try is possible.
        (entrance.X1, entrance.X2) = (60, 60);
        Assert.That(await this.EnterGameAsync(CC, 1, Bag).ConfigureAwait(false), Does.EndWith("map, ChaosCastle Success"));
    }

    /// <summary>If the money is gone while the game is made, the player doesn't stay in the game.</summary>
    [Test]
    public async Task MoneyIsGoneAsync()
    {
        this.SetLevel(20);
        this.Money = 25000;
        await this.AddTicketAsync(Bag, "13:29+0").ConfigureAwait(false);
        this.Games.WhenRequested = () => this.Money = 24999;
        Assert.That(await this.EnterGameAsync(CC, 1, Bag).ConfigureAwait(false), Does.EndWith("ChaosCastle NotEnoughMoney"));
        Assert.That((this.Player.Money, this.Player.CurrentMiniGame, this.Games.All.Values.Single().PlayerCount), Is.EqualTo((24999, (MiniGameContext?)null, 0)));
        Assert.That(this.Player.Inventory!.GetItem(Bag), Is.Not.Null);
    }

    /// <summary>A mini game without an entrance can't be entered.</summary>
    /// <param name="hasGate">Whether there is a gate, without a map.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task NoEntranceAsync(bool hasGate)
    {
        this.Get(KA, 0).Entrance = hasGate ? new Model.ExitGate() : null;
        this.SetLevel(360);
        Assert.That(await this.EnterGameAsync(KA, 0).ConfigureAwait(false), Is.EqualTo("Kanturu Failed"));
        Assert.That(await this.EnterGameAsync(KA, 9).ConfigureAwait(false), Is.EqualTo("Kanturu Failed"));
        Assert.That(await this.EnterGameAsync(CC, 0).ConfigureAwait(false), Is.EqualTo("ChaosCastle Failed"));
    }

    /// <summary>A mini game which is switched off can't be entered, and bots can't enter any.</summary>
    [Test]
    public async Task InactiveAndBotAsync()
    {
        this.SetLevel(360);
        this.Get(KA, 0).IsActive = false;
        Assert.That(await this.EnterGameAsync(KA, 0).ConfigureAwait(false), Is.EqualTo("Kanturu Failed"));
        this.Get(KA, 0).IsActive = true;
        this.Player.Account!.IsBot = true;
        Assert.That(await this.EnterGameAsync(KA, 0).ConfigureAwait(false), Is.EqualTo("Kanturu Failed"));
        this.Player.Account.IsBot = false;
        Assert.That(await this.EnterGameAsync(KA, 0).ConfigureAwait(false), Is.EqualTo("map, Kanturu Success"));
    }

    /// <summary>The first part of ELT-36 of the vectors: nobody goes to an event from the arena.</summary>
    /// <param name="culture">The language.</param>
    /// <param name="text">The text.</param>
    [TestCase("en", "This isn't possible in the Arena.")]
    [TestCase("vi", "Không thể làm việc này trong Đấu trường.")]
    public async Task ArenaAsync(string culture, string text)
    {
        PlayerMessage.Culture = CultureInfo.GetCultureInfo(culture);
        this.World.Restrictions = PlayerRestrictions.Instance;
        this.World.Realm = RealmKind.Arena;
        this.SetLevel(20);
        await this.AddTicketAsync(Bag, "13:18+1").ConfigureAwait(false);
        Assert.That(await this.EnterGameAsync(BC, 1).ConfigureAwait(false), Is.EqualTo($"BlueNormal: {text}, BloodCastle Failed"));
        Assert.That((this.Player.CurrentMap, this.Player.Inventory!.GetItem(Bag) is null), Is.EqualTo((this.World.FirstMap, false)));
    }

    /// <summary>Without a character, or without its class, that's an error of the caller.</summary>
    [Test]
    public async Task NoClassAsync()
    {
        this.Player.SelectedCharacter!.CharacterClass = null;
        Assert.ThrowsAsync<InvalidOperationException>(() => this.EnterGameAsync(BC, 1));
        this.Player.SelectedCharacter.CharacterClass = this.World.Class;
        await this.Player.RemoveFromGameAsync().ConfigureAwait(false);
        Assert.ThrowsAsync<InvalidOperationException>(() => this.EnterGameAsync(BC, 1));
    }

    /// <summary>The player leaves the game with its map, but not with a warp to the same one.</summary>
    /// <param name="way">How the player leaves.</param>
    /// <param name="map">The number of the map where it is or is stored afterwards.</param>
    /// <param name="x">The column.</param>
    [TestCase("inside", (short)39, (byte)70)]
    [TestCase("warp", (short)1, (byte)70)]
    [TestCase("death", (short)1, (byte)80)]
    [TestCase("logout", (short)1, (byte)80)]
    [TestCase("early logout", (short)1, (byte)80)]
    [TestCase("logout at the entrance", (short)0, (byte)100)]
    public async Task LeaveAsync(string way, short map, byte x)
    {
        var definition = this.Get(KA, 0);
        definition.Entrance!.Map!.SafezoneMap = this.World.SecondMap.Definition;
        var spawn = PlayerWorld.Gate(this.World.SecondMap, 80, 80, 80, 80);
        spawn.IsSpawnGate = true;
        this.World.SecondMap.Definition.ExitGates.Add(spawn);
        this.SetLevel(360);
        var character = this.Player.SelectedCharacter!;
        var game = this.Run(KA, 0);
        if (way == "logout at the entrance")
        {
            await game.TryEnterAsync(this.Player).ConfigureAwait(false);
            Assert.That(this.Player.CurrentMiniGame, Is.SameAs(game));
        }
        else
        {
            Assert.That(await this.EnterGameAsync(KA, 0).ConfigureAwait(false), Is.EqualTo("map, Kanturu Success"));
        }

        if (way != "early logout")
        {
            await this.Player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        }

        Assert.That(game.PlayerCount, Is.EqualTo(1));
        switch (way)
        {
            case "inside" or "warp":
                await this.Player.WarpToAsync(PlayerWorld.Gate(way == "warp" ? this.World.SecondMap : game.Map, 70, 70, 70, 70)).ConfigureAwait(false);
                break;
            case "death":
                await this.KillAsync().ConfigureAwait(false);
                Assert.That(() => this.World.Clock.RunningDelays, Is.Not.Zero.After(2000, 5));
                this.World.Clock.Advance(Player.ReturnDelay.TotalMilliseconds);
                Assert.That(() => this.Player.CurrentMap == this.World.SecondMap, Is.True.After(2000, 5));
                break;
            default:
                await this.Player.RemoveFromGameAsync().ConfigureAwait(false);
                Assert.That((character.CurrentMap!.Number, character.PositionX), Is.EqualTo((map, x)));
                break;
        }

        Assert.That((game.PlayerCount, this.Player.CurrentMiniGame is null), Is.EqualTo(way == "inside" ? (1, false) : (0, true)));
        if (!way.Contains("logout"))
        {
            await this.Player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
            Assert.That((this.Player.CurrentMap!.Definition.Number, this.Player.Position.X), Is.EqualTo((map, x)));
            Assert.That(ReferenceEquals(this.Player.CurrentMap, game.Map), Is.EqualTo(way == "inside"));
        }
    }

    /// <summary>Whoever goes elsewhere while the ticket is saved doesn't come to the common map of the event, and gets everything back.</summary>
    [Test]
    public async Task GoneMeanwhileAsync()
    {
        var provider = await this.ReplacePlayerAsync().ConfigureAwait(false);
        this.World.AddMap(new GameMap(this.Get(CC, 1).Entrance!.Map!));
        this.SetLevel(20);
        this.Money = 25000;
        await this.AddTicketAsync(Bag, "13:29+0").ConfigureAwait(false);
        var warp = Task.FromResult(false);
        provider.Saving = () =>
        {
            provider.Saving = null;
            warp = this.Player.WarpToAsync(PlayerWorld.Gate(this.World.SecondMap, 70, 70, 70, 70)).AsTask();
        };
        Assert.That(await this.EnterGameAsync(CC, 1).ConfigureAwait(false), Does.EndWith("ChaosCastle Failed"));
        Assert.That(await warp.ConfigureAwait(false), Is.True);
        await this.Player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That((this.Player.CurrentMap, this.Player.Money, this.Player.Inventory!.GetItem(Bag) is null), Is.EqualTo((this.World.SecondMap, 25000, false)));
        Assert.That((this.Player.CurrentMiniGame, this.Games.All.Values.Single().PlayerCount), Is.EqualTo(((MiniGameContext?)null, 0)));
    }

    /// <summary>Nobody gets a place while it leaves the world.</summary>
    [Test]
    public async Task PlaceWhileLeavingAsync()
    {
        var game = this.Run(KA, 0);
        var result = EnterResult.Success;
        this.World.FirstMap.ObjectRemoved += async e => result = await game.TryEnterAsync((Player)e.Item).ConfigureAwait(false);
        await this.Player.RemoveFromGameAsync().ConfigureAwait(false);
        Assert.That((result, game.PlayerCount, this.Player.CurrentMiniGame), Is.EqualTo((EnterResult.Failed, 0, (MiniGameContext?)null)));
    }

    /// <summary>Nobody gets two places, and nobody gets one after leaving the world.</summary>
    [Test]
    public async Task OnePlaceAsync()
    {
        var (first, second) = (this.Run(KA, 0), this.Run(BC, 1));
        Assert.That(this.World.DuelRules.IsInMiniGame(this.Player), Is.False);
        Assert.That(await first.TryEnterAsync(this.Player).ConfigureAwait(false), Is.EqualTo(EnterResult.Success));
        Assert.That(this.World.DuelRules.IsInMiniGame(this.Player), Is.True, "It can't fight a duel.");
        Assert.That(await first.TryEnterAsync(this.Player).ConfigureAwait(false), Is.EqualTo(EnterResult.Failed));
        Assert.That(await second.TryEnterAsync(this.Player).ConfigureAwait(false), Is.EqualTo(EnterResult.Failed));
        Assert.That((first.PlayerCount, second.PlayerCount, this.Player.CurrentMiniGame), Is.EqualTo((1, 0, first)));
        Assert.That(await this.EnterGameAsync(BC, 1).ConfigureAwait(false), Is.EqualTo("BloodCastle Failed"), "The level would be too low, too.");
        await this.Player.RemoveFromGameAsync().ConfigureAwait(false);
        Assert.That(await second.TryEnterAsync(this.Player).ConfigureAwait(false), Is.EqualTo(EnterResult.Failed));
        Assert.That((first.PlayerCount, second.PlayerCount), Is.EqualTo((0, 0)));
        Assert.That(this.World.DuelRules.IsInMiniGame(this.Player), Is.False);
    }

    private static RealmKind ToRealm(char key) => key switch
    {
        '9' => RealmKind.SeasonNine,
        'C' => RealmKind.Classic,
        _ => RealmKind.SeasonSix,
    };

    private static Model.DuelConfiguration DuelConfiguration(PlayerWorld world)
    {
        var result = new Model.DuelConfiguration { Id = Guid.NewGuid(), MinimumCharacterLevel = 30, Exit = PlayerWorld.Gate(world.FirstMap, 60, 60, 60, 60) };
        result.DuelAreas.Add(new Model.DuelArea
        {
            Id = Guid.NewGuid(),
            FirstPlayerGate = PlayerWorld.Gate(world.SecondMap, 10, 10, 10, 10),
            SecondPlayerGate = PlayerWorld.Gate(world.SecondMap, 12, 10, 12, 10),
            SpectatorsGate = PlayerWorld.Gate(world.SecondMap, 14, 10, 14, 10),
        });
        return result;
    }

    private Task MoveAsync(byte from, byte to)
        => new GameLogic.PlayerActions.Items.MoveItemAction().MoveItemAsync(this.Player, from, Storages.Inventory, to, Storages.Inventory).AsTask();
}
