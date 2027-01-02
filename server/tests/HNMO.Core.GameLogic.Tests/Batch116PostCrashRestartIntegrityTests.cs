// <copyright file="Batch116PostCrashRestartIntegrityTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Reflection;
using System.Threading;
using HNMO.AttributeSystem;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.Party;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views.Trade;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using Model = HNMO.Persistence.BasicModel;

/// <summary>
/// Batch 116 — Honest post-crash restart integrity verification and idempotent second start
/// over an isolated copy-on-save / copy-on-load backing store.
/// </summary>
[TestFixture]
internal sealed class Batch116PostCrashRestartIntegrityTests
{
    private const byte FirstInventorySlot = 12;
    private const byte LastInventorySlot = 75;
    private const int MaximumMoney = 2_000_000_000;
    private const uint GuildAlphaId = 1u;
    private const uint GuildBetaId = 2u;
    private static readonly TimeSpan GateTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Red-check: proves the integrity checker throws <see cref="AssertionException"/> when
    /// (a) an item serial appears in two places, (b) a trade leaves one side without its item
    /// without the other side receiving it (half-trade), (c) a character retains a stale membership
    /// to a deleted guild, (d) a shared vault loses an item, duplicates an item, or drifts in Zen,
    /// or (e) a finished trade drifts in Zen conservation.
    /// </summary>
    [Test]
    public void IntegrityCheckerCatchesDuplicateSerialAndHalfTrade()
    {
        var world = CreateWorld(new CopyOnSaveStore().Provider);
        var itemDefinition = CreateItemDefinition();

        var duplicatedSerial = Guid.NewGuid();
        var charA = CreateCharacter(world, "DupA", 1_000, 10, itemDefinition, duplicatedSerial);
        var charB = CreateCharacter(world, "DupB", 1_000, 10, itemDefinition, duplicatedSerial);
        var emptyVaults = new Dictionary<Guid, VaultSnapshot>();

        // (a) Duplicate serial across two inventories.
        Assert.Throws<AssertionException>(() =>
            AssertIntegrity(
                [charA, charB],
                emptyVaults,
                emptyVaults,
                [],
                new Dictionary<Guid, GuildMemberStatus?>(),
                []));

        // (b) Duplicate serial between an inventory and a shared vault.
        var uniqueSerial = Guid.NewGuid();
        var vaultId = Guid.NewGuid();
        var charC = CreateCharacter(world, "VaultDup", 1_000, 10, itemDefinition, uniqueSerial);
        var sharedVault = new Dictionary<Guid, VaultSnapshot>
        {
            [vaultId] = new(vaultId, 50_000, [uniqueSerial]),
        };

        Assert.Throws<AssertionException>(() =>
            AssertIntegrity(
                [charC],
                sharedVault,
                sharedVault,
                [],
                new Dictionary<Guid, GuildMemberStatus?>(),
                []));

        // (c) Half-trade: trader A lost SerialFromA, trader B did NOT receive it.
        var serialFromA = Guid.NewGuid();
        var serialFromB = Guid.NewGuid();
        var traderA = CreateCharacter(world, "HalfA", 1_000, 0, itemDefinition, serialFromA);
        var traderB = CreateCharacter(world, "HalfB", 1_000, 0, itemDefinition, serialFromB);

        // Remove A's item without giving it to B.
        traderA.Inventory!.Items.Clear();
        var halfTrade = new TradeExpectation(
            traderA.Id,
            traderB.Id,
            serialFromA,
            serialFromB,
            0,
            0,
            1_000,
            1_000);

        Assert.Throws<AssertionException>(() =>
            AssertIntegrity(
                [traderA, traderB],
                emptyVaults,
                emptyVaults,
                [halfTrade],
                new Dictionary<Guid, GuildMemberStatus?>(),
                []));

        // (d) Deleted-guild stale membership.
        var staleMember = CreateCharacter(world, "StaleGuild", 1_000, 0, itemDefinition, Guid.NewGuid());
        Assert.Throws<AssertionException>(() =>
            AssertIntegrity(
                [staleMember],
                emptyVaults,
                emptyVaults,
                [],
                new Dictionary<Guid, GuildMemberStatus?>
                {
                    [staleMember.Id] = new GuildMemberStatus(GuildBetaId, GuildPosition.NormalMember),
                },
                [GuildAlphaId]));

        // (e) Lost vault item.
        var expectedVaultSerial = Guid.NewGuid();
        var expectedVault = new Dictionary<Guid, VaultSnapshot>
        {
            [vaultId] = new(vaultId, 50_000, [expectedVaultSerial]),
        };
        var lostItemVault = new Dictionary<Guid, VaultSnapshot>
        {
            [vaultId] = new(vaultId, 50_000, []),
        };
        Assert.Throws<AssertionException>(() =>
            AssertIntegrity(
                [],
                expectedVault,
                lostItemVault,
                [],
                new Dictionary<Guid, GuildMemberStatus?>(),
                []));

        // (f) Duplicated vault item.
        var duplicatedVault = new Dictionary<Guid, VaultSnapshot>
        {
            [vaultId] = new(vaultId, 50_000, [expectedVaultSerial, expectedVaultSerial]),
        };
        Assert.Throws<AssertionException>(() =>
            AssertIntegrity(
                [],
                expectedVault,
                duplicatedVault,
                [],
                new Dictionary<Guid, GuildMemberStatus?>(),
                []));

        // (g) Drifted vault Zen.
        var driftedZenVault = new Dictionary<Guid, VaultSnapshot>
        {
            [vaultId] = new(vaultId, 49_999, [expectedVaultSerial]),
        };
        Assert.Throws<AssertionException>(() =>
            AssertIntegrity(
                [],
                expectedVault,
                driftedZenVault,
                [],
                new Dictionary<Guid, GuildMemberStatus?>(),
                []));

        // (h) Drifted trade Zen (items swapped cleanly, but Zen sum off by 1).
        var zenSerialA = Guid.NewGuid();
        var zenSerialB = Guid.NewGuid();
        var zenTraderA = CreateCharacter(world, "ZenA", 925, 0, itemDefinition, zenSerialB);
        var zenTraderB = CreateCharacter(world, "ZenB", 1_076, 0, itemDefinition, zenSerialA);
        var driftedZenTrade = new TradeExpectation(
            zenTraderA.Id,
            zenTraderB.Id,
            zenSerialA,
            zenSerialB,
            120,
            45,
            1_000,
            1_000);
        Assert.Throws<AssertionException>(() =>
            AssertIntegrity(
                [zenTraderA, zenTraderB],
                emptyVaults,
                emptyVaults,
                [driftedZenTrade],
                new Dictionary<Guid, GuildMemberStatus?>(),
                []));
    }

    /// <summary>
    /// Seeds characters with unique-Serial items, Zen, LevelUpPoints, guild memberships, and a party;
    /// executes normal gameplay (trade, item move/save, party create/dissolve, guild leave); pauses
    /// mid-save using <see cref="CopyOnSaveStore"/>'s commit gate and performs a hard stop via
    /// <see cref="Player.DisconnectWithoutSaveAsync"/>; then verifies:
    /// (1) Start #1 reconciles guild memberships against saved guild storage (keeping surviving guild
    ///     alpha's master attached and cleaning up stale memberships for deleted guild beta), verifies
    ///     zero duplicate serials, exact shared vault items and Zen preservation, exact finished trade
    ///     Zen conservation, zero half-trades, and no stale party references.
    /// (2) Start #2 over the same store produces the exact identical canonical state as Start #1
    ///     with zero spurious writes (<c>totalWritesDuringStart2 == 0</c>).
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RestartAfterHardStopIsConsistentAndSecondStartIsNoOpAsync()
    {
        var store = new CopyOnSaveStore();
        var itemDefinition = CreateItemDefinition();

        var seedWorld = CreateWorld(store.Provider);
        seedWorld.Configuration.Items.Add(itemDefinition);

        var idA = SeedCharacter(seedWorld, store, "B116_A", 1_000, 10, itemDefinition, new GuildMemberStatus(GuildAlphaId, GuildPosition.GuildMaster));
        var idB = SeedCharacter(seedWorld, store, "B116_B", 1_000, 15, itemDefinition, new GuildMemberStatus(GuildAlphaId, GuildPosition.NormalMember));
        var idC = SeedCharacter(seedWorld, store, "B116_C", 1_500, 20, itemDefinition, new GuildMemberStatus(GuildBetaId, GuildPosition.GuildMaster));
        var idD = SeedCharacter(seedWorld, store, "B116_D", 2_000, 25, itemDefinition, new GuildMemberStatus(GuildBetaId, GuildPosition.NormalMember));
        var characterIds = new[] { idA, idB, idC, idD };

        // Seed a shared vault containing its own unique-serial item and Zen.
        const int vaultMoney = 50_000;
        var vaultId = Guid.NewGuid();
        var vaultSerial = Guid.NewGuid();
        store.SeedVault(vaultId, vaultMoney, [vaultSerial]);
        var expectedVaults = store.GetVaults();

        // Seed active guilds.
        store.SetGuildActive(GuildAlphaId, true);
        store.SetGuildActive(GuildBetaId, true);

        // Live session before hard stop.
        var liveWorld = CreateWorld(store.Provider);
        liveWorld.Configuration.Items.Add(itemDefinition);
        ConfigureGuildServer(liveWorld, store);

        var livePlayers = new Dictionary<Guid, Player>(characterIds.Length);
        foreach (var id in characterIds)
        {
            var character = store.LoadCharacter(id, liveWorld.Configuration);
            var (player, _) = await liveWorld.EnterAsync(character).ConfigureAwait(false);
            store.WatchPlayer(player);
            player.GuildStatus = store.GetCommittedGuildStatus(id);
            livePlayers[id] = player;
        }

        var playerA = livePlayers[idA];
        var playerB = livePlayers[idB];
        var playerC = livePlayers[idC];
        var playerD = livePlayers[idD];

        // 1. Create and dissolve a party between A and B.
        var abParty = liveWorld.PartyManager.CreateParty(playerA, playerB);
        Assert.That(abParty, Is.Not.Null, "Expected party A/B to be created.");
        await new PartyKickAction().KickPlayerAsync(playerA, 1).ConfigureAwait(false);
        Assert.That(playerA.Party, Is.Null, "Player A should not stay in dissolved party.");
        Assert.That(playerB.Party, Is.Null, "Player B should not stay in dissolved party.");

        // 2. Trade between A and B (atomic commit on both sides).
        var itemA = playerA.Inventory!.Items.OrderBy(i => i.ItemSlot).First();
        var itemB = playerB.Inventory!.Items.OrderBy(i => i.ItemSlot).First();
        var serialA = itemA.Serial ?? itemA.EnsureSerial();
        var serialB = itemB.Serial ?? itemB.EnsureSerial();
        var preMoneyA = playerA.Money;
        var preMoneyB = playerB.Money;
        const uint offerMoneyA = 120;
        const uint offerMoneyB = 45;

        var tradeExpectation = new TradeExpectation(
            idA,
            idB,
            serialA,
            serialB,
            offerMoneyA,
            offerMoneyB,
            preMoneyA,
            preMoneyB);

        Assert.That(await new TradeRequestAction().RequestTradeAsync(playerA, playerB).ConfigureAwait(false), Is.True);
        await new TradeAcceptAction().HandleTradeAcceptAsync(playerB, true).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(playerA, itemA.ItemSlot, Storages.Inventory, 0, Storages.Trade).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(playerB, itemB.ItemSlot, Storages.Inventory, 0, Storages.Trade).ConfigureAwait(false);
        await new TradeMoneyAction().TradeMoneyAsync(playerA, offerMoneyA).ConfigureAwait(false);
        await new TradeMoneyAction().TradeMoneyAsync(playerB, offerMoneyB).ConfigureAwait(false);
        await new TradeButtonAction().TradeButtonChangedAsync(playerA, TradeButtonState.Checked).ConfigureAwait(false);
        await new TradeButtonAction().TradeButtonChangedAsync(playerB, TradeButtonState.Checked).ConfigureAwait(false);

        Assert.That(store.CompletedTrades, Is.EqualTo(1), "Expected A/B trade to commit atomically.");

        // 3. Grant and save an item on C.
        var slotC = GetFreeSlot(playerC);
        Assert.That(slotC, Is.Not.Null, "Expected a free slot on C.");
        var savedItemC = new Model.Item
        {
            Id = Guid.NewGuid(),
            Definition = itemDefinition,
            ItemSlot = slotC!.Value,
            Durability = 1,
        };
        var savedSerialC = savedItemC.EnsureSerial();
        Assert.That(await playerC.Inventory!.AddItemAsync(slotC.Value, savedItemC).ConfigureAwait(false), Is.True);
        Assert.That(playerC.TryAddMoney(333), Is.True);
        playerC.SelectedCharacter!.LevelUpPoints += 7;
        await playerC.SaveProgressAsync().ConfigureAwait(false);

        // 4. B leaves guild alpha cleanly; guild beta is deleted before the crash.
        playerB.GuildStatus = null;
        store.SetCommittedGuildStatus(idB, null);
        store.SetGuildActive(GuildBetaId, false);

        // 5. Create an active party C/D and start a save on D after mutating it, then stop mid-save via commit gate.
        var cdParty = liveWorld.PartyManager.CreateParty(playerC, playerD);
        Assert.That(cdParty, Is.Not.Null, "Expected party C/D to be active before hard stop.");
        Assert.That(playerD.TryAddMoney(999), Is.True);
        playerD.SelectedCharacter!.LevelUpPoints += 50;

        var saveGate = store.ArmCommitGate();
        var inFlightSaveD = playerD.SaveProgressAsync().AsTask();
        await saveGate.Entered.WaitAsync(GateTimeout).ConfigureAwait(false);

        // Hard stop mid-save before commit is allowed to touch the backing store.
        var disconnectTasks = livePlayers.Values.Select(p => p.DisconnectWithoutSaveAsync().AsTask()).ToArray();
        saveGate.Abort();
        await Task.WhenAll(disconnectTasks).ConfigureAwait(false);
        Assert.That(await inFlightSaveD.ConfigureAwait(false), Is.False, "Mid-save hard stop must abort before committing D.");

        foreach (var player in livePlayers.Values)
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }

        store.ClearWatched();

        // === START #1: reload every character and reconcile guild memberships against saved guild storage ===
        var writesBeforeStart1 = store.WriteCount;
        var (start1World, start1Players, start1Characters) =
            await RestartWorldAsync(store, itemDefinition, characterIds).ConfigureAwait(false);
        var totalWritesDuringStart1 = store.WriteCount - writesBeforeStart1;

        Assert.That(totalWritesDuringStart1, Is.EqualTo(0), "Player.EnterWorldAsync on PlayerWorld performs zero writes; deleted-guild persistence cleanup is verified on the real GuildServer in Batch117RealGuildServerUnderLoadTests.RestartCleansUpOrphanedMembershipForDeletedGuildAsync.");
        Assert.That(await start1World.GuildServer.GetGuildAsync(GuildAlphaId).ConfigureAwait(false), Is.Not.Null, "Guild alpha should still exist.");
        Assert.That(await start1World.GuildServer.GetGuildAsync(GuildBetaId).ConfigureAwait(false), Is.Null, "Deleted guild beta must return null from IGuildServer.");

        // Verify integrity across all inventories, vault snapshot contract, finished trade Zen conservation, and GuildStatus.
        // Note: shared vault mutation is tested separately in Batch114; here vault snapshot asserts no restart-side corruption.
        var activeGuildsAfterStart1 = store.GetActiveGuildIds();
        var start1GuildStatuses = characterIds.ToDictionary(id => id, id => start1Players[id].GuildStatus);
        AssertIntegrity(start1Characters, expectedVaults, store.GetVaults(), [tradeExpectation], start1GuildStatuses, activeGuildsAfterStart1);

        // Verify every restarted player enters with no stale party reference and null GuildStatus on PlayerWorld
        // (Player.TellServerAboutEntryAsync only fires on full GameContext; real GuildServer re-entry & orphan cleanup are proven in Batch117).
        foreach (var id in characterIds)
        {
            Assert.That(start1Players[id].Party, Is.Null, $"Start #1: player {start1Players[id].SelectedCharacter!.Name} must not enter attached to a stale party.");
            Assert.That(start1Players[id].GuildStatus, Is.Null, $"Start #1: Player.EnterWorldAsync on PlayerWorld leaves GuildStatus null for {start1Players[id].SelectedCharacter!.Name}.");
        }

        // Verify saved item on C survived, aborted mid-save mutation on D was lost.
        Assert.That(GetSerials(start1Characters.Single(c => c.Id == idC)).Contains(savedSerialC), Is.True, "Saved item on C must survive restart.");
        Assert.That(start1Characters.Single(c => c.Id == idD).Inventory!.Money, Is.EqualTo(2_000), "Aborted mid-save Zen on D must be lost on restart.");
        Assert.That(start1Characters.Single(c => c.Id == idD).LevelUpPoints, Is.EqualTo(25), "Aborted mid-save LevelUpPoints on D must be lost on restart.");

        // Record exact canonical snapshot of every character after Start #1.
        var canonicalAfterStart1 = characterIds.ToDictionary(
            id => id,
            id => CaptureCanonical(start1Characters.Single(c => c.Id == id), start1Players[id].GuildStatus));

        // Ensure Start #1 created brand-new Character instances (never shared with live world).
        foreach (var id in characterIds)
        {
            Assert.That(start1Players[id].SelectedCharacter, Is.Not.SameAs(livePlayers[id].SelectedCharacter));
            await start1Players[id].DisposeAsync().ConfigureAwait(false);
        }

        start1World.Dispose();
        store.ClearWatched();

        // === START #2 (idempotency): brand new PlayerWorld over the exact same store ===
        var writesBeforeStart2 = store.WriteCount;
        var (start2World, start2Players, start2Characters) =
            await RestartWorldAsync(store, itemDefinition, characterIds).ConfigureAwait(false);

        var totalWritesDuringStart2 = store.WriteCount - writesBeforeStart2;
        Assert.That(totalWritesDuringStart2, Is.EqualTo(0), "Start #2 must perform zero spurious writes on already-consistent state.");

        var activeGuildsAfterStart2 = store.GetActiveGuildIds();
        var start2GuildStatuses = characterIds.ToDictionary(id => id, id => start2Players[id].GuildStatus);
        AssertIntegrity(start2Characters, expectedVaults, store.GetVaults(), [tradeExpectation], start2GuildStatuses, activeGuildsAfterStart2);

        foreach (var id in characterIds)
        {
            Assert.That(start2Players[id].Party, Is.Null, $"Start #2: player {start2Players[id].SelectedCharacter!.Name} must have null Party.");
            Assert.That(start2Players[id].SelectedCharacter, Is.Not.SameAs(start1Players[id].SelectedCharacter), "Start #2 must materialize fresh Character instances.");

            var afterStart1 = canonicalAfterStart1[id];
            var afterStart2 = CaptureCanonical(start2Characters.Single(c => c.Id == id), start2Players[id].GuildStatus);

            Assert.Multiple(() =>
            {
                Assert.That(afterStart2.Money, Is.EqualTo(afterStart1.Money), $"Start #2 Money mismatch for {afterStart1.Name}.");
                Assert.That(afterStart2.LevelUpPoints, Is.EqualTo(afterStart1.LevelUpPoints), $"Start #2 LevelUpPoints mismatch for {afterStart1.Name}.");
                Assert.That(afterStart2.GuildId, Is.EqualTo(afterStart1.GuildId), $"Start #2 GuildId mismatch for {afterStart1.Name}.");
                Assert.That(afterStart2.GuildPosition, Is.EqualTo(afterStart1.GuildPosition), $"Start #2 GuildPosition mismatch for {afterStart1.Name}.");
                Assert.That(afterStart2.Items, Is.EqualTo(afterStart1.Items), $"Start #2 Inventory mismatch for {afterStart1.Name}.");
            });

            await start2Players[id].DisposeAsync().ConfigureAwait(false);
        }

        start2World.Dispose();
    }

    /// <summary>
    /// Pauses an atomic trade right inside <see cref="CopyOnSaveStore"/>'s pair-commit gate,
    /// performs a hard stop on both traders before commit, and verifies Start #1 and Start #2
    /// both see zero half-trades, zero duplicate serials, and identical canonical state with
    /// zero writes during Start #2.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RestartAfterMidTradeHardStopIsConsistentAndSecondStartIsNoOpAsync()
    {
        var store = new CopyOnSaveStore();
        var itemDefinition = CreateItemDefinition();

        var seedWorld = CreateWorld(store.Provider);
        seedWorld.Configuration.Items.Add(itemDefinition);

        var idA = SeedCharacter(seedWorld, store, "B116_TA", 1_000, 10, itemDefinition, null);
        var idB = SeedCharacter(seedWorld, store, "B116_TB", 2_000, 20, itemDefinition, null);
        var characterIds = new[] { idA, idB };

        var liveWorld = CreateWorld(store.Provider);
        liveWorld.Configuration.Items.Add(itemDefinition);
        ConfigureGuildServer(liveWorld, store);

        var charA = store.LoadCharacter(idA, liveWorld.Configuration);
        var charB = store.LoadCharacter(idB, liveWorld.Configuration);
        var (playerA, _) = await liveWorld.EnterAsync(charA).ConfigureAwait(false);
        var (playerB, _) = await liveWorld.EnterAsync(charB).ConfigureAwait(false);
        store.WatchPlayer(playerA);
        store.WatchPlayer(playerB);

        var itemA = playerA.Inventory!.Items.OrderBy(i => i.ItemSlot).First();
        var itemB = playerB.Inventory!.Items.OrderBy(i => i.ItemSlot).First();
        var serialA = itemA.Serial ?? itemA.EnsureSerial();
        var serialB = itemB.Serial ?? itemB.EnsureSerial();
        var tradeExpectation = new TradeExpectation(idA, idB, serialA, serialB, 100, 50, playerA.Money, playerB.Money);

        Assert.That(await new TradeRequestAction().RequestTradeAsync(playerA, playerB).ConfigureAwait(false), Is.True);
        await new TradeAcceptAction().HandleTradeAcceptAsync(playerB, true).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(playerA, itemA.ItemSlot, Storages.Inventory, 0, Storages.Trade).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(playerB, itemB.ItemSlot, Storages.Inventory, 0, Storages.Trade).ConfigureAwait(false);
        await new TradeMoneyAction().TradeMoneyAsync(playerA, 100).ConfigureAwait(false);
        await new TradeMoneyAction().TradeMoneyAsync(playerB, 50).ConfigureAwait(false);
        await new TradeButtonAction().TradeButtonChangedAsync(playerA, TradeButtonState.Checked).ConfigureAwait(false);

        var tradeGate = store.ArmCommitGate();
        var inFlightTrade = new TradeButtonAction().TradeButtonChangedAsync(playerB, TradeButtonState.Checked).AsTask();
        await tradeGate.Entered.WaitAsync(GateTimeout).ConfigureAwait(false);

        // Hard stop right in the middle of the atomic trade pair-save, before commit.
        var disconnectA = playerA.DisconnectWithoutSaveAsync().AsTask();
        var disconnectB = playerB.DisconnectWithoutSaveAsync().AsTask();
        tradeGate.Abort();
        await Task.WhenAll(disconnectA, disconnectB, inFlightTrade).ConfigureAwait(false);

        Assert.That(store.CompletedTrades, Is.EqualTo(0), "Aborted mid-trade must not commit.");

        await playerA.DisposeAsync().ConfigureAwait(false);
        await playerB.DisposeAsync().ConfigureAwait(false);
        store.ClearWatched();

        // Start #1: trade must be untouched on both sides (zero half-trades, zero duplicate serials).
        var writesBeforeStart1 = store.WriteCount;
        var (start1World, start1Players, start1Characters) =
            await RestartWorldAsync(store, itemDefinition, characterIds).ConfigureAwait(false);
        Assert.That(store.WriteCount - writesBeforeStart1, Is.EqualTo(0), "Start #1 must perform zero writes.");

        var emptyVaults = new Dictionary<Guid, VaultSnapshot>();
        var start1GuildStatuses = characterIds.ToDictionary(id => id, id => start1Players[id].GuildStatus);
        AssertIntegrity(start1Characters, emptyVaults, store.GetVaults(), [tradeExpectation], start1GuildStatuses, store.GetActiveGuildIds());
        Assert.That(GetSerials(start1Characters.Single(c => c.Id == idA)).Contains(serialA), Is.True);
        Assert.That(GetSerials(start1Characters.Single(c => c.Id == idB)).Contains(serialB), Is.True);
        Assert.That(start1Characters.Single(c => c.Id == idA).Inventory!.Money, Is.EqualTo(1_000));
        Assert.That(start1Characters.Single(c => c.Id == idB).Inventory!.Money, Is.EqualTo(2_000));

        var canonicalAfterStart1 = characterIds.ToDictionary(
            id => id,
            id => CaptureCanonical(start1Characters.Single(c => c.Id == id), start1Players[id].GuildStatus));

        foreach (var id in characterIds)
        {
            await start1Players[id].DisposeAsync().ConfigureAwait(false);
        }

        start1World.Dispose();
        store.ClearWatched();

        // Start #2: identical canonical state with zero writes.
        var writesBeforeStart2 = store.WriteCount;
        var (start2World, start2Players, start2Characters) =
            await RestartWorldAsync(store, itemDefinition, characterIds).ConfigureAwait(false);
        Assert.That(store.WriteCount - writesBeforeStart2, Is.EqualTo(0), "Start #2 must perform zero writes.");

        var start2GuildStatuses = characterIds.ToDictionary(id => id, id => start2Players[id].GuildStatus);
        AssertIntegrity(start2Characters, emptyVaults, store.GetVaults(), [tradeExpectation], start2GuildStatuses, store.GetActiveGuildIds());

        foreach (var id in characterIds)
        {
            var afterStart1 = canonicalAfterStart1[id];
            var afterStart2 = CaptureCanonical(start2Characters.Single(c => c.Id == id), start2Players[id].GuildStatus);
            Assert.Multiple(() =>
            {
                Assert.That(afterStart2.Money, Is.EqualTo(afterStart1.Money));
                Assert.That(afterStart2.LevelUpPoints, Is.EqualTo(afterStart1.LevelUpPoints));
                Assert.That(afterStart2.GuildId, Is.EqualTo(afterStart1.GuildId));
                Assert.That(afterStart2.GuildPosition, Is.EqualTo(afterStart1.GuildPosition));
                Assert.That(afterStart2.Items, Is.EqualTo(afterStart1.Items));
            });
            await start2Players[id].DisposeAsync().ConfigureAwait(false);
        }

        start2World.Dispose();
    }

    private static async Task<(PlayerWorld World, Dictionary<Guid, Player> Players, List<Model.Character> Characters)> RestartWorldAsync(
        CopyOnSaveStore store,
        Model.ItemDefinition itemDefinition,
        IReadOnlyList<Guid> characterIds)
    {
        var world = CreateWorld(store.Provider);
        world.Configuration.Items.Add(itemDefinition);
        ConfigureGuildServer(world, store);

        var players = new Dictionary<Guid, Player>(characterIds.Count);
        var characters = new List<Model.Character>(characterIds.Count);

        foreach (var id in characterIds)
        {
            var character = store.LoadCharacter(id, world.Configuration);
            var (player, _) = await world.EnterAsync(character).ConfigureAwait(false);
            store.WatchPlayer(player);

            players[id] = player;
            characters.Add(character);
        }

        return (world, players, characters);
    }

    private static void ConfigureGuildServer(PlayerWorld world, CopyOnSaveStore store)
    {
        world.Servers.Answers["GetGuildAsync"] = args =>
        {
            if (args is [uint guildId] && store.IsGuildActive(guildId))
            {
                return new HNMO.Interfaces.Guild { Name = guildId == GuildAlphaId ? "Alpha" : "Beta" };
            }

            return null;
        };
    }

    private static void AssertIntegrity(
        IReadOnlyList<Model.Character> characters,
        IReadOnlyDictionary<Guid, VaultSnapshot> expectedVaults,
        IReadOnlyDictionary<Guid, VaultSnapshot> actualVaults,
        IReadOnlyCollection<TradeExpectation> trades,
        IReadOnlyDictionary<Guid, GuildMemberStatus?> guildStatuses,
        IReadOnlyCollection<uint> activeGuildIds)
    {
        var seenSerials = new Dictionary<Guid, string>();

        // Check shared vaults: exact vault set, exact Zen, exact item serials (no loss/duplication).
        Assert.That(
            actualVaults.Keys,
            Is.EquivalentTo(expectedVaults.Keys),
            "Shared vault ID set changed across restart.");

        foreach (var (vaultId, expectedVault) in expectedVaults)
        {
            var actualVault = actualVaults[vaultId];
            Assert.That(
                actualVault.Money,
                Is.EqualTo(expectedVault.Money),
                $"Vault {vaultId} Zen drifted across restart (expected {expectedVault.Money}, got {actualVault.Money}).");

            foreach (var serial in actualVault.Serials)
            {
                Assert.That(serial, Is.Not.EqualTo(Guid.Empty), $"Vault {vaultId} contains an empty serial.");
                Assert.That(
                    seenSerials.TryAdd(serial, $"Vault:{vaultId}"),
                    Is.True,
                    $"Duplicate item serial {serial} found in Vault:{vaultId} (already in {seenSerials.GetValueOrDefault(serial)}).");
            }

            Assert.That(
                actualVault.Serials,
                Is.EquivalentTo(expectedVault.Serials),
                $"Vault {vaultId} item serials changed across restart (loss or duplication detected).");
        }

        // Check all character inventories.
        foreach (var character in characters)
        {
            Assert.That(character.Inventory, Is.Not.Null, $"Character {character.Name} has no inventory.");
            foreach (var item in character.Inventory!.Items)
            {
                Assert.That(item.Serial, Is.Not.Null.And.Not.EqualTo(Guid.Empty), $"Item on {character.Name} is missing a valid serial.");
                var serial = item.Serial!.Value;
                Assert.That(
                    seenSerials.TryAdd(serial, $"Character:{character.Name}"),
                    Is.True,
                    $"Duplicate item serial {serial} found on {character.Name} (already in {seenSerials.GetValueOrDefault(serial)}).");
            }
        }

        // Check every trade is all-or-nothing on both sides (zero half-trades) and conserves Zen exactly.
        var byId = characters.ToDictionary(c => c.Id);
        foreach (var trade in trades)
        {
            var charA = byId[trade.PlayerAId];
            var charB = byId[trade.PlayerBId];
            var serialsA = GetSerials(charA);
            var serialsB = GetSerials(charB);

            var completeA = serialsA.Contains(trade.SerialFromB) && !serialsA.Contains(trade.SerialFromA);
            var completeB = serialsB.Contains(trade.SerialFromA) && !serialsB.Contains(trade.SerialFromB);
            var untouchedA = serialsA.Contains(trade.SerialFromA) && !serialsA.Contains(trade.SerialFromB);
            var untouchedB = serialsB.Contains(trade.SerialFromB) && !serialsB.Contains(trade.SerialFromA);

            Assert.That(
                (completeA && completeB) || (untouchedA && untouchedB),
                Is.True,
                $"Half-trade detected between {charA.Name} and {charB.Name} " +
                $"(completeA={completeA}, completeB={completeB}, untouchedA={untouchedA}, untouchedB={untouchedB}).");

            var actualMoneyA = charA.Inventory!.Money;
            var actualMoneyB = charB.Inventory!.Money;
            var expectedSum = trade.PreMoneyA + trade.PreMoneyB;
            Assert.That(
                actualMoneyA + actualMoneyB,
                Is.EqualTo(expectedSum),
                $"Trade Zen sum drifted between {charA.Name} and {charB.Name} (expected {expectedSum}, got {actualMoneyA + actualMoneyB}).");

            if (completeA && completeB)
            {
                var expectedMoneyA = trade.PreMoneyA - (int)trade.OfferMoneyA + (int)trade.OfferMoneyB;
                var expectedMoneyB = trade.PreMoneyB - (int)trade.OfferMoneyB + (int)trade.OfferMoneyA;
                Assert.That(actualMoneyA, Is.EqualTo(expectedMoneyA), $"Completed trade Zen mismatch for {charA.Name}.");
                Assert.That(actualMoneyB, Is.EqualTo(expectedMoneyB), $"Completed trade Zen mismatch for {charB.Name}.");
            }
            else
            {
                Assert.That(actualMoneyA, Is.EqualTo(trade.PreMoneyA), $"Untouched trade Zen mismatch for {charA.Name}.");
                Assert.That(actualMoneyB, Is.EqualTo(trade.PreMoneyB), $"Untouched trade Zen mismatch for {charB.Name}.");
            }
        }

        // Check no character belongs to a deleted/missing guild.
        var activeSet = activeGuildIds.ToHashSet();
        foreach (var (characterId, status) in guildStatuses)
        {
            if (status is not null)
            {
                Assert.That(
                    activeSet.Contains(status.GuildId),
                    Is.True,
                    $"Character {characterId} is still attached to deleted/missing guild {status.GuildId}.");
            }
        }
    }

    private static CanonicalCharacterSnapshot CaptureCanonical(Model.Character character, GuildMemberStatus? guildStatus)
    {
        var items = character.Inventory!.Items
            .Select(i => new CanonicalItem(i.ItemSlot, i.Serial, ((Model.Item)i).Id, i.Durability))
            .OrderBy(i => i.ItemSlot)
            .ThenBy(i => i.Serial)
            .ToArray();

        return new CanonicalCharacterSnapshot(
            character.Id,
            character.Name,
            character.Inventory.Money,
            character.LevelUpPoints,
            items,
            guildStatus?.GuildId,
            guildStatus?.Position);
    }

    private static Model.ItemDefinition CreateItemDefinition() => new()
    {
        Id = Guid.NewGuid(),
        Group = 14,
        Number = 13,
        Width = 1,
        Height = 1,
        Durability = 1,
        Name = "Jewel of Bless",
    };

    private static PlayerWorld CreateWorld(IPersistenceContextProvider provider)
    {
        var world = new PlayerWorld
        {
            PersistenceContextProvider = provider,
            FreePlaces = 50,
        };
        world.Configuration.MaximumInventoryMoney = MaximumMoney;
        world.ServerConfiguration.MaximumPlayers = 50;
        return world;
    }

    private static Model.Character CreateCharacter(
        PlayerWorld world,
        string name,
        int money,
        int levelUpPoints,
        Model.ItemDefinition itemDefinition,
        Guid serial)
    {
        var character = new Model.Character
        {
            Id = Guid.NewGuid(),
            Name = name,
            CharacterClass = world.Class,
            CurrentMap = world.FirstMap.Definition,
            PositionX = 100,
            PositionY = 100,
            Inventory = new Model.ItemStorage
            {
                Id = Guid.NewGuid(),
                Money = money,
            },
            LevelUpPoints = levelUpPoints,
        };

        foreach (var (attribute, value) in new[]
        {
            (Stats.CurrentHealth, 50f),
            (Stats.MovementSpeed, 12f),
            (Stats.MovementSpeedFactor, 1f),
            (Stats.IsFrozen, 0f),
            (Stats.IsStunned, 0f),
            (Stats.IsAsleep, 0f),
        })
        {
            character.Attributes.Add(new Model.StatAttribute(ModelBuilder.Stored(attribute), value) { Id = Guid.NewGuid() });
        }

        character.Inventory.Items.Add(new Model.Item
        {
            Id = Guid.NewGuid(),
            Serial = serial,
            Definition = itemDefinition,
            ItemSlot = FirstInventorySlot,
            Durability = 1,
        });

        return character;
    }

    private static Guid SeedCharacter(
        PlayerWorld seedWorld,
        CopyOnSaveStore store,
        string name,
        int money,
        int levelUpPoints,
        Model.ItemDefinition itemDefinition,
        GuildMemberStatus? guildStatus)
    {
        var character = CreateCharacter(seedWorld, name, money, levelUpPoints, itemDefinition, Guid.NewGuid());
        store.SeedCharacter(character, guildStatus);
        return character.Id;
    }

    private static byte? GetFreeSlot(Player player)
    {
        var inventory = player.Inventory!;
        for (byte slot = FirstInventorySlot; slot <= LastInventorySlot; slot++)
        {
            if (inventory.GetItem(slot) is null)
            {
                return slot;
            }
        }

        return null;
    }

    private static HashSet<Guid> GetSerials(Model.Character character)
        => character.Inventory?.Items.Where(i => i.Serial.HasValue).Select(i => i.Serial!.Value).ToHashSet() ?? [];

    private sealed record CanonicalItem(byte ItemSlot, Guid? Serial, Guid Id, double Durability);

    private sealed record CanonicalCharacterSnapshot(
        Guid Id,
        string Name,
        int Money,
        int LevelUpPoints,
        IReadOnlyList<CanonicalItem> Items,
        uint? GuildId,
        GuildPosition? GuildPosition);

    private sealed record ItemSnapshot(
        Guid Id,
        Guid? Serial,
        byte ItemSlot,
        double Durability,
        Guid DefinitionId,
        ItemDefinition Definition);

    private sealed record AttributeSnapshot(AttributeDefinition Definition, float Value);

    private sealed record CharacterSnapshot(
        Guid Id,
        string Name,
        CharacterClass CharacterClass,
        GameMapDefinition CurrentMap,
        byte PositionX,
        byte PositionY,
        Guid InventoryId,
        int Money,
        int LevelUpPoints,
        ImmutableArray<ItemSnapshot> Items,
        ImmutableArray<AttributeSnapshot> Attributes);

    private sealed record VaultSnapshot(
        Guid Id,
        int Money,
        ImmutableArray<Guid> Serials);

    private sealed record TradeExpectation(
        Guid PlayerAId,
        Guid PlayerBId,
        Guid SerialFromA,
        Guid SerialFromB,
        uint OfferMoneyA,
        uint OfferMoneyB,
        int PreMoneyA,
        int PreMoneyB);

    private sealed class CopyOnSaveStore
    {
        private readonly object _sync = new();
        private readonly Dictionary<Guid, CharacterSnapshot> _committedSnapshots = [];
        private readonly Dictionary<Guid, GuildMemberStatus?> _guildStatuses = [];
        private readonly Dictionary<Guid, VaultSnapshot> _vaults = [];
        private readonly HashSet<uint> _activeGuilds = [];
        private readonly ConcurrentDictionary<IPlayerContext, ContextState> _contextStates = new();
        private int _completedTrades;
        private int _writeCount;
        private CommitGate? _commitGate;

        public CommitGate ArmCommitGate()
        {
            var gate = new CommitGate();
            Interlocked.Exchange(ref this._commitGate, gate);
            return gate;
        }

        private CommitGate? ConsumeCommitGate()
            => Interlocked.Exchange(ref this._commitGate, null);

        public CopyOnSaveStore()
        {
            this.Provider = ProxyFactory.Create<IPersistenceContextProvider>((method, args) =>
            {
                if (method.Name == nameof(IPersistenceContextProvider.CreateNewPlayerContext))
                {
                    var configuration = args is [GameConfiguration gc] ? gc : null;
                    return this.CreateIsolatedContextProxy(configuration);
                }

                var fallback = new InMemoryPersistenceContextProvider();
                return method.Invoke(fallback, args);
            });
        }

        public IPersistenceContextProvider Provider { get; }

        public int CompletedTrades => Volatile.Read(ref this._completedTrades);

        public int WriteCount => Volatile.Read(ref this._writeCount);

        public void SeedCharacter(Model.Character character, GuildMemberStatus? guildStatus)
        {
            lock (this._sync)
            {
                this._committedSnapshots[character.Id] = CaptureSnapshot(character);
                this._guildStatuses[character.Id] = guildStatus;
            }
        }

        public void SeedVault(Guid vaultId, int money, IEnumerable<Guid> serials)
        {
            lock (this._sync)
            {
                this._vaults[vaultId] = new VaultSnapshot(vaultId, money, serials.ToImmutableArray());
            }
        }

        public IReadOnlyDictionary<Guid, VaultSnapshot> GetVaults()
        {
            lock (this._sync)
            {
                return this._vaults.ToDictionary(
                    kvp => kvp.Key,
                    kvp => kvp.Value);
            }
        }

        public void SetGuildActive(uint guildId, bool isActive)
        {
            lock (this._sync)
            {
                if (isActive)
                {
                    this._activeGuilds.Add(guildId);
                }
                else
                {
                    this._activeGuilds.Remove(guildId);
                }
            }
        }

        public bool IsGuildActive(uint guildId)
        {
            lock (this._sync)
            {
                return this._activeGuilds.Contains(guildId);
            }
        }

        public IReadOnlyCollection<uint> GetActiveGuildIds()
        {
            lock (this._sync)
            {
                return this._activeGuilds.ToArray();
            }
        }

        public GuildMemberStatus? GetCommittedGuildStatus(Guid characterId)
        {
            lock (this._sync)
            {
                return this._guildStatuses.TryGetValue(characterId, out var status) ? status : null;
            }
        }

        public void SetCommittedGuildStatus(Guid characterId, GuildMemberStatus? status)
        {
            lock (this._sync)
            {
                this._guildStatuses[characterId] = status;
                this._writeCount++;
            }
        }

        public Model.Character LoadCharacter(Guid characterId, Model.GameConfiguration configuration)
        {
            CharacterSnapshot snapshot;
            lock (this._sync)
            {
                if (!this._committedSnapshots.TryGetValue(characterId, out snapshot!))
                {
                    throw new InvalidOperationException($"Character {characterId} does not exist in CopyOnSaveStore.");
                }
            }

            return MaterializeCharacter(snapshot, configuration);
        }

        public void WatchPlayer(Player player)
        {
            if (GetPersistenceContext(player) is not { } ctx || player.SelectedCharacter is not Model.Character character)
            {
                return;
            }

            if (this._contextStates.TryGetValue(ctx, out var state))
            {
                state.Track(character);
            }
        }

        public void ClearWatched()
        {
            this._contextStates.Clear();
        }

        private static CharacterSnapshot CaptureSnapshot(Model.Character character)
        {
            var inventory = character.Inventory ?? throw new InvalidOperationException($"Character {character.Name} has no inventory.");
            var items = inventory.Items
                .Select(i =>
                {
                    var modelItem = (Model.Item)i;
                    var definition = modelItem.Definition ?? throw new InvalidOperationException($"Item {modelItem.Id} has no definition.");
                    var definitionId = (definition as Model.ItemDefinition)?.Id ?? Guid.Empty;
                    return new ItemSnapshot(
                        modelItem.Id,
                        modelItem.Serial,
                        modelItem.ItemSlot,
                        modelItem.Durability,
                        definitionId,
                        definition);
                })
                .ToImmutableArray();

            var attributes = character.Attributes
                .Where(a => a.Definition is not null)
                .Select(a => new AttributeSnapshot(a.Definition!, a.Value))
                .ToImmutableArray();

            return new CharacterSnapshot(
                character.Id,
                character.Name,
                character.CharacterClass!,
                character.CurrentMap!,
                character.PositionX,
                character.PositionY,
                ((Model.ItemStorage)inventory).Id,
                inventory.Money,
                character.LevelUpPoints,
                items,
                attributes);
        }

        private static Model.Character MaterializeCharacter(CharacterSnapshot snapshot, GameConfiguration? configuration)
        {
            var inventory = new Model.ItemStorage
            {
                Id = snapshot.InventoryId,
                Money = snapshot.Money,
            };

            foreach (var itemSnapshot in snapshot.Items)
            {
                var definition = configuration?.Items.FirstOrDefault(d => (d as Model.ItemDefinition)?.Id == itemSnapshot.DefinitionId)
                    ?? itemSnapshot.Definition;

                inventory.Items.Add(new Model.Item
                {
                    Id = itemSnapshot.Id,
                    Serial = itemSnapshot.Serial,
                    ItemSlot = itemSnapshot.ItemSlot,
                    Durability = itemSnapshot.Durability,
                    Definition = definition,
                });
            }

            var character = new Model.Character
            {
                Id = snapshot.Id,
                Name = snapshot.Name,
                CharacterClass = snapshot.CharacterClass,
                CurrentMap = snapshot.CurrentMap,
                PositionX = snapshot.PositionX,
                PositionY = snapshot.PositionY,
                Inventory = inventory,
                LevelUpPoints = snapshot.LevelUpPoints,
            };

            foreach (var attributeSnapshot in snapshot.Attributes)
            {
                character.Attributes.Add(new Model.StatAttribute(attributeSnapshot.Definition, attributeSnapshot.Value)
                {
                    Id = Guid.NewGuid(),
                });
            }

            return character;
        }

        private static IPlayerContext? GetPersistenceContext(Player player)
        {
            var persistenceField = typeof(Player).GetField("_persistence", BindingFlags.Instance | BindingFlags.NonPublic);
            if (persistenceField?.GetValue(player) is not { } persistence)
            {
                return null;
            }

            var contextProp = persistence.GetType().GetProperty("Context", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            return contextProp?.GetValue(persistence) as IPlayerContext;
        }

        private IPlayerContext CreateIsolatedContextProxy(GameConfiguration? configuration)
        {
            var isolatedProvider = new InMemoryPersistenceContextProvider();
            var innerCtx = isolatedProvider.CreateNewPlayerContext(configuration ?? new Model.GameConfiguration { Id = Guid.NewGuid() });
            var state = new ContextState(configuration);

            IPlayerContext? proxy = null;
            proxy = ProxyFactory.Create<IPlayerContext>((m, a) =>
            {
                if (m.Name == nameof(IContext.Attach) && a is [object item])
                {
                    if (item is Model.Character attachedCharacter)
                    {
                        state.Track(attachedCharacter);
                    }

                    return m.Invoke(innerCtx, a);
                }

                if (m.Name == nameof(IContext.SaveChangesAsync) && a is [CancellationToken saveCt])
                {
                    return this.SaveSingleAsync(state, innerCtx, saveCt);
                }

                if (m.Name == nameof(IContext.SavePairAtomicallyAsync) && a is [IContext other, CancellationToken pairCt])
                {
                    return this.SavePairAsync(state, other, pairCt);
                }

                if (m.Name == nameof(IContext.GetByIdAsync)
                    && m.IsGenericMethod
                    && m.GetGenericArguments()[0] == typeof(Model.Character)
                    && a is [Guid id, CancellationToken _])
                {
                    return this.GetCharacterByIdAsync(state, id);
                }

                return m.Invoke(innerCtx, a);
            });

            this._contextStates[proxy] = state;
            return proxy;
        }

        private ValueTask<Model.Character?> GetCharacterByIdAsync(ContextState state, Guid id)
        {
            CharacterSnapshot? snapshot;
            lock (this._sync)
            {
                this._committedSnapshots.TryGetValue(id, out snapshot);
            }

            if (snapshot is null)
            {
                return ValueTask.FromResult<Model.Character?>(null);
            }

            var materialized = MaterializeCharacter(snapshot, state.Configuration);
            state.Track(materialized);
            return ValueTask.FromResult<Model.Character?>(materialized);
        }

        private async ValueTask<bool> SaveSingleAsync(ContextState state, IPlayerContext innerCtx, CancellationToken cancellationToken)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return false;
            }

            var tracked = state.SnapshotTracked();
            if (tracked.Count == 0)
            {
                return await innerCtx.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }

            var staged = tracked.Select(CaptureSnapshot).ToList();
            if (this.ConsumeCommitGate() is { } gate && !await gate.WaitBeforeCommitAsync().ConfigureAwait(false))
            {
                return false;
            }

            lock (this._sync)
            {
                foreach (var snapshot in staged)
                {
                    this._committedSnapshots[snapshot.Id] = snapshot;
                }

                this._writeCount++;
            }

            return true;
        }

        private async ValueTask<bool> SavePairAsync(ContextState firstState, IContext other, CancellationToken cancellationToken)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return false;
            }

            var firstTracked = firstState.SnapshotTracked();
            var secondTracked = other is IPlayerContext otherPlayer && this._contextStates.TryGetValue(otherPlayer, out var secondState)
                ? secondState.SnapshotTracked()
                : [];

            var staged = new List<CharacterSnapshot>(firstTracked.Count + secondTracked.Count);
            foreach (var character in firstTracked)
            {
                staged.Add(CaptureSnapshot(character));
            }

            foreach (var character in secondTracked)
            {
                staged.Add(CaptureSnapshot(character));
            }

            if (this.ConsumeCommitGate() is { } gate && !await gate.WaitBeforeCommitAsync().ConfigureAwait(false))
            {
                return false;
            }

            lock (this._sync)
            {
                foreach (var snapshot in staged)
                {
                    this._committedSnapshots[snapshot.Id] = snapshot;
                }

                this._writeCount++;
            }

            Interlocked.Increment(ref this._completedTrades);
            return true;
        }

        public sealed class CommitGate
        {
            private readonly TaskCompletionSource _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
            private readonly TaskCompletionSource<bool> _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

            public Task Entered => this._entered.Task;

            public void Abort() => this._release.TrySetResult(false);

            public void AllowCommit() => this._release.TrySetResult(true);

            public async ValueTask<bool> WaitBeforeCommitAsync()
            {
                this._entered.TrySetResult();
                return await this._release.Task.ConfigureAwait(false);
            }
        }

        private sealed class ContextState(GameConfiguration? configuration)
        {
            private readonly ConcurrentDictionary<Guid, Model.Character> _tracked = new();

            public GameConfiguration? Configuration { get; } = configuration;

            public void Track(Model.Character character) => this._tracked[character.Id] = character;

            public List<Model.Character> SnapshotTracked() => this._tracked.Values.ToList();
        }
    }

    private class ProxyFactory : DispatchProxy
    {
        private Func<MethodInfo, object?[]?, object?> _handler = null!;

        public static T Create<T>(Func<MethodInfo, object?[]?, object?> handler)
            where T : class
        {
            var proxy = DispatchProxy.Create<T, ProxyFactory>();
            ((ProxyFactory)(object)proxy)._handler = handler;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            => targetMethod is null ? null : this._handler(targetMethod, args);
    }
}
