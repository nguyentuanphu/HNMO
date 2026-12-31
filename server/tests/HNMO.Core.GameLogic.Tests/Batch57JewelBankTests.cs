// <copyright file="Batch57JewelBankTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Reflection;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.JewelBank;
using HNMO.GameLogic.Tests.Players;
using HNMO.Interfaces;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for Batch #57 Track B (Section B): all 9 stop/recovery rows for Jewel Bank and Master Skill Reset, plus closing mode, replay protection, and no-coin-shop seasons.</summary>
[TestFixture]
internal sealed class Batch57JewelBankTests
{
    private static readonly Model.ItemDefinition BlessDef = new()
    {
        Id = Guid.NewGuid(),
        Group = 14,
        Number = 13,
        Name = "Jewel of Bless",
        Width = 1,
        Height = 1,
        Durability = 3,
    };

    /// <summary>Row 1: deposit refused before commit leaves jewels and Zen fee in the bag and bank balance unchanged.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Row1_DepositBeforeCommitLeavesBagAndBankUnchangedAsync()
    {
        var world = CreateWorld();
        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            player.Account!.LoginName = "r1";
            player.TryAddMoney(500);
            var stack = await AddBlessAsync(player, 12, 3).ConfigureAwait(false);
            var store = new InMemoryStateStore();
            var jb = CreateBank(store, depositFee: 100);
            jb.SavePlayerOutcome = _ => ValueTask.FromResult<bool?>(false);

            var (ok, err) = await jb.DepositAsync(player, "bless", 2, bound: false).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(ok, Is.False);
                Assert.That(err, Is.EqualTo("saveFailed"));
                Assert.That(stack.Durability, Is.EqualTo(3));
                Assert.That(player.Money, Is.EqualTo(500));
                Assert.That(jb.GetBalance("r1", "bless"), Is.Zero);
                Assert.That(jb.IsAccountFrozen("r1"), Is.False);
            });
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Row 2: deposit with unknown commit outcome freezes the account with EN/VI checking notice, does not roll back or double-credit, and reconciles from confirmed DB proof.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Row2_DepositUnknownOutcomeFreezesWithoutRollbackOrDoubleCreditAsync()
    {
        var world = CreateWorld();
        var (player, views) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            player.Account!.LoginName = "r2";
            player.TryAddMoney(500);
            var stack = await AddBlessAsync(player, 12, 3).ConfigureAwait(false);
            var store = new InMemoryStateStore();
            var jb = CreateBank(store, depositFee: 100);
            jb.SavePlayerOutcome = _ => ValueTask.FromResult<bool?>(null);

            var (ok, err) = await jb.DepositAsync(player, "bless", 2, bound: false).ConfigureAwait(false);
            var (blockedOk, blockedErr) = await jb.DepositAsync(player, "bless", 1, bound: false).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(ok, Is.False);
                Assert.That(err, Is.EqualTo("pendingCheck"));
                Assert.That(jb.IsAccountFrozen("r2"), Is.True);
                Assert.That(stack.Durability, Is.EqualTo(1));
                Assert.That(player.Money, Is.EqualTo(400));
                Assert.That(jb.GetBalance("r2", "bless"), Is.Zero);
                Assert.That(blockedOk, Is.False);
                Assert.That(blockedErr, Is.EqualTo("pendingCheck"));
                Assert.That(views.Lines.Any(l => l.Contains("being checked", StringComparison.Ordinal)), Is.True);
            });

            // Reconcile from durable proof (confirmed balance = 2).
            jb.ReconcileFrozenAccount("r2", new Dictionary<string, int> { ["bless"] = 2 });
            Assert.Multiple(() =>
            {
                Assert.That(jb.IsAccountFrozen("r2"), Is.False);
                Assert.That(jb.GetBalance("r2", "bless"), Is.EqualTo(2));
            });
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Row 3: deposit definitively refused when bank fills meanwhile refunds fee and routes unplaceable jewels into the bank ignoring MaxCapacity so zero jewels are lost.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Row3_DepositRefusedOverflowsToBankIgnoringCapWhenSlotTakenAndBagFullAsync()
    {
        var world = CreateWorld();
        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            player.Account!.LoginName = "r3";
            player.TryAddMoney(500);
            var store = new InMemoryStateStore();
            var jb = CreateBank(store, depositFee: 100, maxCapacity: 2);

            // Fill entire bag (12..75) with Bless (1 piece each in 12, filler in 13..75).
            var fillerDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 99, Width = 1, Height = 1, Durability = 1 };
            await AddBlessAsync(player, 12, 1).ConfigureAwait(false);
            for (byte slot = 13; slot < 76; slot++)
            {
                var f = player.PersistenceContext.CreateNew<Item>();
                f.Definition = fillerDef;
                f.Durability = 1;
                Assert.That(await player.Inventory!.AddItemAsync(slot, f).ConfigureAwait(false), Is.True);
            }

            // During the FIRST SavePlayerOutcome call, bank fills to MaxCapacity (2) AND another item takes slot 12.
            var firstSave = true;
            jb.SavePlayerOutcome = p =>
            {
                if (firstSave)
                {
                    firstSave = false;
                    store.Update<JewelBankPlugIn.JewelBankState>("jb57.json", JewelBankPlugIn.SectionKey, existing =>
                    {
                        var s = existing ?? new JewelBankPlugIn.JewelBankState();
                        s.BalancesByAccount["r3"] = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["bless"] = 2 };
                        return s;
                    });

                    var blocker = p.PersistenceContext.CreateNew<Item>();
                    blocker.Definition = fillerDef;
                    blocker.Durability = 1;
#pragma warning disable VSTHRD002 // Test-only synchronous hook filling the freed slot during save.
                    Assert.That(p.Inventory!.AddItemAsync(12, blocker).AsTask().GetAwaiter().GetResult(), Is.True);
#pragma warning restore VSTHRD002
                }

                return ValueTask.FromResult<bool?>(true);
            };

            var (ok, err) = await jb.DepositAsync(player, "bless", 1, bound: false).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(ok, Is.False);
                Assert.That(err, Is.EqualTo("capacityExceeded"));
                Assert.That(player.Money, Is.EqualTo(500));
                Assert.That(jb.GetBalance("r3", "bless"), Is.EqualTo(3), "Unplaceable jewel must enter bank ignoring MaxCapacity (2 -> 3).");
            });
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Row 4: withdraw with unknown commit outcome freezes the account with EN/VI notice and never rolls back bag items or refunds bank balance.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Row4_WithdrawUnknownOutcomeFreezesWithoutRefundOrTakebackAsync()
    {
        var world = CreateWorld();
        var (player, views) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            player.Account!.LoginName = "r4";
            player.TryAddMoney(500);
            var store = new InMemoryStateStore();
            SeedBalance(store, "r4", "bless", 5);
            var jb = CreateBank(store, withdrawFee: 100);
            jb.SavePlayerOutcome = _ => ValueTask.FromResult<bool?>(null);

            var (ok, err) = await jb.WithdrawAsync(player, "bless", 2, bound: false).ConfigureAwait(false);
            var (blockedOk, blockedErr) = await jb.WithdrawAsync(player, "bless", 1, bound: false).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(ok, Is.False);
                Assert.That(err, Is.EqualTo("pendingCheck"));
                Assert.That(jb.IsAccountFrozen("r4"), Is.True);
                Assert.That(jb.GetBalance("r4", "bless"), Is.EqualTo(3));
                Assert.That(player.Inventory!.Items.Count(i => i.Definition == BlessDef), Is.EqualTo(1));
                Assert.That(player.Money, Is.EqualTo(400));
                Assert.That(blockedOk, Is.False);
                Assert.That(blockedErr, Is.EqualTo("pendingCheck"));
                Assert.That(views.Lines.Any(l => l.Contains("being checked", StringComparison.Ordinal)), Is.True);
            });
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Row 5: withdraw definitively refused removes added jewels, refunds fee, and restores bank balance.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Row5_WithdrawRefusedRemovesAddedJewelsAndRefundsFeeAndBankAsync()
    {
        var world = CreateWorld();
        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            player.Account!.LoginName = "r5";
            player.TryAddMoney(500);
            var store = new InMemoryStateStore();
            SeedBalance(store, "r5", "bless", 5);
            var jb = CreateBank(store, withdrawFee: 100);
            jb.SavePlayerOutcome = _ => ValueTask.FromResult<bool?>(false);

            var (ok, err) = await jb.WithdrawAsync(player, "bless", 2, bound: false).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(ok, Is.False);
                Assert.That(err, Is.EqualTo("saveFailed"));
                Assert.That(jb.GetBalance("r5", "bless"), Is.EqualTo(5));
                Assert.That(player.Inventory!.Items.Count(i => i.Definition == BlessDef), Is.Zero);
                Assert.That(player.Money, Is.EqualTo(500));
            });
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Row 6: queued/website withdrawal only subtracts what fits in the bag; remainder stays durably pending even in closing mode.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Row6_QueuedWithdrawalDeliversPartialAndKeepsRemainderInClosingModeAsync()
    {
        var world = CreateWorld();
        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            player.Account!.LoginName = "r6";
            var store = new InMemoryStateStore();
            var jb = CreateBank(store);
            jb.Configuration!.ClosingMode = true;
            jb.SavePlayerOutcome = _ => ValueTask.FromResult<bool?>(true);

            // Deposit and ClearMaster must be refused in closing mode, while normal Withdraw and pending claim still succeed.
            SeedBalance(store, "r6", "bless", 1);
            var (wOk, wErr) = await jb.WithdrawAsync(player, "bless", 1, bound: false).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(wOk, Is.True);
                Assert.That(wErr, Is.Empty);
                Assert.That(jb.GetBalance("r6", "bless"), Is.Zero);
                Assert.That(player.Inventory!.GetItem(12), Is.Not.Null);
            });

            var (depOk, depErr) = await jb.DepositAsync(player, "bless", 1, bound: false).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(depOk, Is.False);
                Assert.That(depErr, Is.EqualTo("closingMode"));
            });

            // Fill slots 13..75 leaving only slot 13? Wait: leave only 1 free slot (slot 75), so only maxStack (3) of 5 fit.
            var fillerDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 98, Width = 1, Height = 1, Durability = 1 };
            for (byte slot = 13; slot < 75; slot++)
            {
                var f = player.PersistenceContext.CreateNew<Item>();
                f.Definition = fillerDef;
                f.Durability = 1;
                Assert.That(await player.Inventory!.AddItemAsync(slot, f).ConfigureAwait(false), Is.True);
            }

            jb.QueueWithdrawal("r6", "bless", 5, bound: true, reference: "web-w-1");
            var (delivered, remaining, claimErr) = await jb.ClaimPendingWithdrawalsAsync(player).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(claimErr, Is.Empty);
                Assert.That(delivered, Is.EqualTo(3));
                Assert.That(remaining, Is.EqualTo(2));
                var arrived = player.Inventory!.GetItem(75);
                Assert.That(arrived, Is.Not.Null);
                Assert.That(arrived!.Durability, Is.EqualTo(3));
                Assert.That(world.Restrictions.IsBound(arrived), Is.True);
            });
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Row 7 &amp; Row 8: Master Skill reset restores skills/points/Zen/coins on definitive failure, leaves untouched and disables saves on unknown outcome, and skips coins on any realm without a coin shop.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Row7_And_Row8_ClearMasterRollbackUnknownAndNoCoinShopSeasonAsync()
    {
        var rules = new FixedClearMasterRules(new ClearMasterSettings { AllowClearMasterSkills = true, ClearMasterZen = 100, ClearMasterCoins = 50, ClearMasterCoinType = CashShopCoinType.WCoinC });

        var noCoinRealm = HNMO.GameLogic.Seasons.SeasonRegistry.All.FirstOrDefault(s => !s.SupportsCashShop && s.SupportsMasterSkills)?.RealmKind;
        if (noCoinRealm is { } realmWithoutCoins)
        {
            var noCoinWorld = CreateWorld(realmWithoutCoins);
            await using var noCoinCtx = new GameContext(noCoinWorld.Configuration, noCoinWorld.PersistenceContextProvider, noCoinWorld.PlugInManager, noCoinWorld, realmWithoutCoins, noCoinWorld.Clock) { ClearMasterRules = rules };
            var (noCoinPlayer, _) = await EnterOnContextAsync(noCoinCtx, noCoinWorld).ConfigureAwait(false);
            try
            {
                noCoinPlayer.Account!.WCoinC = 0;
                noCoinPlayer.TryAddMoney(500);
                var skillDef = new Model.Skill { Id = Guid.NewGuid(), Number = 300, Name = "MasterTest", MasterDefinition = new Model.MasterSkillDefinition { Id = Guid.NewGuid(), MaximumLevel = 10 } };
                noCoinPlayer.SkillList!.Learn(skillDef, 3);
                noCoinPlayer.SelectedCharacter!.MasterLevelUpPoints = 2;

                await new ClearMasterChatCommandPlugIn().HandleCommandAsync(noCoinPlayer, "/clearmaster").ConfigureAwait(false);
                Assert.Multiple(() =>
                {
                    Assert.That(noCoinPlayer.Money, Is.EqualTo(400), "Realm without coin shop still charges Zen fee.");
                    Assert.That(noCoinPlayer.Account.WCoinC, Is.Zero, "Realm without coin shop charges zero coins.");
                    Assert.That(noCoinPlayer.SelectedCharacter.MasterLevelUpPoints, Is.EqualTo(5));
                });
            }
            finally
            {
                await noCoinPlayer.DisposeAsync().ConfigureAwait(false);
            }
        }

        // Row 7: Definitive save failure restores skills, points, Zen, and coin fee.
        var failWorld = CreateWorld(RealmKind.SeasonSix);
        await using var failCtx = new GameContext(failWorld.Configuration, failWorld.PersistenceContextProvider, failWorld.PlugInManager, failWorld, RealmKind.SeasonSix, failWorld.Clock) { ClearMasterRules = rules };
        var (failPlayer, _) = await EnterOnContextAsync(failCtx, failWorld).ConfigureAwait(false);
        try
        {
            failPlayer.Account!.WCoinC = 200;
            failPlayer.TryAddMoney(500);
            var skillDef = new Model.Skill { Id = Guid.NewGuid(), Number = 301, Name = "MasterFail", MasterDefinition = new Model.MasterSkillDefinition { Id = Guid.NewGuid(), MaximumLevel = 10 } };
            AddLearnedMasterSkill(failPlayer, skillDef, 4);
            failPlayer.SelectedCharacter!.MasterLevelUpPoints = 1;
            SetPersistenceStore(failPlayer, () => ValueTask.FromResult<bool?>(false));

            await new ClearMasterChatCommandPlugIn().HandleCommandAsync(failPlayer, "/clearmaster").ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(failPlayer.Money, Is.EqualTo(500));
                Assert.That(failPlayer.Account.WCoinC, Is.EqualTo(200));
                Assert.That(failPlayer.SelectedCharacter.MasterLevelUpPoints, Is.EqualTo(1));
                Assert.That(failPlayer.SelectedCharacter.LearnedSkills.Any(s => s.Skill?.Number == 301 && s.Level == 4), Is.True);
            });
        }
        finally
        {
            await failPlayer.DisposeAsync().ConfigureAwait(false);
        }

        // Row 8: Unknown save outcome leaves skills/points/fees untouched, disables saves, and disconnects.
        var unkWorld = CreateWorld(RealmKind.SeasonSix);
        await using var unkCtx = new GameContext(unkWorld.Configuration, unkWorld.PersistenceContextProvider, unkWorld.PlugInManager, unkWorld, RealmKind.SeasonSix, unkWorld.Clock) { ClearMasterRules = rules };
        var (unkPlayer, _) = await EnterOnContextAsync(unkCtx, unkWorld).ConfigureAwait(false);
        try
        {
            var unkAccount = unkPlayer.Account!;
            var unkChar = unkPlayer.SelectedCharacter!;
            var unkInv = unkChar.Inventory!;
            unkAccount.WCoinC = 200;
            unkPlayer.TryAddMoney(500);
            var skillDef = new Model.Skill { Id = Guid.NewGuid(), Number = 302, Name = "MasterUnk", MasterDefinition = new Model.MasterSkillDefinition { Id = Guid.NewGuid(), MaximumLevel = 10 } };
            AddLearnedMasterSkill(unkPlayer, skillDef, 4);
            unkChar.MasterLevelUpPoints = 1;
            SetPersistenceStore(unkPlayer, () => ValueTask.FromResult<bool?>(null));

            await new ClearMasterChatCommandPlugIn().HandleCommandAsync(unkPlayer, "/clearmaster").ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(unkPlayer.SavesDisabled, Is.True);
                Assert.That(unkPlayer.PlayerState.CurrentState.IsDisconnectedOrFinished(), Is.True);
                Assert.That(unkInv.Money, Is.EqualTo(400));
                Assert.That(unkAccount.WCoinC, Is.EqualTo(150));
                Assert.That(unkChar.MasterLevelUpPoints, Is.EqualTo(5));
            });
        }
        finally
        {
            await unkPlayer.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Row 9 &amp; replay protection: bound jewels stay separated in <c>bound:</c>, keep binding on withdraw before commit, and reject duplicate operation references.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Row9_BoundJewelsStaySeparatedAndReplayReferenceIsRejectedAsync()
    {
        var world = CreateWorld();
        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            player.Account!.LoginName = "r9";
            var boundStack = await AddBlessAsync(player, 12, 2).ConfigureAwait(false);
            world.Restrictions.Bind(boundStack);
            var store = new InMemoryStateStore();
            var jb = CreateBank(store);
            jb.SavePlayerOutcome = _ => ValueTask.FromResult<bool?>(true);

            var (d1, _) = await jb.DepositAsync(player, "bless", 2, bound: true, operationReference: "op-dep-1").ConfigureAwait(false);
            var (dDup, dDupErr) = await jb.DepositAsync(player, "bless", 1, bound: true, operationReference: "op-dep-1").ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(d1, Is.True);
                Assert.That(dDup, Is.False);
                Assert.That(dDupErr, Is.EqualTo("duplicateOperation"));
                Assert.That(jb.GetBalance("r9", "bless"), Is.Zero);
                Assert.That(jb.GetBalance("r9", "bound:bless"), Is.EqualTo(2));
            });

            var boundObservedAtSave = false;
            jb.SavePlayerOutcome = p =>
            {
                boundObservedAtSave = p.Inventory!.Items.Any(i => i.Definition == BlessDef && world.Restrictions.IsBound(i));
                return ValueTask.FromResult<bool?>(true);
            };

            var (w1, _) = await jb.WithdrawAsync(player, "bless", 2, bound: true, operationReference: "op-w-1").ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(w1, Is.True);
                Assert.That(boundObservedAtSave, Is.True, "Binding marker must be applied BEFORE commit.");
                Assert.That(jb.GetBalance("r9", "bound:bless"), Is.Zero);
                Assert.That(player.Inventory!.Items.Single(i => i.Definition == BlessDef).Durability, Is.EqualTo(2));
            });
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Bounded in-memory reference cache evicts older keys, yet the durable reference still blocks replays after eviction and after restart.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FollowUp_CompletedReferenceRemainsIdempotentAfterCacheEvictionAndRestartAsync()
    {
        var world = CreateWorld();
        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            player.Account!.LoginName = "r-evict";
            await AddBlessAsync(player, 12, 3).ConfigureAwait(false);
            var store = new InMemoryStateStore();
            var jb = CreateBank(store);
            jb.Configuration!.MaxCompletedReferencesInMemory = 1;
            jb.SavePlayerOutcome = _ => ValueTask.FromResult<bool?>(true);

            var (d1, _) = await jb.DepositAsync(player, "bless", 1, bound: false, operationReference: "op-evict-1").ConfigureAwait(false);
            var (d2, _) = await jb.DepositAsync(player, "bless", 1, bound: false, operationReference: "op-evict-2").ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(d1, Is.True);
                Assert.That(d2, Is.True);
                Assert.That(jb.CachedCompletedReferenceCount, Is.EqualTo(1), "In-memory cache must stay bounded at 1.");
            });

            // op-evict-1 left the in-memory cache, yet must still be rejected by durable state.
            var (replaySame, replaySameErr) = await jb.DepositAsync(player, "bless", 1, bound: false, operationReference: "op-evict-1").ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(replaySame, Is.False);
                Assert.That(replaySameErr, Is.EqualTo("duplicateOperation"));
                Assert.That(jb.GetBalance("r-evict", "bless"), Is.EqualTo(2));
            });

            // Simulate server restart: brand-new JewelBankPlugIn pointing at the same durable store.
            var restarted = CreateBank(store);
            restarted.Configuration!.MaxCompletedReferencesInMemory = 1;
            restarted.SavePlayerOutcome = _ => ValueTask.FromResult<bool?>(true);
            var (replayRestart, replayRestartErr) = await restarted.DepositAsync(player, "bless", 1, bound: false, operationReference: "op-evict-1").ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(restarted.CachedCompletedReferenceCount, Is.Zero);
                Assert.That(replayRestart, Is.False);
                Assert.That(replayRestartErr, Is.EqualTo("duplicateOperation"));
                Assert.That(restarted.GetBalance("r-evict", "bless"), Is.EqualTo(2));
            });
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static async Task<(Player Player, PlayerViews Views)> EnterOnContextAsync(GameContext context, PlayerWorld world)
    {
        var views = new PlayerViews();
        var player = new Player(context, views, world.Random);
        views.Player = player;
        context.TryAddPlayer(player);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        player.Account = new Model.Account { Id = Guid.NewGuid(), LoginName = "cmtest" };
        Assert.That(await player.EnterWorldAsync(world.Character()).ConfigureAwait(false), Is.True);
        views.TakeLog();
        return (player, views);
    }

    private static void AddLearnedMasterSkill(Player player, Model.Skill skillDef, int level)
    {
        var entry = player.PersistenceContext.CreateNew<SkillEntry>();
        entry.Skill = skillDef;
        entry.Level = level;
        player.SelectedCharacter!.LearnedSkills.Add(entry);
        player.SkillList!.Learn(skillDef, level);
    }

    private static void SetPersistenceStore(Player player, Func<ValueTask<bool?>> store)
    {
        var persistence = typeof(Player).GetField("_persistence", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(player)!;
        typeof(PlayerPersistence).GetProperty("Store", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(persistence, store);
    }

    private static PlayerWorld CreateWorld(RealmKind realm = RealmKind.SeasonSix)
    {
        var world = new PlayerWorld { Realm = realm };
        world.Configuration.MaximumInventoryMoney = 10_000_000;
        world.Configuration.Items.Add(BlessDef);
        return world;
    }

    private static JewelBankPlugIn CreateBank(IHnmoStateStore store, long depositFee = 0, long withdrawFee = 0, int maxCapacity = 100) => new()
    {
        StateStore = store,
        Configuration = new JewelBankConfiguration
        {
            FileName = "jb57.json",
            SafeZoneOnly = false,
            DepositZenFee = depositFee,
            WithdrawZenFee = withdrawFee,
            Jewels = [new JewelBankEntry { Key = "bless", Group = 14, Number = 13, Enabled = true, MaxCapacity = maxCapacity }],
        },
    };

    private static async ValueTask<Item> AddBlessAsync(Player player, byte slot, double durability)
    {
        var item = player.PersistenceContext.CreateNew<Item>();
        item.Definition = BlessDef;
        item.Durability = durability;
        Assert.That(await player.Inventory!.AddItemAsync(slot, item).ConfigureAwait(false), Is.True);
        return item;
    }

    private static void SeedBalance(IHnmoStateStore store, string login, string key, int amount)
        => store.Update<JewelBankPlugIn.JewelBankState>("jb57.json", JewelBankPlugIn.SectionKey, existing =>
        {
            var s = existing ?? new JewelBankPlugIn.JewelBankState();
            s.BalancesByAccount[login] = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { [key] = amount };
            return s;
        });

    private sealed class FixedClearMasterRules(ClearMasterSettings settings) : IClearMasterRules
    {
        public ClearMasterSettings GetSettings(IGameContext context) => settings;
    }

    private sealed class InMemoryStateStore : IHnmoStateStore
    {
        private readonly Dictionary<string, object> _sections = new(StringComparer.Ordinal);

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._sections.TryGetValue($"{fileName}:{sectionKey}", out var value) ? value as T : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> update)
            where T : class
        {
            var k = $"{fileName}:{sectionKey}";
            var next = update(this._sections.TryGetValue(k, out var value) ? value as T : null);
            this._sections[k] = next;
            return next;
        }
    }
}
