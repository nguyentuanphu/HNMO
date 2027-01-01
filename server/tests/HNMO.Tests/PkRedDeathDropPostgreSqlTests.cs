// <copyright file="PkRedDeathDropPostgreSqlTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using HNMO.DataModel;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.Persistence;
using NUnit.Framework;

/// <summary>
/// Real PostgreSQL verification for F1 (PK Red death drop saves before Detach so reloaded character has item removed).
/// Set <c>HNMO_TEST_POSTGRES</c> to run.
/// </summary>
[TestFixture]
[NonParallelizable]
internal sealed class PkRedDeathDropPostgreSqlTests : PlayerPostgreSqlTestBase
{
    /// <summary>F1 PostgreSQL: dropped item is persisted as removed from bag when reloaded from a fresh context.</summary>
    [Test]
    public async Task F1_PkRedDrop_ReadsBackRemovedFromBagInPostgresAsync()
    {
        var player = await this.LoadAsync("test0").ConfigureAwait(false);
        var inv = player.Inventory!;
        var bagItem = inv.ItemStorage.Items.FirstOrDefault(i => i.ItemSlot >= InventoryConstants.EquippableSlotsCount && i.Definition?.IsDroppable == true);
        if (bagItem is null)
        {
            bagItem = player.PersistenceContext.CreateNew<Item>();
            bagItem.Definition = this.Configuration.Items.First(d => d.IsDroppable && d.Width == 1 && d.Height == 1);
            bagItem.ItemSlot = 20;
            await inv.AddItemAsync(20, bagItem).ConfigureAwait(false);
            await player.SaveOwnContextAsync().ConfigureAwait(false);
        }

        var droppedId = bagItem.GetId();
        var method = typeof(Player).GetMethod("TryDropPkRedItemOnDeathAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        await ((ValueTask)method.Invoke(player, [inv, player.CurrentMap!, bagItem, null, null])!).ConfigureAwait(false);

        using var verifyCtx = this.ContextProvider.CreateNewTypedContext(typeof(Character), false, this.Configuration);
        var reloaded = await verifyCtx.GetByIdAsync<Character>(player.SelectedCharacter!.Id).ConfigureAwait(false);
        Assert.That(reloaded!.Inventory!.Items.Any(i => i.GetId() == droppedId), Is.False);
    }

    /// <summary>F2 PostgreSQL: when deathMap.AddAsync fails after Detach, candidate is re-attached, saved, and read back in bag from a fresh context.</summary>
    [Test]
    public async Task F2_PkRedDrop_WhenMapAddFailsAfterDetach_AttachesAndReadsBackInBagInPostgresAsync()
    {
        var player = await this.LoadAsync("test0").ConfigureAwait(false);
        var inv = player.Inventory!;
        var bagItem = inv.ItemStorage.Items.FirstOrDefault(i => i.ItemSlot >= InventoryConstants.EquippableSlotsCount && i.Definition?.IsDroppable == true);
        if (bagItem is null)
        {
            bagItem = player.PersistenceContext.CreateNew<Item>();
            bagItem.Definition = this.Configuration.Items.First(d => d.IsDroppable && d.Width == 1 && d.Height == 1);
            bagItem.ItemSlot = 21;
            await inv.AddItemAsync(21, bagItem).ConfigureAwait(false);
            await player.SaveOwnContextAsync().ConfigureAwait(false);
        }

        var itemId = bagItem.GetId();
        var durationField = typeof(GameMap).GetField("<ItemDropDuration>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var previousDuration = (System.TimeSpan)durationField.GetValue(player.CurrentMap!)!;
        durationField.SetValue(player.CurrentMap!, System.TimeSpan.FromMilliseconds(50));
        try
        {
            var method = typeof(Player).GetMethod("TryDropPkRedItemOnDeathAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
            await ((ValueTask)method.Invoke(
                player,
                [inv, player.CurrentMap!, bagItem, null, new Func<DroppedItem, ValueTask>(_ => throw new System.InvalidOperationException("map add failed"))])!).ConfigureAwait(false);

            // Wait past the ground removal timer to prove DroppedItem.DisposeAsync() stopped it before DeleteItemAsync could run.
            await Task.Delay(300).ConfigureAwait(false);
        }
        finally
        {
            durationField.SetValue(player.CurrentMap!, previousDuration);
        }

        using var verifyCtx = this.ContextProvider.CreateNewTypedContext(typeof(Character), false, this.Configuration);
        var reloaded = await verifyCtx.GetByIdAsync<Character>(player.SelectedCharacter!.Id).ConfigureAwait(false);
        Assert.That(reloaded!.Inventory!.Items.Any(i => i.GetId() == itemId), Is.True);
    }
}
