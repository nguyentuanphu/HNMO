// <copyright file="Batch56EndgameAndPrizesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Reflection;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.Crywolf;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.MiniGames;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ExtraEventPrizes;
using HNMO.GameLogic.PlugIns.InvasionEvents;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.Raklion;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;
using HNMO.Interfaces;
using HNMO.Persistence;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for Batch #56 Track B Group 2 (Points 14–18): Kanturu sleeping tower, prize safety, Crywolf hero reward box, Raklion missing boss &amp; dead removal, and ExtraEventPrizes across all 7 events.</summary>
[TestFixture]
internal sealed class Batch56EndgameAndPrizesTests : MiniGameRunTestBase
{
    /// <summary>Point 14: when an empty tower-only Kanturu game sleeps after 5 minutes, its stored end stays intact and a player arriving before expiry reopens it with remaining time.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Point14_KanturuSleepingTowerKeepsStoredEndAndReopensAsync()
    {
        this.EventMap.Number = 39;
        var definition = this.Define(MiniGameType.Kanturu, x =>
        {
            x.Name = "Kanturu";
            x.MapCreationPolicy = MiniGameMapCreationPolicy.Shared;
            x.MaximumPlayerCount = 15;
            x.EnterDuration = TimeSpan.FromMinutes(5);
            x.GameDuration = TimeSpan.FromMinutes(135);
            x.ExitDuration = TimeSpan.FromMinutes(1);
            x.MinimumCharacterLevel = 0;
            x.MinimumSpecialCharacterLevel = 0;
        });
        this.World.Configuration.MiniGameDefinitions.Add(definition);
        var start = new KanturuStartPlugIn { Configuration = KanturuStartConfiguration.Default };
        start.Configuration.TowerOpenUntilUtc = this.World.Clock.UtcNow.AddMinutes(8);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IPeriodicMiniGameStartPlugIn>(start);

        var first = (KanturuGame)(await start.GetMiniGameContextAsync(this.Game, definition).ConfigureAwait(false))!;
        await this.UntilAsync(() => first.State == MiniGameState.Playing).ConfigureAwait(false);

        // Let the empty tower sleep after TowerWaitTime (5 minutes).
        await this.PassAsync(5 * Minute).ConfigureAwait(false);
        await this.UntilAsync(() => first.State == MiniGameState.Ended).ConfigureAwait(false);

        Assert.That(start.Configuration.TowerOpenUntilUtc, Is.EqualTo(this.World.Clock.UtcNow.AddMinutes(3)));

        // Reopen 1 minute later (2 minutes remaining) before expiry.
        this.World.Clock.Advance(Minute);
        var reopened = (KanturuGame)(await start.GetMiniGameContextAsync(this.Game, definition).ConfigureAwait(false))!;
        await this.UntilAsync(() => reopened.State == MiniGameState.Playing).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(reopened, Is.Not.SameAs(first));
            Assert.That(reopened.SkipMapEntryRequirements, Is.True);
            Assert.That(start.Configuration.TowerOpenUntilUtc, Is.EqualTo(this.World.Clock.UtcNow.AddMinutes(2)));
        });

        await start.DisposeRunningGamesAsync(this.Game).ConfigureAwait(false);
    }

    /// <summary>Point 15: when Illusion Temple default winner prize storage returns Uncertain, nothing drops on the ground and an error is logged.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Point15_IllusionTempleUncertainKeepNeverDropsAndLogsErrorAsync()
    {
        var rewardDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 13, Name = "Bless", Width = 1, Height = 1, Durability = 1, IsActive = true, DropsFromMonsters = true };
        this.World.Configuration.Items.Add(rewardDef);
        var rules = new StubMiniGameRules { KeepResult = RewardCaseResult.Uncertain };
        await this.Game.DisposeAsync().ConfigureAwait(false);
        this.Game = new(this.World.Configuration, this.World.PersistenceContextProvider, this.World.PlugInManager, this.World, RealmKind.SeasonNine, this.World.Clock) { MiniGameRules = rules };

        var definition = this.Define(MiniGameType.IllusionTemple, x => x.MapCreationPolicy = MiniGameMapCreationPolicy.Shared);
        var (player, _, game) = await this.JoinAsync(definition, "UncertainWinner").ConfigureAwait(false);
        while (await player.Inventory!.AddItemAsync(new Model.Item { Id = Guid.NewGuid(), Definition = rewardDef, Durability = 1 }).ConfigureAwait(false))
        {
            // Fill inventory.
        }

        var method = typeof(IllusionTempleGame).GetMethod("GiveDefaultWinnerPrizeAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        await ((ValueTask)method.Invoke(game, [player])!).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(rules.Calls, Has.Count.EqualTo(1));
            Assert.That(game.Map.GetObjects().OfType<DroppedItem>(), Is.Empty);
            Assert.That(this.World.Logger.Errors, Is.Not.Empty);
        });
        this.World.Logger.Errors.Clear();
    }

    /// <summary>Point 15: a failed ranking save in ScoredMiniGame never touches already-given prizes, logs the error, and still invokes IMiniGameEndedPlugIn.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Point15_ScoredMiniGameFailedRankingSavePreservesPrizesAndRunsHooksAsync()
    {
        var endedHook = new RecordingMiniGameEndedPlugIn();
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IMiniGameEndedPlugIn>(endedHook);

        var proxy = DispatchProxy.Create<IPersistenceContextProvider, ThrowingRankingProvider>();
        var failing = (ThrowingRankingProvider)(object)proxy;
        failing.Inner = this.World.PersistenceContextProvider;
        this.World.PersistenceContextProvider = proxy;
        await this.Game.DisposeAsync().ConfigureAwait(false);
        this.Game = this.Create();

        var definition = this.Define(MiniGameType.DevilSquare, x =>
        {
            x.GameLevel = 1;
            x.MapCreationPolicy = MiniGameMapCreationPolicy.Shared;
            x.SaveRankingStatistics = true;
            x.Rewards.Add(new Model.MiniGameReward { Id = Guid.NewGuid(), RewardType = MiniGameRewardType.Money, RewardAmount = 75_000, Rank = 1 });
        });
        this.World.Configuration.MaximumInventoryMoney = 10_000_000;

        var (player, _, game) = await this.JoinAsync(definition, "RankedHero").ConfigureAwait(false);
        var moneyBefore = player.Money;
        await this.BeginAsync(game).ConfigureAwait(false);
        game.FinishEvent();
        await this.UntilAsync(() => endedHook.EndedGames.Count == 1).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.Money - moneyBefore, Is.EqualTo(75_000));
            Assert.That(endedHook.EndedGames, Has.Count.EqualTo(1));
            Assert.That(this.World.Logger.Errors, Is.Not.Empty);
        });
        this.World.Logger.Errors.Clear();
    }

    /// <summary>Point 16: Crywolf hero prizes are stored at EndBattleAsync (not CleanUpAsync) and route to the reward box (or durable pending store on Refused) for full bag, dead, or other map; Uncertain never drops.</summary>
    /// <returns>The task.</returns>
    [TestCase(RewardCaseResult.Added)]
    [TestCase(RewardCaseResult.Uncertain)]
    [TestCase(RewardCaseResult.Refused)]
    public async Task Point16_CrywolfHeroPrizesUseRewardBoxOrPendingStoreAtEndBattleAsync(RewardCaseResult keepResult)
    {
        var rewardDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 13, Name = "Bless", Width = 1, Height = 1, Durability = 1 };
        this.World.Configuration.Items.Add(rewardDef);
        this.World.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(100, ModelBuilder.Stored(Stats.MaximumHealth)) { Id = Guid.NewGuid() });
        this.World.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(1, ModelBuilder.Stored(Stats.DamageReceiveDecrement)) { Id = Guid.NewGuid() });
        this.EventMap.Number = 34;
        this.World.Configuration.Maps.Add(this.EventMap);
        for (short i = 0; i < 3; i++)
        {
            var data = new byte[3 + (256 * 256)];
            data[3] = i == 0 ? (byte)0 : i == 1 ? (byte)4 : (byte)8;
            this.EventMap.TerrainVariants.Add(new Model.GameMapTerrainVariant { Id = Guid.NewGuid(), Number = i, TerrainData = data });
        }

        this.World.Configuration.MagicEffects.Add(new Model.MagicEffectDefinition { Id = Guid.NewGuid(), Number = 61, SubType = 61, StopByDeath = true });
        this.AddPassiveNpc(250, 200);
        this.AddPassiveNpc(406, 210);
        this.AddPassiveNpc(CrywolfEventDefinition.CreateDefault().StatueNumber, 90);
        for (var i = 0; i < 5; i++)
        {
            this.AddPassiveNpc((short)(205 + i), (byte)(100 + (10 * i)));
        }

        this.Spawn(340, SpawnTrigger.OnceAtWaveStart, 1);
        this.Spawn(349, SpawnTrigger.OnceAtWaveStart, 5);

        var rules = new StubMiniGameRules { KeepResult = keepResult };
        await this.Game.DisposeAsync().ConfigureAwait(false);
        this.Game = new(this.World.Configuration, this.World.PersistenceContextProvider, this.World.PlugInManager, this.World, RealmKind.SeasonSix, this.World.Clock) { MiniGameRules = rules };

        var plugIn = new CrywolfPlugIn { Configuration = (CrywolfEventDefinition)new CrywolfPlugIn().CreateDefaultConfig() };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IObjectAddedToMapPlugIn>(plugIn);
        this.World.Class.Number = 10;

        var elf = await this.EnterAsync("FullBagElf").ConfigureAwait(false);
        elf.Attributes!.AddElement(new AttributeSystem.SimpleElement(260 - elf.Attributes[Stats.Level]), Stats.Level);
        await elf.WarpToAsync(new Model.ExitGate { Id = Guid.NewGuid(), Map = this.EventMap, X1 = 100, X2 = 100, Y1 = 100, Y2 = 100 }).ConfigureAwait(false);
        await elf.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        while (await elf.Inventory!.AddItemAsync(new Model.Item { Id = Guid.NewGuid(), Definition = rewardDef, Durability = 1 }).ConfigureAwait(false))
        {
            // Fill bag so both contractor and hero rewards cannot enter directly.
        }

        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        plugIn.ForceStart();
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        this.World.Clock.Advance(600_000);
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        this.World.Clock.Advance(300_000);
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);

        var context = CrywolfPlugIn.GetContext(this.Game)!;
        var fortress = this.Game.Maps.Single(x => x.Definition == this.EventMap);
        var altar = fortress.GetObjects().OfType<NonPlayerCharacter>().First(x => x.Definition.Number == 205);
        Assert.That(await context.ContractAltarAsync(elf, altar.Id).ConfigureAwait(false), Is.EqualTo(CrywolfContractResult.Success));
        this.World.Clock.Advance(5_000);
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        this.World.Clock.Advance(145_000);
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        this.World.Clock.Advance(600_000);
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);

        var balgass = fortress.GetObjects().OfType<AttackableNpcBase>().First(x => x.Definition.Number == 349);
        await KillAsync(balgass, elf).ConfigureAwait(false);

        var pending = MiniGameRefundStore.ForContext(this.Game).GetPendingForCharacter(elf.SelectedCharacter!.Id);
        Assert.Multiple(() =>
        {
            Assert.That(context.State, Is.EqualTo(CrywolfState.End));
            Assert.That(rules.Calls, Has.Count.EqualTo(2));
            Assert.That(fortress.GetObjects().OfType<DroppedItem>(), Is.Empty);
            Assert.That(pending, Has.Count.EqualTo(keepResult == RewardCaseResult.Refused ? 2 : 0));
            Assert.That(pending.All(r => r.IsReward), Is.True);
        });

        // Clean-up must NOT deliver any additional hero prizes.
        this.World.Clock.Advance(15_000);
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(rules.Calls, Has.Count.EqualTo(2));
            Assert.That(fortress.GetObjects().OfType<DroppedItem>(), Is.Empty);
        });

        if (keepResult == RewardCaseResult.Refused)
        {
            // Free 2 slots and confirm durable pending delivery succeeds in the player's save turn.
            var toRemove = elf.Inventory.Items.Take(2).ToList();
            foreach (var item in toRemove)
            {
                await elf.Inventory.RemoveItemAsync(item).ConfigureAwait(false);
            }

            var delivered = await MiniGameRefundStore.ForContext(this.Game).DeliverForPlayerAsync(elf).ConfigureAwait(false);
            Assert.That(delivered, Is.EqualTo(2));
            Assert.That(MiniGameRefundStore.ForContext(this.Game).GetPendingForCharacter(elf.SelectedCharacter.Id), Is.Empty);
        }

        if (keepResult == RewardCaseResult.Uncertain)
        {
            Assert.That(this.World.Logger.Errors, Is.Not.Empty);
            this.World.Logger.Errors.Clear();
        }
    }

    /// <summary>Point 17: when Selupan cannot appear, an error is logged and the fight ends as won with the usual closing time; dead players are removed once the hatchery closes.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Point17_RaklionMissingBossLogsAndDeadPlayerRemovedFromClosedHatcheryAsync()
    {
        this.World.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(100, ModelBuilder.Stored(Stats.MaximumHealth)) { Id = Guid.NewGuid() });
        this.World.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(1, ModelBuilder.Stored(Stats.DamageReceiveDecrement)) { Id = Guid.NewGuid() });
        this.EventMap.Number = 58;
        this.World.SecondMap.Definition.Number = 57;
        this.World.Configuration.Maps.Add(this.EventMap);
        if (!this.World.Configuration.Maps.Contains(this.World.SecondMap.Definition))
        {
            this.World.Configuration.Maps.Add(this.World.SecondMap.Definition);
        }

        this.World.SecondMap.Definition.ExitGates.Add(new Model.ExitGate { Id = Guid.NewGuid(), Map = this.World.SecondMap.Definition, X1 = 50, X2 = 50, Y1 = 51, Y2 = 51, IsSpawnGate = true });
        this.World.SecondMap.Definition.TerrainData![3 + (51 * 256) + 50] = 1;

        this.Spawn(459, SpawnTrigger.OnceAtWaveStart, 2);
        this.EventMap.MonsterSpawns.Single().MonsterDefinition!.IsActive = false;
        var plugIn = new RaklionPlugIn { Configuration = (RaklionEventDefinition)new RaklionPlugIn().CreateDefaultConfig() };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IObjectAddedToMapPlugIn>(plugIn);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IObjectRemovedFromMapPlugIn>(plugIn);

        var deadPlayer = await this.EnterAsync("DeadInHatchery").ConfigureAwait(false);
        await this.Game.GetMapAsync(this.EventMap).ConfigureAwait(false);
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        await deadPlayer.WarpToAsync(new Model.ExitGate { Id = Guid.NewGuid(), Map = this.EventMap, X1 = 20, X2 = 20, Y1 = 20, Y2 = 20 }).ConfigureAwait(false);
        await deadPlayer.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);

        var context = RaklionPlugIn.GetContext(this.Game)!;

        // Wait for Selupan to fail to appear (5s Standby).
        this.World.Clock.Advance(5_000);
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        var expectedClosedUntil = this.World.Clock.UtcNow + plugIn.Configuration.HatcheryOpenDelay;

        Assert.Multiple(() =>
        {
            Assert.That(context.State, Is.EqualTo(RaklionState.Notify4));
            Assert.That(context.SelupanState, Is.EqualTo(SelupanState.Dead));
            Assert.That(plugIn.Configuration.HatcheryClosedUntilUtc, Is.EqualTo(expectedClosedUntil));
            Assert.That(this.World.Logger.Errors, Is.Not.Empty);
            Assert.That(this.World.Logger.Messages.Any(m => m.Contains("Selupan", StringComparison.Ordinal)), Is.True);
        });

        // Advance to just before PlayerRemovalDelay, kill player into PlayerState.Dead (before the 5s auto-respawn fires), then cross removal time.
        this.World.Clock.Advance(299_000);
        using var killer = new Monster(new Model.MonsterSpawnArea(), Npc(460), deadPlayer.CurrentMap!, RealmKind.SeasonSix, clock: this.World.Clock);
        await deadPlayer.TakeHitAsync(new HitResult(new HitInfo(100_000, 0, 0)), killer).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(deadPlayer.IsAlive, Is.False);
            Assert.That(deadPlayer.CurrentMap!.Definition.Number, Is.EqualTo(58));
        });

        this.World.Clock.Advance(1_000);
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        await deadPlayer.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(deadPlayer.CurrentMap!.Definition.Number, Is.EqualTo(57));
            Assert.That(deadPlayer.Position.X, Is.EqualTo(50));
            Assert.That(deadPlayer.Position.Y, Is.EqualTo(51));
        });
        this.World.Logger.Errors.Clear();
    }

    /// <summary>Point 18: ExtraEventPrizesPlugIn awards Zen-only prizes across all 7 events, once per event and player, and retries cleanly after a transient failure.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Point18_ExtraEventPrizesWorkForAllSevenEventsOncePerEventAndPlayerAsync()
    {
        this.World.Configuration.MaximumInventoryMoney = 10_000_000;
        var extra = new ExtraEventPrizesPlugIn
        {
            Configuration = new ExtraEventPrizesConfiguration
            {
                Enabled = true,
                BloodCastle = new HnmoRewardConfig { Zen = 1_000 },
                DevilSquare = new HnmoRewardConfig { Zen = 2_000 },
                ChaosCastle = new HnmoRewardConfig { Zen = 4_000 },
                Kanturu = new HnmoRewardConfig { Zen = 8_000 },
                Crywolf = new HnmoRewardConfig { Zen = 16_000 },
                Invasion = new HnmoRewardConfig { Zen = 32_000 },
                CastleSiege = new HnmoRewardConfig { Zen = 64_000 },
            },
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(extra);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IMiniGameEndedPlugIn>(extra);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<ICastleSiegeStateChangedPlugIn>(extra);

        var (player, _, dsGame) = await this.JoinAsync(this.Define(MiniGameType.DevilSquare, x => x.MapCreationPolicy = MiniGameMapCreationPolicy.Shared), "AllSevenHero").ConfigureAwait(false);
        var other = await this.EnterAsync("Loser").ConfigureAwait(false);

        // 1. BloodCastle (only when winner exists).
        var bcDef = this.Define(MiniGameType.BloodCastle, x => x.MapCreationPolicy = MiniGameMapCreationPolicy.Shared);
        var bcGame = new BloodCastleGame(bcDef, this.Game);
        await extra.MiniGameEndedAsync(bcGame, null, [player]).ConfigureAwait(false);
        Assert.That(player.Money, Is.EqualTo(0));
        await extra.MiniGameEndedAsync(bcGame, player, [player]).ConfigureAwait(false);
        await extra.MiniGameEndedAsync(bcGame, player, [player]).ConfigureAwait(false);
        Assert.That(player.Money, Is.EqualTo(1_000));

        // 2. DevilSquare (all finishers, idempotent).
        await extra.MiniGameEndedAsync(dsGame, null, [player]).ConfigureAwait(false);
        await extra.MiniGameEndedAsync(dsGame, null, [player]).ConfigureAwait(false);
        Assert.That(player.Money, Is.EqualTo(3_000));

        // 3. ChaosCastle (winner only, idempotent).
        var ccDef = this.Define(MiniGameType.ChaosCastle, x => x.MapCreationPolicy = MiniGameMapCreationPolicy.Shared);
        var ccGame = new ChaosCastleGame(ccDef, this.Game);
        await extra.MiniGameEndedAsync(ccGame, player, [player, other]).ConfigureAwait(false);
        await extra.MiniGameEndedAsync(ccGame, player, [player, other]).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(player.Money, Is.EqualTo(7_000));
            Assert.That(other.Money, Is.EqualTo(0));
        });

        // 4. Kanturu (won battle awards once; tower-only game does NOT award).
        var kDef = this.Define(MiniGameType.Kanturu, x => x.MapCreationPolicy = MiniGameMapCreationPolicy.Shared);
        var towerOnly = new KanturuGame(kDef, this.Game, null, this.World.Clock.UtcNow.AddHours(1));
        await extra.MiniGameEndedAsync(towerOnly, null, [player]).ConfigureAwait(false);
        Assert.That(player.Money, Is.EqualTo(7_000));

        var kBattle = new KanturuGame(kDef, this.Game, null, null);
        typeof(KanturuGame).GetField("_outcome", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(kBattle, 1);
        await extra.MiniGameEndedAsync(kBattle, null, [player]).ConfigureAwait(false);
        await extra.MiniGameEndedAsync(kBattle, null, [player]).ConfigureAwait(false);
        Assert.That(player.Money, Is.EqualTo(15_000));

        // 5. Crywolf (direct idempotent check via TryAwardAsync with Zen-only).
        Assert.That(await ExtraEventPrizesPlugIn.TryAwardAsync(player, ExtraEventPrizeKind.Crywolf, "extraprize:Crywolf:run1:p1").ConfigureAwait(false), Is.True);
        Assert.That(await ExtraEventPrizesPlugIn.TryAwardAsync(player, ExtraEventPrizeKind.Crywolf, "extraprize:Crywolf:run1:p1").ConfigureAwait(false), Is.False);
        Assert.That(player.Money, Is.EqualTo(31_000));

        // 6. Invasion boss kill (via BaseInvasionPlugIn).
        var invasion = new TestInvasionPlugIn();
        var invState = (InvasionGameServerState)typeof(BaseInvasionPlugIn<PeriodicInvasionConfiguration>)
            .GetMethod("CreateState", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(invasion, [this.Game])!;
        typeof(PeriodicTaskBasePlugIn<PeriodicInvasionConfiguration, InvasionGameServerState>)
            .GetField("_states", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(invasion)!
            .GetType()
            .GetMethod("AddOrUpdate")?
            .Invoke(
                typeof(PeriodicTaskBasePlugIn<PeriodicInvasionConfiguration, InvasionGameServerState>)
                    .GetField("_states", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .GetValue(invasion)!,
                [this.Game, invState]);
        using var boss = new Monster(new Model.MonsterSpawnArea(), Npc(42), player.CurrentMap!, RealmKind.SeasonSix, clock: this.World.Clock);
        var mobCfg = new InvasionSpawnConfiguration { MonsterId = 42, Count = 1, AnnounceDeath = true };
        var monsters = (System.Collections.Concurrent.ConcurrentDictionary<NonPlayerCharacter, InvasionSpawnConfiguration>)
            typeof(InvasionGameServerState).GetProperty("Monsters", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(invState)!;
        monsters.TryAdd(boss, mobCfg);
        await invasion.AttackableGotKilledAsync(boss, player).ConfigureAwait(false);
        monsters.TryAdd(boss, mobCfg);
        await invasion.AttackableGotKilledAsync(boss, player).ConfigureAwait(false);
        Assert.That(player.Money, Is.EqualTo(63_000));

        // Transient failure (Zen limit) must NOT burn the grant reference.
        this.World.Configuration.MaximumInventoryMoney = 63_000;
        Assert.That(await ExtraEventPrizesPlugIn.TryAwardAsync(player, ExtraEventPrizeKind.BloodCastle, "extraprize:retry:1").ConfigureAwait(false), Is.False);
        this.World.Configuration.MaximumInventoryMoney = 10_000_000;
        Assert.That(await ExtraEventPrizesPlugIn.TryAwardAsync(player, ExtraEventPrizeKind.BloodCastle, "extraprize:retry:1").ConfigureAwait(false), Is.True);
        Assert.That(player.Money, Is.EqualTo(64_000));

        // 7. CastleSiege victory (via ICastleSiegeStateChangedPlugIn, idempotent).
        await using var serverGame = new ServerGame(this.World, 0, RealmKind.SeasonSix);
        var ownerGuild = Guid.NewGuid();
        const uint ownerGuildNumber = 42;
        this.World.Servers.Answers["GetPersistentGuildIdAsync"] = x => (uint)x[0]! == ownerGuildNumber ? ownerGuild : null;
        player.GuildStatus = new GuildMemberStatus(ownerGuildNumber, GuildPosition.GuildMaster);
        serverGame.TryAddPlayer(player);
        var siege = new CastleSiegeContext(serverGame);
        var csData = new CastleSiegeData { IsOccupied = true, OwnerGuildId = ownerGuild };
        typeof(CastleSiegeContext).GetField("_data", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(siege, csData);
        var period = new CastleSiegePeriod(CastleSiegeState.EndCycle, new DateTime(2026, 6, 1, 18, 0, 0, DateTimeKind.Utc), new DateTime(2026, 6, 1, 20, 0, 0, DateTimeKind.Utc));
        typeof(CastleSiegeContext).GetProperty(nameof(CastleSiegeContext.Period))!.SetValue(siege, period);
        await extra.CastleSiegeStateChangedAsync(serverGame, siege, CastleSiegeState.Start).ConfigureAwait(false);
        await extra.CastleSiegeStateChangedAsync(serverGame, siege, CastleSiegeState.Start).ConfigureAwait(false);
        Assert.That(player.Money, Is.EqualTo(128_000));
    }

    private void AddPassiveNpc(short number, byte column)
    {
        var definition = Npc(number);
        definition.ObjectKind = NpcObjectKind.PassiveNpc;
        this.EventMap.MonsterSpawns.Add(new Model.MonsterSpawnArea
        {
            Id = Guid.NewGuid(),
            GameMap = this.EventMap,
            MonsterDefinition = definition,
            X1 = column,
            X2 = column,
            Y1 = 100,
            Y2 = 100,
            Quantity = 1,
            SpawnTrigger = SpawnTrigger.Automatic,
        });
    }

    private sealed class TestInvasionPlugIn : SimpleInvasionPlugIn
    {
        public override object CreateDefaultConfig() => new PeriodicInvasionConfiguration();
    }

    private sealed class StubMiniGameRules : IMiniGameRules
    {
        public RewardCaseResult KeepResult { get; set; }

        public List<string> Calls { get; } = [];

        public bool IsMiniGameAllowed(RealmKind realm, MiniGameDefinition definition) => true;

        public Item? FindFreeTicket(Player player, MiniGameDefinition miniGameDefinition, byte ticketInventoryIndex) => null;

        public ValueTask<RewardCaseResult> KeepRewardAsync(Player player, Item item, MiniGameType source, int days)
        {
            this.Calls.Add($"{item.Definition!.Group}:{item.Definition.Number} {source} {days}");
            return new(this.KeepResult);
        }
    }

    [System.Runtime.InteropServices.Guid("A56B2001-1111-4444-8888-000000000001")]
    private sealed class RecordingMiniGameEndedPlugIn : IMiniGameEndedPlugIn
    {
        public List<MiniGameContext> EndedGames { get; } = [];

        public ValueTask MiniGameEndedAsync(MiniGameContext miniGame, Player? winner, IReadOnlyCollection<Player> finishers)
        {
            this.EndedGames.Add(miniGame);
            return default;
        }
    }

    private class ThrowingRankingProvider : DispatchProxy
    {
        public IPersistenceContextProvider Inner { get; set; } = null!;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod!.Name == nameof(IPersistenceContextProvider.CreateNewTypedContext))
            {
                throw new InvalidOperationException("Simulated ranking storage failure.");
            }

            return targetMethod.Invoke(this.Inner, args);
        }
    }
}
