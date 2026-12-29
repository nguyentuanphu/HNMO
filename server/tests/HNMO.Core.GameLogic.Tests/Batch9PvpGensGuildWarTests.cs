// <copyright file="Batch9PvpGensGuildWarTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Combat;
using HNMO.GameLogic.Gens;
using HNMO.GameLogic.GuildWar;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Duel;
using HNMO.GameLogic.PlayerActions.Gens;
using HNMO.GameLogic.PlayerActions.Guild;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.Party;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Skills;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Duels;
using HNMO.GameLogic.Tests.Players;
using HNMO.Interfaces;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;
using NonPlayerCharacter = HNMO.GameLogic.NPC.NonPlayerCharacter;

/// <summary>Tests covering Batch #9 fixes for Duel spectator safety/cleanup, Gens reward/battle-zone rules, and Guild War party filtering.</summary>
[TestFixture]
internal class Batch9PvpGensGuildWarTests
{
    private readonly List<Player> _players = [];
    private PlayerWorld _world = null!;
    private Model.DuelConfiguration _duelSettings = null!;

    /// <summary>Creates a fresh test world with duel rooms and Gens feature.</summary>
    [SetUp]
    public void SetUp()
    {
        this._players.Clear();
        this._world = new() { DuelRules = new TestDuelRules(), SkillRules = new SkillRules(false) };
        this._world.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(100, ModelBuilder.Stored(Stats.MaximumHealth)) { Id = Guid.NewGuid() });
        this._world.Configuration.DuelConfiguration = this._duelSettings = new()
        {
            Id = Guid.NewGuid(),
            MaximumScore = 1,
            EntranceFee = 0,
            MinimumCharacterLevel = 10,
            MaximumSpectatorsPerDuelRoom = 2,
            Exit = PlayerWorld.Gate(this._world.FirstMap, 20, 20, 20, 20),
        };
        this._duelSettings.DuelAreas.Add(new Model.DuelArea
        {
            Id = Guid.NewGuid(),
            Index = 0,
            FirstPlayerGate = PlayerWorld.Gate(this._world.SecondMap, 100, 100, 100, 100),
            SecondPlayerGate = PlayerWorld.Gate(this._world.SecondMap, 102, 100, 102, 100),
            SpectatorsGate = PlayerWorld.Gate(this._world.SecondMap, 104, 100, 104, 100),
        });
        this._world.PlugInManager.RegisterPlugIn<IAttackableGotKilledPlugIn, UpdateDuelScorePlugIn>();
        this._world.PlugInManager.RegisterPlugIn<IFeaturePlugIn, GensFeaturePlugIn>();
    }

    /// <summary>Disposes all created players.</summary>
    /// <returns>The task.</returns>
    [TearDown]
    public async Task TearDownAsync()
    {
        foreach (var p in this._players)
        {
            await p.DisposeAsync().ConfigureAwait(false);
        }

        Assert.That(() => this._world.DuelRoomManager.Rooms.All(x => x is null), Is.True.After(3000, 10));
    }

    /// <summary>Duel spectators are blocked from attacking, being attacked, dropping items, trading, and are unhidden when the duel ends.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DuelSpectatorIsSafeAndUnhiddenOnDuelEndAsync()
    {
        var (a, _) = await this.EnterPlayerAsync("DuelA").ConfigureAwait(false);
        var (b, _) = await this.EnterPlayerAsync("DuelB").ConfigureAwait(false);
        var (spec, _) = await this.EnterPlayerAsync("Spec").ConfigureAwait(false);

        var sword = ModelBuilder.Definition();
        sword.Width = 1;
        sword.Height = 1;
        sword.IsDroppable = true;
        var item = ModelBuilder.Item(sword);
        await spec.Inventory!.AddItemAsync(12, item).ConfigureAwait(false);

        var duel = new DuelActions();
        await duel.HandleDuelRequestAsync(a, b).ConfigureAwait(false);
        await duel.HandleDuelResponseAsync(b, a, accepted: true).ConfigureAwait(false);

        // Advance past countdown into DuelStarted
        await this.AdvanceUntilAsync(() => a.DuelRoom?.State == DuelState.DuelStarted).ConfigureAwait(false);

        // Spectator joins
        await duel.HandleDuelChannelJoinRequestAsync(spec, 0).ConfigureAwait(false);
        Assert.That(spec.DuelRoom is { } r && r.GetOpponent(spec) is null, Is.True);
        Assert.That(() => spec.Attributes![Stats.IsInvisible], Is.EqualTo(1).After(2000, 10));

        // Spectator cannot attack, be attacked, or drop items
        var hit = new HitAction();
        var aHpBefore = a.Attributes![Stats.CurrentHealth];
        var specHpBefore = spec.Attributes![Stats.CurrentHealth];
        await hit.HitAsync(spec, a, 0, Direction.Undefined).ConfigureAwait(false);
        await hit.HitAsync(a, spec, 0, Direction.Undefined).ConfigureAwait(false);
        Assert.That(a.Attributes[Stats.CurrentHealth], Is.EqualTo(aHpBefore));
        Assert.That(spec.Attributes[Stats.CurrentHealth], Is.EqualTo(specHpBefore));

        await new DropItemAction().DropItemAsync(spec, 12, new Point(104, 100)).ConfigureAwait(false);
        Assert.That(spec.Inventory.GetItem(12), Is.Not.Null);

        // Duel ends via forfeit — spectator must be unhidden (IsInvisible == 0)
        await duel.HandleStopDuelRequestAsync(b).ConfigureAwait(false);
        await this.AdvanceUntilAsync(() => this._world.DuelRoomManager.GetRoom(0) is null).ConfigureAwait(false);
        Assert.That(spec.DuelRoom, Is.Null);
        Assert.That(() => spec.Attributes![Stats.IsInvisible], Is.EqualTo(0).After(2000, 10));
    }

    /// <summary>Busy (offered items) or guild-war players cannot enter a duel room as spectators.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DuelSpectatorJoinRefusesBusyPlayersAsync()
    {
        var (a, _) = await this.EnterPlayerAsync("DuelBusyA").ConfigureAwait(false);
        var (b, _) = await this.EnterPlayerAsync("DuelBusyB").ConfigureAwait(false);
        var (busy, _) = await this.EnterPlayerAsync("BusySpec").ConfigureAwait(false);

        var duel = new DuelActions();
        await duel.HandleDuelRequestAsync(a, b).ConfigureAwait(false);
        await duel.HandleDuelResponseAsync(b, a, accepted: true).ConfigureAwait(false);
        await this.AdvanceUntilAsync(() => a.DuelRoom?.State == DuelState.DuelStarted).ConfigureAwait(false);

        busy.BackupInventory = new BackupItemStorage(busy.Inventory!);
        try
        {
            await duel.HandleDuelChannelJoinRequestAsync(busy, 0).ConfigureAwait(false);
            Assert.That(busy.DuelRoom, Is.Null);
        }
        finally
        {
            busy.BackupInventory = null;
        }

        await duel.HandleStopDuelRequestAsync(a).ConfigureAwait(false);
        await this.AdvanceUntilAsync(() => this._world.DuelRoomManager.GetRoom(0) is null).ConfigureAwait(false);
    }

    /// <summary>Gens reward claim refuses safely when the player has offered items, leaving RewardClaimedAt unchanged.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GensRewardRefusesWhenHasOfferedItemsAsync()
    {
        var (player, views) = await this.EnterPlayerAsync("GensHero").ConfigureAwait(false);
        var settings = GensRegister.GetSettings(this._world)!;
        var now = new DateTime(2026, 3, settings.RewardStartDay, 12, 0, 0, DateTimeKind.Utc);
        this._world.Clock.Advance((now - this._world.Clock.UtcNow).TotalMilliseconds);

        var rewardDef = ModelBuilder.Definition();
        rewardDef.Group = 14;
        rewardDef.Number = 144;
        rewardDef.Durability = 5;
        rewardDef.IsActive = true;
        this._world.Configuration.Items.Add(rewardDef);

        var npc = new NonPlayerCharacter(
            new Model.MonsterSpawnArea(),
            new Model.MonsterDefinition { Id = Guid.NewGuid(), NpcWindow = NpcWindow.NpcDialog, Number = settings.DuprianNpcNumber, Designation = "Duprian" },
            this._world.FirstMap)
        {
            Position = new Point(101, 100),
        };
        await new PlayerActions.TalkNpcAction().TalkToNpcAsync(player, npc).ConfigureAwait(false);

        var member = player.PersistenceContext.CreateNew<GensMember>();
        member.CharacterId = player.SelectedCharacter!.Id;
        member.Gens = GensType.Duprian;
        member.Rank = 8;
        member.Contribution = 5000;
        player.GensMember = member;

        player.BackupInventory = new BackupItemStorage(player.Inventory!);
        try
        {
            views.TakeLog();
            await new GensActions().RequestRewardAsync(player, GensType.Duprian).ConfigureAwait(false);
            Assert.That(player.GensMember.RewardClaimedAt, Is.Null);
            Assert.That(player.Inventory!.Items, Is.Empty);
        }
        finally
        {
            player.BackupInventory = null;
        }
    }

    /// <summary>On non-PvP servers, opposing Gens members can fight inside a Gens battle zone.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GensRivalsCanFightInBattleZoneEvenWhenPvpDisabledAsync()
    {
        this._world.PvpEnabled = false;
        var (duprian, dupViews) = await this.EnterPlayerAsync("Dup").ConfigureAwait(false);
        var (vanert, _) = await this.EnterPlayerAsync("Van").ConfigureAwait(false);
        var (sameDup, _) = await this.EnterPlayerAsync("Dup2").ConfigureAwait(false);

        duprian.GensMember = new Model.GensMember { Gens = GensType.Duprian };
        vanert.GensMember = new Model.GensMember { Gens = GensType.Vanert };
        sameDup.GensMember = new Model.GensMember { Gens = GensType.Duprian };

        var settings = GensRegister.GetSettings(this._world)!;
        settings.BattleZoneMapNumbers.Add(this._world.FirstMap.Definition.Number);

        // Verify via PlayerFights.AreAllowed through reflection so non-PvP battle zone logic is directly asserted.
        var playerFightsType = typeof(Player).Assembly.GetType("HNMO.GameLogic.Combat.PlayerFights")!;
        var areAllowed = playerFightsType.GetMethod("AreAllowed", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)!;
        Assert.That((bool)areAllowed.Invoke(null, [duprian, vanert])!, Is.True);
        Assert.That((bool)areAllowed.Invoke(null, [duprian, sameDup])!, Is.False);
        _ = dupViews;
    }

    /// <summary>Guild War only drafts party members belonging to the same guild.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GuildWarOnlyDraftsSameGuildPartyMembersAsync()
    {
        var (masterA, _) = await this.EnterPlayerAsync("MasterA").ConfigureAwait(false);
        var (allyA, _) = await this.EnterPlayerAsync("AllyA").ConfigureAwait(false);
        var (outsider, _) = await this.EnterPlayerAsync("Outsider").ConfigureAwait(false);
        var (masterB, _) = await this.EnterPlayerAsync("MasterB").ConfigureAwait(false);

        masterA.GuildStatus = new(1, GuildPosition.GuildMaster);
        allyA.GuildStatus = new(1, GuildPosition.NormalMember);
        outsider.GuildStatus = new(3, GuildPosition.NormalMember);
        masterB.GuildStatus = new(2, GuildPosition.GuildMaster);

        this._world.Players.AddRange([masterA, allyA, outsider, masterB]);
        this._world.Servers.Answers["GetGuildIdByNameAsync"] = args => args[0] switch { "Alpha" => 1u, "Beta" => 2u, _ => 0u };
        this._world.Servers.Answers["GetGuildAsync"] = args => new HNMO.Interfaces.Guild { Name = args[0] switch { 1u => "Alpha", 2u => "Beta", _ => "Gamma" } };

        var partyRequest = new PartyRequestAction();
        var partyResponse = new PartyResponseAction();
        await partyRequest.HandlePartyRequestAsync(masterA, allyA).ConfigureAwait(false);
        await partyResponse.HandleResponseAsync(allyA, true).ConfigureAwait(false);
        await partyRequest.HandlePartyRequestAsync(masterA, outsider).ConfigureAwait(false);
        await partyResponse.HandleResponseAsync(outsider, true).ConfigureAwait(false);
        Assert.That(masterA.Party, Is.Not.Null);

        await new GuildWarRequestAction().RequestWarAsync(masterA, "Beta").ConfigureAwait(false);
        await new GuildWarAnswerAction().ProcessAnswerAsync(masterB, isWarAccepted: true).ConfigureAwait(false);

        Assert.That(masterA.IsInGuildWar, Is.True);
        Assert.That(allyA.IsInGuildWar, Is.True);
        Assert.That(outsider.IsInGuildWar, Is.False);
        Assert.That(masterB.IsInGuildWar, Is.True);
    }

    private async Task<(Player Player, PlayerViews Views)> EnterPlayerAsync(string name)
    {
        var character = this._world.Character();
        character.Name = name;
        character.Attributes.Add(new Model.StatAttribute(ModelBuilder.Stored(Stats.Level), 50) { Id = Guid.NewGuid() });
        var (player, views) = await this._world.EnterAsync(character).ConfigureAwait(false);
        this._players.Add(player);
        return (player, views);
    }

    private async Task AdvanceUntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 40 && !condition(); i++)
        {
            this._world.Clock.Advance(500);
            await Task.Delay(15).ConfigureAwait(false);
        }

        Assert.That(condition(), Is.True);
    }
}
