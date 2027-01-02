// <copyright file="Batch119DoubleRestartMidSaveTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using System.Collections.Generic;
using System.Linq;
using HNMO.Persistence.EntityFramework.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>Tests Batch 119 Item 2: two hard restarts in the middle of a save preserve every item serial, Zen balance, and coin balance with zero loss or duplication.</summary>
[TestFixture]
internal sealed class Batch119DoubleRestartMidSaveTests
{
    private const int InitialWCoinA = 500;
    private const int InitialWCoinB = 200;
    private const int InitialVaultZenA = 10_000;
    private const int InitialVaultZenB = 5_000;
    private const int InitialInvZenA = 25_000;
    private const int InitialInvZenB = 15_000;
    private const int ExpectedTotalWCoinC = InitialWCoinA + InitialWCoinB;
    private const int ExpectedTotalZen = InitialVaultZenA + InitialVaultZenB + InitialInvZenA + InitialInvZenB;

    /// <summary>Offline red-check confirming the conservation assertion rejects a lost item, duplicated serial, wrong coin sum, or wrong Zen sum.</summary>
    [Test]
    public void AssertConservationRejectsLostOrDuplicatedItemsAndCoins()
    {
        var serialA1 = Guid.NewGuid();
        var serialA2 = Guid.NewGuid();
        var serialB1 = Guid.NewGuid();
        var expectedOwners = new Dictionary<Guid, string>
        {
            [serialA1] = "HeroA",
            [serialA2] = "HeroA",
            [serialB1] = "HeroB",
        };

        var baseline = new TradeSnapshot(
            WCoinA: InitialWCoinA,
            WCoinB: InitialWCoinB,
            VaultZenA: InitialVaultZenA,
            VaultZenB: InitialVaultZenB,
            InvZenA: InitialInvZenA,
            InvZenB: InitialInvZenB,
            Items: [(serialA1, "HeroA"), (serialA2, "HeroA"), (serialB1, "HeroB")]);

        // Valid baseline passes.
        Assert.DoesNotThrow(() => AssertConservation(baseline, expectedOwners, ExpectedTotalWCoinC, ExpectedTotalZen));

        // Lost item serial is rejected.
        var lostItem = baseline with { Items = [(serialA2, "HeroA"), (serialB1, "HeroB")] };
        Assert.Throws<AssertionException>(() => AssertConservation(lostItem, expectedOwners, ExpectedTotalWCoinC, ExpectedTotalZen));

        // Duplicated item serial is rejected.
        var duplicatedItem = baseline with { Items = [(serialA1, "HeroA"), (serialA1, "HeroB"), (serialA2, "HeroA"), (serialB1, "HeroB")] };
        Assert.Throws<AssertionException>(() => AssertConservation(duplicatedItem, expectedOwners, ExpectedTotalWCoinC, ExpectedTotalZen));

        // Doubled / drifted WCoinC sum is rejected.
        var doubledCoin = baseline with { WCoinB = InitialWCoinB + 120 };
        Assert.Throws<AssertionException>(() => AssertConservation(doubledCoin, expectedOwners, ExpectedTotalWCoinC, ExpectedTotalZen));

        // Doubled / drifted Zen sum is rejected.
        var doubledZen = baseline with { InvZenB = InitialInvZenB + 7_000 };
        Assert.Throws<AssertionException>(() => AssertConservation(doubledZen, expectedOwners, ExpectedTotalWCoinC, ExpectedTotalZen));
    }

    /// <summary>Real PostgreSQL integration test: two mid-save restarts (uncommitted transactions rolled back) preserve exact pre-commit state across Trade #1 and reverse Trade #2.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TwoMidSaveRestartsPreserveItemsAndCoinsOnPostgresAsync()
    {
        if (Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES") is not { Length: > 0 })
        {
            Assert.Ignore("HNMO_TEST_POSTGRES isn't set.");
        }

        await using var db = await TestDatabase.CreateAsync().ConfigureAwait(false);
        var provider = new NonCachingRepositoryProvider(() => new EntityDataContext(db.Options));

        var serialA1 = Guid.NewGuid();
        var serialA2 = Guid.NewGuid();
        var serialB1 = Guid.NewGuid();

        Guid accountIdA;
        Guid accountIdB;
        Guid itemDefId;

        using (var seedDb = new EntityDataContext(db.Options))
        using (var seed = new EntityFrameworkContext(seedDb, provider, NullLogger<EntityFrameworkContext>.Instance))
        {
            var characterClass = seed.CreateNew<HNMO.DataModel.Configuration.CharacterClass>();
            var itemDefinition = seed.CreateNew<HNMO.DataModel.Configuration.Items.ItemDefinition>();
            itemDefId = ((ItemDefinition)itemDefinition).Id;

            var accA = seed.CreateNew<Account>();
            accA.LoginName = "b119a";
            accA.WCoinC = InitialWCoinA;
            accA.Vault = seed.CreateNew<HNMO.DataModel.Entities.ItemStorage>();
            accA.Vault.Money = InitialVaultZenA;
            var heroA = seed.CreateNew<HNMO.DataModel.Entities.Character>();
            heroA.Name = "HeroA";
            heroA.CharacterClass = characterClass;
            heroA.Inventory = seed.CreateNew<HNMO.DataModel.Entities.ItemStorage>();
            heroA.Inventory.Money = InitialInvZenA;
            AddTrackedItem(seed, heroA.Inventory, itemDefId, serialA1, slot: 0);
            AddTrackedItem(seed, heroA.Inventory, itemDefId, serialA2, slot: 1);
            accA.Characters.Add(heroA);

            var accB = seed.CreateNew<Account>();
            accB.LoginName = "b119b";
            accB.WCoinC = InitialWCoinB;
            accB.Vault = seed.CreateNew<HNMO.DataModel.Entities.ItemStorage>();
            accB.Vault.Money = InitialVaultZenB;
            var heroB = seed.CreateNew<HNMO.DataModel.Entities.Character>();
            heroB.Name = "HeroB";
            heroB.CharacterClass = characterClass;
            heroB.Inventory = seed.CreateNew<HNMO.DataModel.Entities.ItemStorage>();
            heroB.Inventory.Money = InitialInvZenB;
            AddTrackedItem(seed, heroB.Inventory, itemDefId, serialB1, slot: 0);
            accB.Characters.Add(heroB);

            Assert.That(await seed.SaveChangesAsync().ConfigureAwait(false), Is.True);
            accountIdA = accA.Id;
            accountIdB = accB.Id;
        }

        var preTradeOwners = new Dictionary<Guid, string>
        {
            [serialA1] = "HeroA",
            [serialA2] = "HeroA",
            [serialB1] = "HeroB",
        };

        // Mid-save restart #1: begin a real PostgreSQL transaction, write partial Trade #1 changes,
        // and abort/dispose both contexts before commit (simulating a hard stop mid-save).
        using (var dbA1 = new EntityDataContext(db.Options))
        using (var dbB1 = new EntityDataContext(db.Options))
        using (var ctxA1 = new EntityFrameworkContext(dbA1, provider, NullLogger<EntityFrameworkContext>.Instance))
        using (var ctxB1 = new EntityFrameworkContext(dbB1, provider, NullLogger<EntityFrameworkContext>.Instance))
        {
            var accA = await LoadAccountGraphAsync(dbA1, accountIdA).ConfigureAwait(false);
            var accB = await LoadAccountGraphAsync(dbB1, accountIdB).ConfigureAwait(false);
            var heroA = accA.RawCharacters.Single(c => c.Name == "HeroA");
            var heroB = accB.RawCharacters.Single(c => c.Name == "HeroB");

            await using var txA1 = await dbA1.Database.BeginTransactionAsync().ConfigureAwait(false);
            var movingItem = heroA.RawInventory!.RawItems.Single(i => i.Serial == serialA1);
            heroA.RawInventory.RawItems.Remove(movingItem);
            dbA1.Remove(movingItem);
            accA.WCoinC -= 120;
            heroA.RawInventory.Money -= 7_000;
            await dbA1.SaveChangesAsync().ConfigureAwait(false);

            // Simulate pending partner write that never commits before process termination.
            accB.WCoinC += 120;
            heroB.RawInventory!.Money += 7_000;
            AddTrackedItem(ctxB1, heroB.RawInventory, itemDefId, serialA1, slot: 2);

            await txA1.RollbackAsync().ConfigureAwait(false);
        }

        // Restart #1 verification: brand-new context reads exact pre-trade state.
        var afterRestart1 = await ReadSnapshotAsync(db.Options, provider, accountIdA, accountIdB).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            AssertConservation(afterRestart1, preTradeOwners, ExpectedTotalWCoinC, ExpectedTotalZen);
            Assert.That(afterRestart1.WCoinA, Is.EqualTo(InitialWCoinA));
            Assert.That(afterRestart1.WCoinB, Is.EqualTo(InitialWCoinB));
            Assert.That(afterRestart1.InvZenA, Is.EqualTo(InitialInvZenA));
            Assert.That(afterRestart1.InvZenB, Is.EqualTo(InitialInvZenB));
            Assert.That(afterRestart1.VaultZenA, Is.EqualTo(InitialVaultZenA));
            Assert.That(afterRestart1.VaultZenB, Is.EqualTo(InitialVaultZenB));
        });

        // Trade #1 commits atomically: serialA1, 120 WCoinC, and 7,000 inventory Zen move A -> B.
        using (var dbA2 = new EntityDataContext(db.Options))
        using (var dbB2 = new EntityDataContext(db.Options))
        using (var ctxA2 = new EntityFrameworkContext(dbA2, provider, NullLogger<EntityFrameworkContext>.Instance))
        using (var ctxB2 = new EntityFrameworkContext(dbB2, provider, NullLogger<EntityFrameworkContext>.Instance))
        {
            var accA = await LoadAccountGraphAsync(dbA2, accountIdA).ConfigureAwait(false);
            var accB = await LoadAccountGraphAsync(dbB2, accountIdB).ConfigureAwait(false);
            var heroA = accA.RawCharacters.Single(c => c.Name == "HeroA");
            var heroB = accB.RawCharacters.Single(c => c.Name == "HeroB");

            var movingItem = heroA.RawInventory!.RawItems.Single(i => i.Serial == serialA1);
            heroA.RawInventory.RawItems.Remove(movingItem);
            await ctxA2.DeleteAsync(movingItem).ConfigureAwait(false);
            AddTrackedItem(ctxB2, heroB.RawInventory!, itemDefId, serialA1, slot: 2);

            accA.WCoinC -= 120;
            accB.WCoinC += 120;
            heroA.RawInventory.Money -= 7_000;
            heroB.RawInventory.Money += 7_000;

            Assert.That(await ctxA2.SavePairAtomicallyAsync(ctxB2).ConfigureAwait(false), Is.True);
        }

        var postTrade1Owners = new Dictionary<Guid, string>
        {
            [serialA1] = "HeroB",
            [serialA2] = "HeroA",
            [serialB1] = "HeroB",
        };

        var afterTrade1 = await ReadSnapshotAsync(db.Options, provider, accountIdA, accountIdB).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            AssertConservation(afterTrade1, postTrade1Owners, ExpectedTotalWCoinC, ExpectedTotalZen);
            Assert.That(afterTrade1.WCoinA, Is.EqualTo(InitialWCoinA - 120));
            Assert.That(afterTrade1.WCoinB, Is.EqualTo(InitialWCoinB + 120));
            Assert.That(afterTrade1.InvZenA, Is.EqualTo(InitialInvZenA - 7_000));
            Assert.That(afterTrade1.InvZenB, Is.EqualTo(InitialInvZenB + 7_000));
        });

        // Mid-save restart #2: begin a real PostgreSQL transaction in the reverse direction (B -> A),
        // flush writes into the uncommitted transaction, then dispose/rollback before commit.
        using (var dbA3 = new EntityDataContext(db.Options))
        using (var dbB3 = new EntityDataContext(db.Options))
        using (var ctxA3 = new EntityFrameworkContext(dbA3, provider, NullLogger<EntityFrameworkContext>.Instance))
        using (var ctxB3 = new EntityFrameworkContext(dbB3, provider, NullLogger<EntityFrameworkContext>.Instance))
        {
            var accA = await LoadAccountGraphAsync(dbA3, accountIdA).ConfigureAwait(false);
            var accB = await LoadAccountGraphAsync(dbB3, accountIdB).ConfigureAwait(false);
            var heroA = accA.RawCharacters.Single(c => c.Name == "HeroA");
            var heroB = accB.RawCharacters.Single(c => c.Name == "HeroB");

            await using var txB3 = await dbB3.Database.BeginTransactionAsync().ConfigureAwait(false);
            var movingItem = heroB.RawInventory!.RawItems.Single(i => i.Serial == serialB1);
            heroB.RawInventory.RawItems.Remove(movingItem);
            dbB3.Remove(movingItem);
            accB.WCoinC -= 50;
            heroB.RawInventory.Money -= 3_000;
            await dbB3.SaveChangesAsync().ConfigureAwait(false);

            // Simulate pending partner write lost on crash before commit.
            accA.WCoinC += 50;
            heroA.RawInventory!.Money += 3_000;
            AddTrackedItem(ctxA3, heroA.RawInventory, itemDefId, serialB1, slot: 3);

            // Intentionally dispose txB3 without calling CommitAsync to simulate hard stop mid-save.
        }

        // Restart #2 verification: brand-new context reads exact post-Trade-#1 state.
        var afterRestart2 = await ReadSnapshotAsync(db.Options, provider, accountIdA, accountIdB).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            AssertConservation(afterRestart2, postTrade1Owners, ExpectedTotalWCoinC, ExpectedTotalZen);
            Assert.That(afterRestart2.WCoinA, Is.EqualTo(InitialWCoinA - 120));
            Assert.That(afterRestart2.WCoinB, Is.EqualTo(InitialWCoinB + 120));
            Assert.That(afterRestart2.InvZenA, Is.EqualTo(InitialInvZenA - 7_000));
            Assert.That(afterRestart2.InvZenB, Is.EqualTo(InitialInvZenB + 7_000));
            Assert.That(afterRestart2.VaultZenA, Is.EqualTo(InitialVaultZenA));
            Assert.That(afterRestart2.VaultZenB, Is.EqualTo(InitialVaultZenB));
        });

        // Trade #2 commits cleanly in the reverse direction: serialB1, 50 WCoinC, and 3,000 inventory Zen move B -> A.
        using (var dbA4 = new EntityDataContext(db.Options))
        using (var dbB4 = new EntityDataContext(db.Options))
        using (var ctxA4 = new EntityFrameworkContext(dbA4, provider, NullLogger<EntityFrameworkContext>.Instance))
        using (var ctxB4 = new EntityFrameworkContext(dbB4, provider, NullLogger<EntityFrameworkContext>.Instance))
        {
            var accA = await LoadAccountGraphAsync(dbA4, accountIdA).ConfigureAwait(false);
            var accB = await LoadAccountGraphAsync(dbB4, accountIdB).ConfigureAwait(false);
            var heroA = accA.RawCharacters.Single(c => c.Name == "HeroA");
            var heroB = accB.RawCharacters.Single(c => c.Name == "HeroB");

            var movingItem = heroB.RawInventory!.RawItems.Single(i => i.Serial == serialB1);
            heroB.RawInventory.RawItems.Remove(movingItem);
            await ctxB4.DeleteAsync(movingItem).ConfigureAwait(false);
            AddTrackedItem(ctxA4, heroA.RawInventory!, itemDefId, serialB1, slot: 3);

            accB.WCoinC -= 50;
            accA.WCoinC += 50;
            heroB.RawInventory.Money -= 3_000;
            heroA.RawInventory.Money += 3_000;

            Assert.That(await ctxB4.SavePairAtomicallyAsync(ctxA4).ConfigureAwait(false), Is.True);
        }

        var finalOwners = new Dictionary<Guid, string>
        {
            [serialA1] = "HeroB",
            [serialA2] = "HeroA",
            [serialB1] = "HeroA",
        };

        var finalSnapshot = await ReadSnapshotAsync(db.Options, provider, accountIdA, accountIdB).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            AssertConservation(finalSnapshot, finalOwners, ExpectedTotalWCoinC, ExpectedTotalZen);
            Assert.That(finalSnapshot.WCoinA, Is.EqualTo(InitialWCoinA - 120 + 50));
            Assert.That(finalSnapshot.WCoinB, Is.EqualTo(InitialWCoinB + 120 - 50));
            Assert.That(finalSnapshot.InvZenA, Is.EqualTo(InitialInvZenA - 7_000 + 3_000));
            Assert.That(finalSnapshot.InvZenB, Is.EqualTo(InitialInvZenB + 7_000 - 3_000));
            Assert.That(finalSnapshot.VaultZenA, Is.EqualTo(InitialVaultZenA));
            Assert.That(finalSnapshot.VaultZenB, Is.EqualTo(InitialVaultZenB));
        });
    }

    private static void AddTrackedItem(
        EntityFrameworkContext context,
        HNMO.DataModel.Entities.ItemStorage storage,
        Guid itemDefId,
        Guid serial,
        byte slot)
    {
        var item = (Item)context.CreateNew<HNMO.DataModel.Entities.Item>();
        item.DefinitionId = itemDefId;
        item.Serial = serial;
        item.ItemSlot = slot;
        item.Durability = 100;
        storage.Items.Add(item);
    }

    private static Task<Account> LoadAccountGraphAsync(EntityDataContext db, Guid accountId)
        => db.Set<Account>()
            .Include(a => a.RawVault!)
                .ThenInclude(v => v.RawItems)
            .Include(a => a.RawCharacters)
                .ThenInclude(c => c.RawInventory!)
                    .ThenInclude(i => i.RawItems)
            .SingleAsync(a => a.Id == accountId);

    private static async Task<TradeSnapshot> ReadSnapshotAsync(
        DbContextOptions options,
        NonCachingRepositoryProvider provider,
        Guid accountIdA,
        Guid accountIdB)
    {
        using var verifyDb = new EntityDataContext(options);

        var accA = await verifyDb.Set<Account>()
            .AsNoTracking()
            .Include(a => a.RawVault!)
                .ThenInclude(v => v.RawItems)
            .Include(a => a.RawCharacters)
                .ThenInclude(c => c.RawInventory!)
                    .ThenInclude(i => i.RawItems)
            .SingleAsync(a => a.Id == accountIdA)
            .ConfigureAwait(false);
        var accB = await verifyDb.Set<Account>()
            .AsNoTracking()
            .Include(a => a.RawVault!)
                .ThenInclude(v => v.RawItems)
            .Include(a => a.RawCharacters)
                .ThenInclude(c => c.RawInventory!)
                    .ThenInclude(i => i.RawItems)
            .SingleAsync(a => a.Id == accountIdB)
            .ConfigureAwait(false);

        var heroA = accA.RawCharacters.Single(c => c.Name == "HeroA");
        var heroB = accB.RawCharacters.Single(c => c.Name == "HeroB");

        var items = new List<(Guid Serial, string Owner)>();
        foreach (var item in accA.RawVault!.RawItems)
        {
            items.Add((item.Serial ?? Guid.Empty, "VaultA"));
        }

        foreach (var item in accB.RawVault!.RawItems)
        {
            items.Add((item.Serial ?? Guid.Empty, "VaultB"));
        }

        foreach (var item in heroA.RawInventory!.RawItems)
        {
            items.Add((item.Serial ?? Guid.Empty, heroA.Name));
        }

        foreach (var item in heroB.RawInventory!.RawItems)
        {
            items.Add((item.Serial ?? Guid.Empty, heroB.Name));
        }

        return new TradeSnapshot(
            accA.WCoinC,
            accB.WCoinC,
            accA.RawVault!.Money,
            accB.RawVault!.Money,
            heroA.RawInventory.Money,
            heroB.RawInventory.Money,
            items);
    }

    private static void AssertConservation(
        TradeSnapshot snapshot,
        IReadOnlyDictionary<Guid, string> expectedOwners,
        int expectedTotalWCoinC,
        int expectedTotalZen)
    {
        var serials = snapshot.Items.Select(x => x.Serial).ToList();
        Assert.That(serials, Has.Count.EqualTo(expectedOwners.Count), "Item count mismatch: an item was lost or duplicated.");
        Assert.That(serials.Distinct().Count(), Is.EqualTo(expectedOwners.Count), "Duplicate item serial detected.");
        Assert.That(serials, Is.EquivalentTo(expectedOwners.Keys), "Item serial set does not match expected conserved serials.");

        foreach (var (serial, owner) in snapshot.Items)
        {
            Assert.That(owner, Is.EqualTo(expectedOwners[serial]), $"Item serial {serial} is owned by '{owner}' instead of '{expectedOwners[serial]}'.");
        }

        Assert.That(snapshot.WCoinA + snapshot.WCoinB, Is.EqualTo(expectedTotalWCoinC), "Total WCoinC was not conserved.");
        Assert.That(snapshot.VaultZenA + snapshot.VaultZenB + snapshot.InvZenA + snapshot.InvZenB, Is.EqualTo(expectedTotalZen), "Total Zen was not conserved.");
    }

    private sealed record TradeSnapshot(
        int WCoinA,
        int WCoinB,
        int VaultZenA,
        int VaultZenB,
        int InvZenA,
        int InvZenB,
        IReadOnlyList<(Guid Serial, string Owner)> Items);
}
