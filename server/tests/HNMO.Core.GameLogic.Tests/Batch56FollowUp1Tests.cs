// <copyright file="Batch56FollowUp1Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.IO;
using System.Reflection;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Arena;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Arena;
using HNMO.GameLogic.PlugIns.ExtraEventPrizes;
using HNMO.GameLogic.Raklion;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Real-path regression tests for MiniGameRefundStore durability/idempotency, Arena shop login/startup refunds, persistent pending Arena results, and ExtraEventPrizes wiring/queuing.</summary>
[TestFixture]
internal sealed class Batch56FollowUp1Tests : GameContextTestBase
{
    /// <summary>Configured MiniGameRefundStore persists across restarts and delivers on real player login without double-refunding if commit fails after player save.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MiniGameRefundStoreSurvivesRestartAndPreventsDoubleRefundAsync()
    {
        var stateStore = new TestJsonStateStore();
        const string fileName = "mg-refunds-fu1.json";

        var firstContext = this.Create(realm: RealmKind.SeasonSix);
        firstContext.Configuration.MaximumInventoryMoney = 10_000_000;
        var firstRefundStore = new MiniGameRefundStore(stateStore, fileName, processToken: "proc-1");
        MiniGameRefundStore.ConfigureForContext(firstContext, firstRefundStore);

        var p1 = new Player(firstContext, new PlayerViews());
        await this.EnterAsync(p1, "RefundHero").ConfigureAwait(false);
        var characterId = p1.SelectedCharacter!.Id;
        var startZen = p1.Money;

        // Same store instance returned by ForContext (used by CrywolfContext fallback and HostedMiniGame).
        Assert.That(MiniGameRefundStore.ForContext(firstContext), Is.SameAs(firstRefundStore));

        // Record an entry left behind by proc-1 without marking it cancelled (simulates abrupt process stop).
        var refundId = MiniGameRefundStore.ForContext(firstContext).RecordEntry(
            Guid.NewGuid(),
            characterId,
            p1.Account!.LoginName,
            MiniGameType.BloodCastle,
            1,
            fee: 50_000,
            ticketCopy: null,
            originalTicketItemId: null,
            ticketWasMultiUse: false,
            ticketUses: 0,
            ticketIsBound: false,
            createdAtUtc: firstContext.Clock.UtcNow,
            readyForRefund: false);
        Assert.That(refundId, Is.Not.Empty);

        // Simulate restart with a new process token and fail the 2nd state-store update (after SaveProgressAsync succeeds, before FeeRefunded=true persists).
        var secondContext = this.Create(realm: RealmKind.SeasonSix);
        secondContext.Configuration.MaximumInventoryMoney = 10_000_000;
        var secondRefundStore = new MiniGameRefundStore(stateStore, fileName, processToken: "proc-2");
        MiniGameRefundStore.ConfigureForContext(secondContext, secondRefundStore);

        var pendingAfterRestart = secondRefundStore.GetPendingForCharacter(characterId);
        Assert.Multiple(() =>
        {
            Assert.That(pendingAfterRestart, Has.Count.EqualTo(1));
            Assert.That(pendingAfterRestart[0].ReadyForRefund, Is.True);
        });

        // Update #1 persists FeeClaiming=true (succeeds). Update #2 attempts to persist FeeRefunded=true (fails -> simulates crash between player save and refund mark).
        stateStore.FailOnUpdateNumber = stateStore.UpdateCount + 2;

        var p2Views = new PlayerViews();
        var p2 = new Player(secondContext, p2Views);
        var savedChar = p1.SelectedCharacter;
        savedChar.Inventory!.Money = startZen;
        p2.Account = p1.Account;
        foreach (var state in new[] { PlayerState.LoginScreen, PlayerState.Authenticated, PlayerState.CharacterSelection })
        {
            await p2.PlayerState.TryAdvanceToAsync(state).ConfigureAwait(false);
        }

        Assert.That(await p2.EnterWorldAsync(savedChar).ConfigureAwait(false), Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(p2.Money, Is.EqualTo(startZen + 50_000), "Fee must be refunded once on login.");
            Assert.That(secondRefundStore.GetUnconfirmedClaims(), Has.Count.EqualTo(1), "Unconfirmed claim must stay recorded.");
        });

        // Third process restart: player logs in again; unconfirmed claim must NOT refund a second time.
        stateStore.FailOnUpdateNumber = null;
        var thirdContext = this.Create(realm: RealmKind.SeasonSix);
        thirdContext.Configuration.MaximumInventoryMoney = 10_000_000;
        var thirdRefundStore = new MiniGameRefundStore(stateStore, fileName, processToken: "proc-3");
        MiniGameRefundStore.ConfigureForContext(thirdContext, thirdRefundStore);

        var p3 = new Player(thirdContext, new PlayerViews()) { Account = p1.Account };
        foreach (var state in new[] { PlayerState.LoginScreen, PlayerState.Authenticated, PlayerState.CharacterSelection })
        {
            await p3.PlayerState.TryAdvanceToAsync(state).ConfigureAwait(false);
        }

        Assert.That(await p3.EnterWorldAsync(savedChar).ConfigureAwait(false), Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(p3.Money, Is.EqualTo(startZen + 50_000), "Restarted login must NEVER double-refund an unconfirmed claim.");
            Assert.That(thirdRefundStore.GetUnconfirmedClaims(), Has.Count.EqualTo(1));
        });

        this.World.Logger.Errors.Clear();
    }

    /// <summary>A clean player save failure clears the claim flag so the next login retries and refunds once.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MiniGameRefundStoreRetriesAfterCleanSaveFailureAsync()
    {
        var stateStore = new TestJsonStateStore();
        const string fileName = "mg-refunds-retry.json";
        var context = this.Create(realm: RealmKind.SeasonSix);
        context.Configuration.MaximumInventoryMoney = 10_000_000;
        var refundStore = new MiniGameRefundStore(stateStore, fileName, processToken: "proc-a");
        MiniGameRefundStore.ConfigureForContext(context, refundStore);

        var player = new Player(context, new PlayerViews());
        await this.EnterAsync(player, "RetryFee").ConfigureAwait(false);
        var character = player.SelectedCharacter!;
        var startZen = player.Money;

        refundStore.RecordEntry(
            Guid.NewGuid(),
            character.Id,
            player.Account!.LoginName,
            MiniGameType.DevilSquare,
            1,
            fee: 25_000,
            ticketCopy: null,
            originalTicketItemId: null,
            ticketWasMultiUse: false,
            ticketUses: 0,
            ticketIsBound: false,
            createdAtUtc: context.Clock.UtcNow,
            readyForRefund: true);

        // Fail player save cleanly -> money rolled back and claim cleared.
        var previousStore = SetPersistenceStore(player, () => ValueTask.FromResult<bool?>(false));
        try
        {
            Assert.That(await refundStore.DeliverForPlayerAsync(player).ConfigureAwait(false), Is.Zero);
        }
        finally
        {
            SetPersistenceStore(player, previousStore);
        }

        Assert.Multiple(() =>
        {
            Assert.That(player.Money, Is.EqualTo(startZen));
            Assert.That(refundStore.GetUnconfirmedClaims(), Is.Empty);
            Assert.That(refundStore.GetPendingForCharacter(character.Id), Has.Count.EqualTo(1));
        });

        // Recover save -> retry succeeds and completes record.
        Assert.That(await refundStore.DeliverForPlayerAsync(player).ConfigureAwait(false), Is.EqualTo(1));
        Assert.Multiple(() =>
        {
            Assert.That(player.Money, Is.EqualTo(startZen + 25_000));
            Assert.That(refundStore.GetPendingForCharacter(character.Id), Is.Empty);
        });
    }

    /// <summary>Player login automatically refunds unresolved Arena Honor Shop purchases via ArenaTeamRulesPlugIn, and startup RefundAllPendingPurchases covers all accounts.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ArenaShopPendingPurchasesRefundOnPlayerLoginAndStartupAsync()
    {
        var stateStore = new TestJsonStateStore();
        const string fileName = "arena-shop-login-refund.json";
        var home = this.Create(realm: RealmKind.SeasonSix);
        var service = new ArenaBattleService(stateStore, fileName);
        home.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerAttackRestrictionPlugIn>(new ArenaTeamRulesPlugIn(service));

        service.RankingStore.AddPoints("ShopLogin", "ShopLogin", 100, "seed", ArenaMode.Duel1v1, "m0", home.Clock.UtcNow);
        service.RankingStore.AddPoints("ShopBoot", "ShopBoot", 120, "seed", ArenaMode.Duel1v1, "m1", home.Clock.UtcNow);
        Assert.That(service.RankingStore.TryReservePurchase("ShopLogin", 50, "bless", home.Clock.UtcNow, out _), Is.True);
        Assert.That(service.RankingStore.TryReservePurchase("ShopBoot", 60, "soul", home.Clock.UtcNow, out _), Is.True);

        // Login refunds ShopLogin once inside EnterWorldAsync.
        var views = new PlayerViews();
        var player = new Player(home, views);
        var template = new Player(home, new PlayerViews());
        await this.EnterAsync(template, "SeedMap").ConfigureAwait(false);
        var characterMap = template.CurrentMap!.Definition;
        var ch = new Model.Character
        {
            Id = Guid.NewGuid(),
            Name = "ShopLogin",
            CurrentMap = characterMap,
            PositionX = 125,
            PositionY = 125,
            CharacterClass = template.SelectedCharacter!.CharacterClass,
            Inventory = new Model.ItemStorage(),
        };
        ch.Attributes.Add(new Model.StatAttribute(HNMO.GameLogic.Attributes.Stats.Level, 100));
        var account = new Model.Account { Id = Guid.NewGuid(), LoginName = "ShopLogin", LanguageIsoCode = "en" };
        account.Characters.Add(ch);
        player.Account = account;
        foreach (var state in new[] { PlayerState.LoginScreen, PlayerState.Authenticated, PlayerState.CharacterSelection })
        {
            await player.PlayerState.TryAdvanceToAsync(state).ConfigureAwait(false);
        }

        Assert.That(await player.EnterWorldAsync(ch).ConfigureAwait(false), Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(service.RankingStore.GetPoints("ShopLogin"), Is.EqualTo(100));
            Assert.That(service.RankingStore.GetPoints("ShopBoot"), Is.EqualTo(60), "Other accounts stay pending until startup/their login.");
            Assert.That(views.TakeLog().Any(m => m.Contains("refunded", StringComparison.OrdinalIgnoreCase)), Is.True);
        });

        // Startup recovery refunds remaining ShopBoot purchase idempotently.
        Assert.Multiple(() =>
        {
            Assert.That(service.RankingStore.RefundAllPendingPurchases(home.Clock.UtcNow), Is.EqualTo(1));
            Assert.That(service.RankingStore.GetPoints("ShopBoot"), Is.EqualTo(120));
            Assert.That(service.RankingStore.RefundAllPendingPurchases(home.Clock.UtcNow), Is.Zero);
        });
    }

    /// <summary>Failed Arena match result writes persist to IHnmoStateStore and survive restart, flushing exactly once by MatchId.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ArenaPendingMatchResultsPersistAcrossRestartAndCountOnceAsync()
    {
        var arena = this.Create(realm: RealmKind.Arena);
        var stateStore = new TestJsonStateStore();
        const string fileName = "arena-pending-results.json";
        var service = new ArenaBattleService(stateStore, fileName);
        var rules = new ArenaTeamRulesPlugIn(service);

        var p1 = await this.EnterArenaPlayerAsync(arena, "PersistWin").ConfigureAwait(false);
        var p2 = await this.EnterArenaPlayerAsync(arena, "PersistLose").ConfigureAwait(false);
        Assert.That(service.JoinQueue(p1, ArenaMode.Duel1v1, out _, out _), Is.True);
        Assert.That(service.JoinQueue(p2, ArenaMode.Duel1v1, out _, out var match), Is.True);

        // Fail ONLY the arenaRankings write so the secondary arenaPendingResults section persists cleanly.
        stateStore.FailSectionKey = ArenaRankingStore.SectionKey;
        await rules.AttackableGotKilledAsync(p2, p1).ConfigureAwait(false);
        await rules.AttackableGotKilledAsync(p2, p1).ConfigureAwait(false);
        await rules.AttackableGotKilledAsync(p2, p1).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(match!.State, Is.EqualTo(ArenaMatchState.Finished));
            Assert.That(service.PendingResultCount, Is.EqualTo(1));
        });

        // Simulate full process restart: new ArenaBattleService over the same state store loads the pending match result.
        stateStore.FailSectionKey = null;
        var restarted = new ArenaBattleService(stateStore, fileName);
        Assert.That(restarted.PendingResultCount, Is.EqualTo(1));
        Assert.Multiple(() =>
        {
            Assert.That(restarted.FlushPendingResults(), Is.EqualTo(1));
            Assert.That(restarted.PendingResultCount, Is.Zero);
            Assert.That(restarted.RankingStore.GetEntry("PersistWin").Wins, Is.EqualTo(1));
            Assert.That(restarted.RankingStore.GetPoints("PersistWin"), Is.EqualTo(25));
            Assert.That(restarted.RankingStore.GetEntry("PersistLose").Losses, Is.EqualTo(1));
            Assert.That(restarted.RankingStore.GetPoints("PersistLose"), Is.EqualTo(5));
        });

        // Replaying the same MatchId after flush is a no-op.
        Assert.That(restarted.RankingStore.TryRecordMatchResult(match!, arena.Clock.UtcNow), Is.False);
        Assert.Multiple(() =>
        {
            Assert.That(restarted.RankingStore.GetEntry("PersistWin").Wins, Is.EqualTo(1));
            Assert.That(restarted.RankingStore.GetPoints("PersistWin"), Is.EqualTo(25));
        });
    }

    /// <summary>ExtraEventPrizesPlugIn queues prizes durably when bag or Zen is full and delivers them automatically on login after restart.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ExtraEventPrizesQueuesOnFullBagAndFullZenAndDeliversOnLoginAsync()
    {
        var stateStore = new TestJsonStateStore();
        const string fileName = "extra-prizes-fu1.json";
        var blessDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 13, Name = "Jewel of Bless", Width = 1, Height = 1, Durability = 1, IsActive = true };

        var ctx1 = this.Create(realm: RealmKind.SeasonSix);
        ctx1.Configuration.Items.Add(blessDef);
        ctx1.Configuration.MaximumInventoryMoney = 100_000;
        var extraPlugIn1 = new ExtraEventPrizesPlugIn
        {
            StateStore = stateStore,
            StateFileName = fileName,
            Configuration = new ExtraEventPrizesConfiguration
            {
                Enabled = true,
                Raklion = new HnmoRewardConfig { Zen = 10_000 },
                Doppelganger = new HnmoRewardConfig
                {
                    Items = [new HnmoRewardItemConfig { Group = 14, Number = 13, Count = 1 }],
                },
                ImperialGuardian = new HnmoRewardConfig { Zen = 6_000 },
                IllusionTemple = new HnmoRewardConfig { Zen = 7_000 },
            },
        };
        ctx1.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(extraPlugIn1);
        ExtraEventPrizesPlugIn.ConfigureForContext(ctx1, stateStore, fileName);

        var views1 = new PlayerViews();
        var p1 = new Player(ctx1, views1);
        await this.EnterAsync(p1, "PrizeHero").ConfigureAwait(false);
        var character = p1.SelectedCharacter!;

        // 1) Full Zen -> RaklionContext.EndFightAsync queues the Raklion prize durably.
        p1.TryAddMoney(95_000);
        var raklionMap = p1.CurrentMap!;
        var raklionDef = new RaklionEventDefinition { HatcheryOpenDelay = TimeSpan.FromMinutes(1), PlayerRemovalDelay = TimeSpan.FromMinutes(1) };
        var raklion = new RaklionContext(ctx1, raklionDef, raklionMap);
        var fightersField = typeof(RaklionContext).GetField("_fighters", BindingFlags.Instance | BindingFlags.NonPublic)!;
        ((HashSet<Player>)fightersField.GetValue(raklion)!).Add(p1);
        await ((ValueTask)typeof(RaklionContext).GetMethod("EndFightAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(raklion, [ctx1.Clock.UtcNow, true])!).ConfigureAwait(false);

        // 2) Full bag -> DoppelgangerGame.GameEndedAsync queues the Doppelganger item prize durably.
        while (true)
        {
            var filler = p1.PersistenceContext.CreateNew<Model.Item>();
            filler.Definition = blessDef;
            filler.Durability = 1;
            if (!await p1.Inventory!.AddItemAsync(filler).ConfigureAwait(false))
            {
                await p1.PersistenceContext.DeleteAsync(filler).ConfigureAwait(false);
                break;
            }
        }

        var mapDef = p1.CurrentMap!.Definition;
        var dgDef = new Model.MiniGameDefinition { Type = MiniGameType.Doppelganger, Entrance = new Model.ExitGate { Map = mapDef } };
        await using (var dg = new DoppelgangerGame(dgDef, ctx1))
        {
            await ((ValueTask)typeof(DoppelgangerGame).GetMethod("GameEndedAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(dg, [(IReadOnlyCollection<Player>)[p1]])!).ConfigureAwait(false);
        }

        // 3) Imperial Guardian & Illusion Temple also queue durably when Zen is full.
        var igDef = new Model.MiniGameDefinition { Type = MiniGameType.ImperialGuardian, Entrance = new Model.ExitGate { Map = mapDef } };
        await using (var ig = new ImperialGuardianGame(igDef, ctx1))
        {
            typeof(ImperialGuardianGame).GetField("_isWon", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(ig, true);
            await ((ValueTask)typeof(ImperialGuardianGame).GetMethod("GameEndedAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(ig, [(IReadOnlyCollection<Player>)[p1]])!).ConfigureAwait(false);
        }

        var itDef = new Model.MiniGameDefinition { Type = MiniGameType.IllusionTemple, Entrance = new Model.ExitGate { Map = mapDef } };
        await using (var it = new IllusionTempleGame(itDef, ctx1))
        {
            var teams = (Dictionary<Player, IllusionTempleTeam>)typeof(IllusionTempleGame).GetField("_teams", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(it)!;
            var points = (int[])typeof(IllusionTempleGame).GetField("_points", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(it)!;
            teams[p1] = IllusionTempleTeam.AlliedForces;
            points[(int)IllusionTempleTeam.AlliedForces] = 3;
            await ((ValueTask)typeof(IllusionTempleGame).GetMethod("GameEndedAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(it, [(IReadOnlyCollection<Player>)[p1]])!).ConfigureAwait(false);
        }

        var queued = ExtraEventPrizesPlugIn.GetPendingForCharacter(ctx1, character.Id);
        Assert.Multiple(() =>
        {
            Assert.That(queued.Select(q => q.Kind), Is.EquivalentTo(new[] { ExtraEventPrizeKind.Raklion, ExtraEventPrizeKind.Doppelganger, ExtraEventPrizeKind.ImperialGuardian, ExtraEventPrizeKind.IllusionTemple }));
            Assert.That(views1.TakeLog().Any(m => m.Contains("Zen is at the limit", StringComparison.OrdinalIgnoreCase)), Is.True);
        });

        // Simulate restart: lower Zen and free 1 inventory slot, then enter world -> all 4 waiting prizes delivered once!
        character.Inventory!.Money = 0;
        var firstSlot = (byte)StorageLayout.Inventory.SingleSlotCount;
        var slotItem = p1.Inventory!.GetItem(firstSlot)!;
        await p1.Inventory.RemoveItemAsync(slotItem).ConfigureAwait(false);

        var ctx2 = this.Create(realm: RealmKind.SeasonSix);
        ctx2.Configuration.Items.Add(blessDef);
        ctx2.Configuration.MaximumInventoryMoney = 100_000;
        var extraPlugIn2 = new ExtraEventPrizesPlugIn
        {
            StateStore = stateStore,
            StateFileName = fileName,
            Configuration = extraPlugIn1.Configuration,
        };
        ctx2.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(extraPlugIn2);
        ExtraEventPrizesPlugIn.ConfigureForContext(ctx2, stateStore, fileName);

        var p2 = new Player(ctx2, new PlayerViews()) { Account = p1.Account };
        foreach (var state in new[] { PlayerState.LoginScreen, PlayerState.Authenticated, PlayerState.CharacterSelection })
        {
            await p2.PlayerState.TryAdvanceToAsync(state).ConfigureAwait(false);
        }

        Assert.That(await p2.EnterWorldAsync(character).ConfigureAwait(false), Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(p2.Money, Is.EqualTo(23_000), "Raklion (10k) + IG (6k) + IT (7k) Zen delivered on login.");
            Assert.That(p2.Inventory!.GetItem(firstSlot), Is.Not.Null, "Doppelganger item delivered on login.");
            Assert.That(ExtraEventPrizesPlugIn.GetPendingForCharacter(ctx2, character.Id), Is.Empty);
        });

        // Second login does not double-deliver.
        Assert.That(await ExtraEventPrizesPlugIn.DeliverPendingOnLoginAsync(p2).ConfigureAwait(false), Is.Zero);
        Assert.That(p2.Money, Is.EqualTo(23_000));
    }

    private static Func<ValueTask<bool?>> SetPersistenceStore(Player player, Func<ValueTask<bool?>> storeCallback)
    {
        var persistence = typeof(Player).GetField("_persistence", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(player)!;
        var storeProp = typeof(PlayerPersistence).GetProperty("Store", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!;
        var previous = (Func<ValueTask<bool?>>)storeProp.GetValue(persistence)!;
        storeProp.SetValue(persistence, storeCallback);
        return previous;
    }

    private async Task<Player> EnterArenaPlayerAsync(GameContext context, string name)
    {
        var player = new Player(context, new PlayerViews());
        await this.EnterAsync(player, name).ConfigureAwait(false);
        player.Account!.LoginName = name;
        return player;
    }

    private sealed class TestJsonStateStore : IHnmoStateStore
    {
        private static readonly JsonSerializerOptions Options = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
        };

        private readonly Dictionary<(string File, string Section), string> _raw = [];

        public int UpdateCount { get; private set; }

        public int? FailOnUpdateNumber { get; set; }

        public string? FailSectionKey { get; set; }

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
        {
            var key = (fileName ?? string.Empty, sectionKey);
            return this._raw.TryGetValue(key, out var json) ? JsonSerializer.Deserialize<T>(json, Options) : null;
        }

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> update)
            where T : class
        {
            this.UpdateCount++;
            if (this.FailOnUpdateNumber == this.UpdateCount
                || string.Equals(this.FailSectionKey, sectionKey, StringComparison.Ordinal))
            {
                throw new IOException($"simulated write failure for {sectionKey}");
            }

            var key = (fileName ?? string.Empty, sectionKey);
            var existing = this._raw.TryGetValue(key, out var json) ? JsonSerializer.Deserialize<T>(json, Options) : null;
            var next = update(existing);
            this._raw[key] = JsonSerializer.Serialize(next, Options);
            return next;
        }
    }
}
