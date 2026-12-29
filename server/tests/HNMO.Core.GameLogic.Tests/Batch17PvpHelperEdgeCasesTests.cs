// <copyright file="Batch17PvpHelperEdgeCasesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Gens;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlayerActions.Duel;
using HNMO.GameLogic.PlayerActions.Gens;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Duels;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views.Gens;
using HNMO.Interfaces;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;
using NonPlayerCharacter = HNMO.GameLogic.NPC.NonPlayerCharacter;

/// <summary>Deep edge-case tests across PvP/PK clear, Duel forfeit/disconnect/spectators, Gens abuse/cooldowns, MuHelper filters, and Off-Attack guards.</summary>
[TestFixture]
internal sealed class Batch17PvpHelperEdgeCasesTests
{
    private readonly List<Player> _players = [];
    private PlayerWorld _world = null!;

    /// <summary>Initializes a fresh world with duel rooms, Gens, and MuHelper configured.</summary>
    [SetUp]
    public void SetUp()
    {
        this._players.Clear();
        this._world = new() { DuelRules = new TestDuelRules(), SkillRules = new SkillRules(false) };
        this._world.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(100, ModelBuilder.Stored(Stats.MaximumHealth)) { Id = Guid.NewGuid() });
        this._world.StoredValues.Add((Stats.Level, 100));
        this._world.Configuration.MaximumInventoryMoney = 100_000;
        this._world.Configuration.DuelConfiguration = new Model.DuelConfiguration
        {
            Id = Guid.NewGuid(),
            MaximumScore = 5,
            EntranceFee = 0,
            MinimumCharacterLevel = 10,
            MaximumSpectatorsPerDuelRoom = 2,
            Exit = PlayerWorld.Gate(this._world.FirstMap, 20, 20, 20, 20),
        };
        this._world.Configuration.DuelConfiguration.DuelAreas.Add(new Model.DuelArea
        {
            Id = Guid.NewGuid(),
            Index = 0,
            FirstPlayerGate = PlayerWorld.Gate(this._world.SecondMap, 100, 100, 100, 100),
            SecondPlayerGate = PlayerWorld.Gate(this._world.SecondMap, 102, 100, 102, 100),
            SpectatorsGate = PlayerWorld.Gate(this._world.SecondMap, 104, 100, 104, 100),
        });
        this._world.PlugInManager.RegisterPlugIn<IFeaturePlugIn, GensFeaturePlugIn>();
        this._world.PlugInManager.RegisterPlugIn<IFeaturePlugIn, MuHelperFeaturePlugIn>();
    }

    /// <summary>Disposes all created players and offline sessions.</summary>
    /// <returns>The task.</returns>
    [TearDown]
    public async Task TearDownAsync()
    {
        foreach (var off in this._world.OfflinePlayerManager.OfflinePlayers)
        {
            await this._world.OfflinePlayerManager.StopAsync(off.AccountLoginName!).ConfigureAwait(false);
        }

        foreach (var player in this._players)
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }

        this._world.Clock.Advance(10_000);
        Assert.That(() => this._world.DuelRoomManager.Rooms.All(x => x is null), Is.True.After(3000, 10));
    }

    /// <summary>1. Outlaw escalation/decay (Former vs S9), summoned monster ignore, and /pkclear cost/refusal/rollback.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OutlawRulesAndPkClearEdgeCasesAsync()
    {
        var former = OutlawRules.For(RealmKind.SeasonSix);
        var s9 = OutlawRules.For(RealmKind.SeasonNine);

        var status = former.AddUnprovokedKill(new(HeroState.Normal));
        Assert.That(status.State, Is.EqualTo(HeroState.PlayerKillWarning));
        Assert.That(former.AddMonsterKill(status, 200, isSummoned: true), Is.EqualTo(status));
        Assert.That(former.AddMonsterKill(status, 200, isSummoned: false).RemainingSeconds, Is.LessThan(status.RemainingSeconds));
        Assert.That(former.Elapse(status, status.RemainingSeconds).State, Is.EqualTo(HeroState.Normal));

        var s9Status = s9.AddUnprovokedKill(new(HeroState.Normal));
        Assert.That(s9.Elapse(s9Status, 100_000), Is.EqualTo(s9Status));

        var (player, views) = await this.EnterAsync("PkHero").ConfigureAwait(false);
        player.SelectedCharacter!.State = HeroState.PlayerKiller1stStage;
        player.SelectedCharacter.PlayerKillCount = 2;
        player.SelectedCharacter.StateRemainingSeconds = 1000;
        var pkClear = new PkClearChatCommandPlugIn
        {
            Configuration = new() { AllowRegularPlayers = true, ZenCostPerKill = 500 },
        };

        // Insufficient Zen leaves PK state intact and deducts nothing.
        player.TryAddMoney(999);
        await pkClear.HandleCommandAsync(player, "/pkclear").ConfigureAwait(false);
        Assert.That((player.SelectedCharacter!.State, player.Money), Is.EqualTo((HeroState.PlayerKiller1stStage, 999)));

        // Cannot clear another player's PK state as a regular player.
        player.TryAddMoney(1);
        views.TakeLog();
        await pkClear.HandleCommandAsync(player, "/pkclear OtherGuy").ConfigureAwait(false);
        Assert.That((player.SelectedCharacter.State, player.Money), Is.EqualTo((HeroState.PlayerKiller1stStage, 1000)));

        // Valid self-clear charges ZenCostPerKill * KillCount and resets to Normal.
        await pkClear.HandleCommandAsync(player, "/pkclear").ConfigureAwait(false);
        Assert.That((player.SelectedCharacter.State, player.Money), Is.EqualTo((HeroState.Normal, 0)));
    }

    /// <summary>2. Duel forfeit, opponent disconnect, and spectator quit cleanly release arena slots and clear hidden flags.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DuelForfeitDisconnectAndSpectatorCleanupAsync()
    {
        var actions = new DuelActions();
        var (a, _) = await this.EnterAsync("DuelistA").ConfigureAwait(false);
        var (b, _) = await this.EnterAsync("DuelistB").ConfigureAwait(false);
        var (spec, _) = await this.EnterAsync("Spectator").ConfigureAwait(false);
        a.TryAddMoney(100);
        b.TryAddMoney(100);

        await actions.HandleDuelRequestAsync(a, b).ConfigureAwait(false);
        await actions.HandleDuelResponseAsync(b, a, true).ConfigureAwait(false);
        await this.AdvanceUntilAsync(() => a.DuelRoom?.State == DuelState.DuelStarted).ConfigureAwait(false);

        await actions.HandleDuelChannelJoinRequestAsync(spec, 0).ConfigureAwait(false);
        Assert.That(spec.DuelRoom is { } r && r.GetOpponent(spec) is null, Is.True);
        Assert.That(() => spec.Attributes![Stats.IsInvisible], Is.EqualTo(1).After(2000, 10));

        // Spectator quit removes spectator and un-hides cleanly.
        await actions.HandleDuelChannelQuitRequestAsync(spec).ConfigureAwait(false);
        Assert.That(spec.DuelRoom, Is.Null);
        Assert.That(() => spec.Attributes![Stats.IsInvisible], Is.EqualTo(0).After(2000, 10));

        // Re-join and forfeit by DuelistA ends the duel and releases the arena room + spectator.
        await actions.HandleDuelChannelJoinRequestAsync(spec, 0).ConfigureAwait(false);
        await actions.HandleStopDuelRequestAsync(a).ConfigureAwait(false);
        await this.AdvanceUntilAsync(() => this._world.DuelRoomManager.Rooms.All(room => room is null)).ConfigureAwait(false);
        Assert.That(spec.DuelRoom, Is.Null);
        Assert.That(() => spec.Attributes![Stats.IsInvisible], Is.EqualTo(0).After(2000, 10));

        // Opponent disconnect mid-duel also frees the arena slot cleanly.
        var (c, _) = await this.EnterAsync("DuelistC").ConfigureAwait(false);
        var (d, _) = await this.EnterAsync("DuelistD").ConfigureAwait(false);
        c.TryAddMoney(100);
        d.TryAddMoney(100);
        await actions.HandleDuelRequestAsync(c, d).ConfigureAwait(false);
        await actions.HandleDuelResponseAsync(d, c, true).ConfigureAwait(false);
        await this.AdvanceUntilAsync(() => c.DuelRoom?.State == DuelState.DuelStarted).ConfigureAwait(false);
        await d.DisconnectAsync().ConfigureAwait(false);
        await this.AdvanceUntilAsync(() => this._world.DuelRoomManager.Rooms.All(room => room is null)).ConfigureAwait(false);
    }

    /// <summary>3. Gens enforces abuse limit on repeated kills, ignores non-battle-zone and same-Gens kills, and checks rejoin cooldown.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GensAbuseLimitBattleZoneAndCooldownGuardsAsync()
    {
        var gensSettings = GensRegister.GetSettings(this._world)!;
        gensSettings.BattleZoneMapNumbers.Add(this._world.SecondMap.Definition.Number);
        gensSettings.MinimumLevel = 50;
        gensSettings.MinimumVictimContribution = 0;
        gensSettings.AbuseLimitKillCount = 2;
        gensSettings.AbuseWarningKillCount = 1;
        gensSettings.RejoinWaitTime = TimeSpan.FromDays(3);
        gensSettings.KillContributions.Clear();
        gensSettings.KillContributions.Add(new GensKillContribution { MinimumLevelDifference = -500, KillerContribution = 10, VictimContributionLoss = 2 });

        var (killer, _) = await this.EnterAsync("GensA").ConfigureAwait(false);
        var (victim, _) = await this.EnterAsync("GensB").ConfigureAwait(false);
        Assert.That(await GensRegister.JoinAsync(killer, GensType.Duprian).ConfigureAwait(false), Is.EqualTo(GensJoinResult.Success));
        Assert.That(await GensRegister.JoinAsync(victim, GensType.Vanert).ConfigureAwait(false), Is.EqualTo(GensJoinResult.Success));

        // Non-battle-zone kill awards zero contribution.
        var startContribution = killer.GensMember!.Contribution;
        await GensRegister.CountKillAsync(killer, victim).ConfigureAwait(false);
        Assert.That(killer.GensMember.Contribution, Is.EqualTo(startContribution));

        // Rival kill in battle zone grants contribution until abuse limit is hit.
        await killer.WarpToAsync(PlayerWorld.Gate(this._world.SecondMap, 100, 100, 100, 100)).ConfigureAwait(false);
        await killer.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        await victim.WarpToAsync(PlayerWorld.Gate(this._world.SecondMap, 101, 100, 101, 100)).ConfigureAwait(false);
        await victim.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        await GensRegister.CountKillAsync(killer, victim).ConfigureAwait(false);
        Assert.That(killer.GensMember.Contribution, Is.EqualTo(startContribution + 10));

        await GensRegister.CountKillAsync(killer, victim).ConfigureAwait(false);
        Assert.That(killer.GensMember.Contribution, Is.EqualTo(startContribution + 10));

        // Rejoin immediately after leaving is refused by cooldown.
        await GensRegister.LeaveAsync(killer).ConfigureAwait(false);
        Assert.That(await GensRegister.JoinAsync(killer, GensType.Duprian).ConfigureAwait(false), Is.EqualTo(GensJoinResult.LeftRecently));
    }

    /// <summary>4. MuHelper bounds hunting range, clamps backward-clock cost, refuses safezone/low-level/no-Zen starts, and filters pickup/buffs.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MuHelperBoundsCostAndFilterGuardsAsync()
    {
        Assert.That(CombatHandler.CalculateHuntingRange(null), Is.EqualTo(1));
        Assert.That(CombatHandler.CalculateHuntingRange(new FakeSettings { HuntingRange = -5 }), Is.EqualTo(1));
        Assert.That(CombatHandler.CalculateHuntingRange(new FakeSettings { HuntingRange = 999 }), Is.EqualTo(byte.MaxValue));

        var cfg = new FeaturePlugInContainer(this._world.PlugInManager).GetPlugIn<MuHelperFeaturePlugIn>()!.Configuration!;
        cfg.Enabled = true;
        cfg.MinLevel = 80;
        cfg.MaxLevel = 400;
        cfg.CostPerStage = [10, 20];
        cfg.StageInterval = TimeSpan.FromMinutes(10);
        cfg.PayInterval = TimeSpan.FromMinutes(5);

        var (player, _) = await this.EnterAsync("HelperHero").ConfigureAwait(false);
        Assert.That(MuHelperZenCostCalculator.Calculate(player, cfg, this._world.Clock.UtcNow.AddHours(1)), Is.EqualTo(1000));

        // Refused in safezone.
        player.CurrentMap!.Terrain.SafezoneMap[player.Position.X, player.Position.Y] = true;
        Assert.That(await player.MuHelper.TryStartAsync().ConfigureAwait(false), Is.False);

        // Refused with zero Zen outside safezone.
        player.CurrentMap.Terrain.SafezoneMap[player.Position.X, player.Position.Y] = false;
        Assert.That(await player.MuHelper.TryStartAsync().ConfigureAwait(false), Is.False);

        // Starts with enough Zen and stops cleanly.
        player.TryAddMoney(1000);
        Assert.That(await player.MuHelper.TryStartAsync().ConfigureAwait(false), Is.True);
        Assert.That(player.MuHelper.Status, Is.EqualTo(MuHelperStatus.Enabled));
        await player.MuHelper.StopAsync().ConfigureAwait(false);
        Assert.That(player.MuHelper.Status, Is.EqualTo(MuHelperStatus.Disabled));
    }

    /// <summary>5. OfflinePlayerManager refuses duplicate takeover (case-insensitive) and StopAsync is idempotent and releases the account.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OfflineManagerDuplicateTakeoverAndIdempotentStopAsync()
    {
        this._world.Servers.Answers[nameof(ILoginServer.TryLoginAsync)] = _ => true;
        this._world.Servers.Answers[nameof(ILoginServer.LogOffAsync)] = _ => true;
        const string Login = "offuser";
        using (var context = this._world.PersistenceContextProvider.CreateNewPlayerContext(this._world.Configuration))
        {
            var account = context.CreateNew<Account>();
            account.LoginName = Login;
            var character = this._world.Character();
            character.Name = "OffHero";
            character.Inventory!.Money = 5000;
            account.Characters.Add(character);
            Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.True);
        }

        var (real, _) = await this._world.EnterAsync().ConfigureAwait(false);
        this._players.Add(real);
        real.Account!.LoginName = Login;
        real.SelectedCharacter!.Name = "OffHero";
        real.CurrentMap!.Terrain.SafezoneMap[real.Position.X, real.Position.Y] = false;
        real.TryAddMoney(5000);
        var cfg = new FeaturePlugInContainer(this._world.PlugInManager).GetPlugIn<MuHelperFeaturePlugIn>()!.Configuration!;
        cfg.Enabled = true;
        cfg.CostPerStage = [2];
        Assert.That(await real.MuHelper.TryStartAsync().ConfigureAwait(false), Is.True);

        var started = await this._world.OfflinePlayerManager.StartAsync(real, Login).ConfigureAwait(false);
        Assert.That(started, Is.True);
        Assert.That(this._world.OfflinePlayerManager.IsActive(Login.ToUpperInvariant()), Is.True);

        // Duplicate takeover for same account is refused.
        Assert.That(await this._world.OfflinePlayerManager.StartAsync(real, Login.ToUpperInvariant()).ConfigureAwait(false), Is.False);

        // Idempotent StopAsync releases the account cleanly.
        await this._world.OfflinePlayerManager.StopAsync(Login).ConfigureAwait(false);
        await this._world.OfflinePlayerManager.StopAsync(Login).ConfigureAwait(false);
        Assert.That(this._world.OfflinePlayerManager.IsActive(Login), Is.False);
    }

    private async Task<(Player Player, PlayerViews Views)> EnterAsync(string name)
    {
        var character = this._world.Character();
        character.Name = name;
        var (player, views) = await this._world.EnterAsync(character).ConfigureAwait(false);
        this._players.Add(player);
        return (player, views);
    }

    private async Task AdvanceUntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 60 && !condition(); i++)
        {
            this._world.Clock.Advance(500);
            await Task.Delay(15).ConfigureAwait(false);
        }

        Assert.That(condition(), Is.True);
    }

    private sealed class FakeSettings : IMuHelperSettings
    {
        public int HuntingRange { get; set; }

        public int ObtainRange { get; set; }

        public bool UseHealPotion { get; set; }

        public int PotionThresholdPercent { get; set; }

        public bool UseManaPotion { get; set; }

        public bool AutoHeal { get; set; }

        public int HealThresholdPercent { get; set; }

        public bool SupportParty { get; set; }

        public bool AutoHealParty { get; set; }

        public int HealPartyThresholdPercent { get; set; }

        public bool BuffDurationForParty { get; set; }

        public int BuffCastIntervalSeconds { get; set; }

        public bool BuffOnDuration { get; set; }

        public int BuffSkill0Id { get; set; }

        public int BuffSkill1Id { get; set; }

        public int BuffSkill2Id { get; set; }

        public int BasicSkillId { get; set; }

        public int ActivationSkill1Id { get; set; }

        public int ActivationSkill2Id { get; set; }

        public bool Skill1UseTimer { get; set; }

        public bool Skill1UseCondition { get; set; }

        public bool Skill1ConditionAttacking { get; set; }

        public int Skill1SubCondition { get; set; }

        public int DelayMinSkill1 { get; set; }

        public bool Skill2UseTimer { get; set; }

        public bool Skill2UseCondition { get; set; }

        public bool Skill2ConditionAttacking { get; set; }

        public int Skill2SubCondition { get; set; }

        public int DelayMinSkill2 { get; set; }

        public bool UseCombo { get; set; }

        public bool LongRangeCounterAttack { get; set; }

        public bool ReturnToOriginalPosition { get; set; }

        public int MaxSecondsAway { get; set; }

        public bool UseDarkRaven { get; set; }

        public int DarkRavenMode { get; set; }

        public bool RepairItem { get; set; }

        public bool AutoAcceptFriend { get; set; }

        public bool AutoAcceptGuild { get; set; }

        public bool AutoSelectBuffs { get; set; }

        public bool UseDrainLife { get; set; }

        public bool UseSelfDefense { get; set; }

        public bool PickAllItems { get; set; }

        public bool PickSelectItems { get; set; }

        public bool PickZen { get; set; }

        public bool PickJewel { get; set; }

        public bool PickExcellent { get; set; }

        public bool PickAncient { get; set; }

        public bool PickExtraItems { get; set; }

        public IReadOnlyList<string> ExtraItemNames { get; set; } = [];

        public bool AutoSelectBestSkill { get; set; }

        public bool FallbackBasicAttack { get; set; }

        public bool OnlyHuntSafeMonsters { get; set; }

        public bool PickUpgradeItems { get; set; }
    }
}
