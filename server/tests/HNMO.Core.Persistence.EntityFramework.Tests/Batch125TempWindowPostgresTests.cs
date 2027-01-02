// <copyright file="Batch125TempWindowPostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using System.Collections.Generic;
using System.Linq;
using HNMO.Persistence.EntityFramework.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Real PostgreSQL integration tests for Batch 125: verifies that temporary-window items
/// attached to inventory at <c>NoSlot</c> (<see cref="byte.MaxValue"/>) round-trip cleanly
/// across restarts both before and after a Chaos Machine mix commit, with zero loss and
/// zero duplication.
/// </summary>
[TestFixture]
internal sealed class Batch125TempWindowPostgresTests
{
    private const byte NoSlot = byte.MaxValue;
    private const byte BagSlot = 12;
    private const int InitialBagZen = 10_000;
    private const int MixPrice = 100;

    /// <summary>
    /// Seeds a character on real PostgreSQL with a bag item, ingredients, and a leftover item;
    /// persists open-window items at <c>NoSlot</c> before the mix, stops and reloads from a fresh
    /// <see cref="EntityFrameworkContext"/>, then commits the post-mix state (replacing the
    /// ingredient serial with the result serial while keeping the leftover <c>NoSlot</c> item),
    /// stops and reloads again, and asserts exact serial conservation at every step.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ChaosWindowOpenBeforeAndAfterMixRoundTripsThroughPostgresAsync()
    {
        if (Environment.GetEnvironmentVariable("HNMO_TEST_POSTGRES") is not { Length: > 0 })
        {
            Assert.Ignore("HNMO_TEST_POSTGRES isn't set.");
        }

        await using var db = await TestDatabase.CreateAsync().ConfigureAwait(false);
        var provider = new NonCachingRepositoryProvider(() => new EntityDataContext(db.Options));

        var bagSerial = Guid.NewGuid();
        var ingredientSerial = Guid.NewGuid();
        var leftoverSerial = Guid.NewGuid();
        var resultSerial = Guid.NewGuid();

        Guid characterId;
        Guid itemDefId;

        using (var seedDb = new EntityDataContext(db.Options))
        using (var seed = new EntityFrameworkContext(seedDb, provider, NullLogger<EntityFrameworkContext>.Instance))
        {
            var characterClass = seed.CreateNew<HNMO.DataModel.Configuration.CharacterClass>();
            var itemDefinition = seed.CreateNew<HNMO.DataModel.Configuration.Items.ItemDefinition>();
            itemDefId = ((ItemDefinition)itemDefinition).Id;

            var account = seed.CreateNew<Account>();
            account.LoginName = "b125chaos";
            account.Vault = seed.CreateNew<HNMO.DataModel.Entities.ItemStorage>();

            var hero = seed.CreateNew<HNMO.DataModel.Entities.Character>();
            hero.Name = "Batch125Hero";
            hero.CharacterClass = characterClass;
            hero.Inventory = seed.CreateNew<HNMO.DataModel.Entities.ItemStorage>();
            hero.Inventory.Money = InitialBagZen;
            AddTrackedItem(seed, hero.Inventory, itemDefId, bagSerial, BagSlot);
            AddTrackedItem(seed, hero.Inventory, itemDefId, ingredientSerial, (byte)(BagSlot + 1));
            AddTrackedItem(seed, hero.Inventory, itemDefId, leftoverSerial, (byte)(BagSlot + 2));
            account.Characters.Add(hero);

            Assert.That(await seed.SaveChangesAsync().ConfigureAwait(false), Is.True);
            characterId = hero.Id;
        }

        // Phase 1 (before mix): move ingredient and leftover into open Chaos Machine window (NoSlot) and save.
        using (var preMixDb = new EntityDataContext(db.Options))
        using (var preMixCtx = new EntityFrameworkContext(preMixDb, provider, NullLogger<EntityFrameworkContext>.Instance))
        {
            var hero = await LoadCharacterGraphAsync(preMixDb, characterId).ConfigureAwait(false);
            var ingredient = hero.RawInventory!.RawItems.Single(i => i.Serial == ingredientSerial);
            var leftover = hero.RawInventory.RawItems.Single(i => i.Serial == leftoverSerial);
            ingredient.ItemSlot = NoSlot;
            leftover.ItemSlot = NoSlot;

            Assert.That(await preMixCtx.SaveChangesAsync().ConfigureAwait(false), Is.True);
        }

        // Restart #1: read from a fresh EntityDataContext / EntityFrameworkContext.
        var afterPreMix = await ReadInventorySnapshotAsync(db.Options, characterId).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            AssertConservation(afterPreMix, [bagSerial, ingredientSerial, leftoverSerial]);
            Assert.That(afterPreMix.Items.Single(i => i.Serial == bagSerial).Slot, Is.EqualTo(BagSlot));
            Assert.That(afterPreMix.Items.Single(i => i.Serial == ingredientSerial).Slot, Is.EqualTo(NoSlot));
            Assert.That(afterPreMix.Items.Single(i => i.Serial == leftoverSerial).Slot, Is.EqualTo(NoSlot));
            Assert.That(afterPreMix.Money, Is.EqualTo(InitialBagZen));
        });

        // Phase 2 (after mix): consume ingredient, add result at NoSlot, keep leftover at NoSlot, deduct Zen.
        using (var postMixDb = new EntityDataContext(db.Options))
        using (var postMixCtx = new EntityFrameworkContext(postMixDb, provider, NullLogger<EntityFrameworkContext>.Instance))
        {
            var hero = await LoadCharacterGraphAsync(postMixDb, characterId).ConfigureAwait(false);
            var ingredient = hero.RawInventory!.RawItems.Single(i => i.Serial == ingredientSerial);
            hero.RawInventory.RawItems.Remove(ingredient);
            await postMixCtx.DeleteAsync(ingredient).ConfigureAwait(false);

            AddTrackedItem(postMixCtx, hero.RawInventory, itemDefId, resultSerial, NoSlot);
            hero.RawInventory.Money -= MixPrice;

            Assert.That(await postMixCtx.SaveChangesAsync().ConfigureAwait(false), Is.True);
        }

        // Restart #2: verify from a brand-new context that result, leftover, and bag item are conserved
        // with zero lost, zero duplicated, and the consumed ingredient is gone.
        var afterPostMix = await ReadInventorySnapshotAsync(db.Options, characterId).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            AssertConservation(afterPostMix, [bagSerial, resultSerial, leftoverSerial]);
            Assert.That(afterPostMix.Items.Any(i => i.Serial == ingredientSerial), Is.False, "Consumed ingredient must not survive post-mix restart.");
            Assert.That(afterPostMix.Items.Single(i => i.Serial == bagSerial).Slot, Is.EqualTo(BagSlot));
            Assert.That(afterPostMix.Items.Single(i => i.Serial == resultSerial).Slot, Is.EqualTo(NoSlot));
            Assert.That(afterPostMix.Items.Single(i => i.Serial == leftoverSerial).Slot, Is.EqualTo(NoSlot));
            Assert.That(afterPostMix.Money, Is.EqualTo(InitialBagZen - MixPrice));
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

    private static Task<Character> LoadCharacterGraphAsync(EntityDataContext db, Guid characterId)
        => db.Set<Character>()
            .Include(c => c.RawInventory!)
                .ThenInclude(i => i.RawItems)
            .SingleAsync(c => c.Id == characterId);

    private static async Task<InventorySnapshot> ReadInventorySnapshotAsync(DbContextOptions options, Guid characterId)
    {
        using var verifyDb = new EntityDataContext(options);
        var hero = await verifyDb.Set<Character>()
            .AsNoTracking()
            .Include(c => c.RawInventory!)
                .ThenInclude(i => i.RawItems)
            .SingleAsync(c => c.Id == characterId)
            .ConfigureAwait(false);

        var items = hero.RawInventory!.RawItems
            .Select(i => (Serial: i.Serial ?? Guid.Empty, Slot: i.ItemSlot))
            .ToList();

        return new InventorySnapshot(hero.RawInventory.Money, items);
    }

    private static void AssertConservation(InventorySnapshot snapshot, IReadOnlyCollection<Guid> expectedSerials)
    {
        var serials = snapshot.Items.Select(x => x.Serial).ToList();
        Assert.That(serials, Has.Count.EqualTo(expectedSerials.Count), "Item count mismatch: an item was lost or duplicated.");
        Assert.That(serials.Distinct().Count(), Is.EqualTo(expectedSerials.Count), "Duplicate item serial detected.");
        Assert.That(serials, Is.EquivalentTo(expectedSerials), "Persisted serial set does not match expected conserved serials.");
    }

    private sealed record InventorySnapshot(int Money, IReadOnlyList<(Guid Serial, byte Slot)> Items);
}
