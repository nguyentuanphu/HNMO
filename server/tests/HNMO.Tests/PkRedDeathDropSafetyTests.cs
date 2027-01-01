// <copyright file="PkRedDeathDropSafetyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.LiveReload;
using HNMO.GameLogic.SeasonRules;
using HNMO.Integrity;
using HNMO.Persistence;
using HNMO.Security.Core;
using Moq;
using NUnit.Framework;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Tests for PK Red death drop faults F1 (save before detach), F2 (restore to bag if deathMap.AddAsync throws),
/// and F3 (never drop items with IsDroppable = false).
/// </summary>
[TestFixture]
public sealed class PkRedDeathDropSafetyTests
{
    private string _tempDir = null!;
    private string? _previousOverride;

    /// <summary>Isolates QuirksAndFunSettingsStore per test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousOverride = QuirksAndFunSettingsStore.SettingsPathOverrideForTests;
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-pkred-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._tempDir);
        QuirksAndFunSettingsStore.SettingsPathOverrideForTests = Path.Combine(this._tempDir, "quirks.json");
        QuirksAndFunSettingsStore.InvalidateCache();
    }

    /// <summary>Restores overrides and cleans up temp directory.</summary>
    [TearDown]
    public void TearDown()
    {
        QuirksAndFunSettingsStore.SettingsPathOverrideForTests = this._previousOverride;
        QuirksAndFunSettingsStore.InvalidateCache();
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    /// <summary>F1: Saves before Detach(candidate); if SaveChangesAsync fails, item is restored to bag and never detached.</summary>
    [Test]
    public async Task F1_PkRedDrop_SavesBeforeDetach_AndRestoresIfSaveFailsAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var item = new BasicModel.Item
        {
            Definition = new BasicModel.ItemDefinition { Group = 0, Number = 0, Width = 1, Height = 1, IsDroppable = true },
            ItemSlot = 12,
        };
        await player.Inventory!.AddItemAsync(12, item).ConfigureAwait(false);

        var saveCalledWhileRemovedFromBag = false;
        await InvokeTryDropPkRedItemAsync(
            player,
            player.Inventory,
            player.CurrentMap!,
            item,
            saveOverride: () =>
            {
                saveCalledWhileRemovedFromBag = player.Inventory.GetItem(12) is null;
                return ValueTask.FromResult(true);
            }).ConfigureAwait(false);

        Assert.That(saveCalledWhileRemovedFromBag, Is.True);
        Assert.That(player.Inventory.GetItem(12), Is.Null);

        // Now test clean persistence conflict -> item is restored to bag.
        var item2 = new BasicModel.Item
        {
            Definition = new BasicModel.ItemDefinition { Group = 0, Number = 1, Width = 1, Height = 1, IsDroppable = true },
            ItemSlot = 13,
        };
        await player.Inventory.AddItemAsync(13, item2).ConfigureAwait(false);

        await InvokeTryDropPkRedItemAsync(
            player,
            player.Inventory,
            player.CurrentMap!,
            item2,
            saveOverride: () => throw new PersistenceConflictException(new InvalidOperationException("conflict"))).ConfigureAwait(false);

        Assert.That(player.Inventory.GetItem(13), Is.SameAs(item2));
    }

    /// <summary>F2: When deathMap.AddAsync throws, the candidate item goes back into the player's bag.</summary>
    [Test]
    public async Task F2_PkRedDrop_WhenDeathMapAddThrows_RestoresItemToBagAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var item = new BasicModel.Item
        {
            Definition = new BasicModel.ItemDefinition { Group = 0, Number = 2, Width = 1, Height = 1, IsDroppable = true },
            ItemSlot = 14,
        };
        await player.Inventory!.AddItemAsync(14, item).ConfigureAwait(false);

        await InvokeTryDropPkRedItemAsync(
            player,
            player.Inventory,
            player.CurrentMap!,
            item,
            addToMapOverride: _ => throw new InvalidOperationException("map add failed")).ConfigureAwait(false);

        Assert.That(player.Inventory.GetItem(14), Is.SameAs(item));
    }

    /// <summary>F3: Items with IsDroppable = false never drop on PK Red death.</summary>
    [Test]
    public async Task F3_PkRedDrop_NeverDropsNonDroppableItemAsync()
    {
        var doc = new QuirksAndFunPersistedDocument();
        doc.S6S9Quirks.PkRedDropItemsOnDeath = true;
        doc.S6S9Quirks.PkRedDropChancePercent = 100;
        File.WriteAllText(QuirksAndFunSettingsStore.SettingsPathOverrideForTests!, System.Text.Json.JsonSerializer.Serialize(doc));
        QuirksAndFunSettingsStore.InvalidateCache();

        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.SelectedCharacter!.State = HeroState.PlayerKiller2ndStage;
        var nonDroppable = new BasicModel.Item
        {
            Definition = new BasicModel.ItemDefinition { Group = 0, Number = 3, Width = 1, Height = 1, IsDroppable = false },
            ItemSlot = 15,
        };
        await player.Inventory!.AddItemAsync(15, nonDroppable).ConfigureAwait(false);

        await player.KillInstantlyAsync().ConfigureAwait(false);

        Assert.That(player.Inventory.GetItem(15), Is.SameAs(nonDroppable));
    }

    /// <summary>F1: Uncertain save failure calls DisconnectWithoutSave and does not restore the item in memory.</summary>
    [Test]
    public async Task F1_PkRedDrop_WhenSaveThrowsUncertainException_DisconnectsWithoutSaveAndDoesNotRestoreInMemoryAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var item = new BasicModel.Item
        {
            Definition = new BasicModel.ItemDefinition { Group = 0, Number = 4, Width = 1, Height = 1, IsDroppable = true },
            ItemSlot = 16,
        };
        await player.Inventory!.AddItemAsync(16, item).ConfigureAwait(false);

        await InvokeTryDropPkRedItemAsync(
            player,
            player.Inventory,
            player.CurrentMap!,
            item,
            saveOverride: () => throw new TimeoutException("lost commit ack")).ConfigureAwait(false);

        Assert.That(player.SavesDisabled, Is.True);
        Assert.That(player.DisconnectWithoutSaveTask, Is.Not.Null);
        Assert.That(player.Inventory.GetItem(16), Is.Null);
    }

    /// <summary>F1: Cancelled save calls DisconnectWithoutSave, rethrows OperationCanceledException, and does not restore the item in memory.</summary>
    [Test]
    public async Task F1_PkRedDrop_WhenSaveIsCanceled_DisconnectsWithoutSaveRethrowsAndDoesNotRestoreAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var item = new BasicModel.Item
        {
            Definition = new BasicModel.ItemDefinition { Group = 0, Number = 5, Width = 1, Height = 1, IsDroppable = true },
            ItemSlot = 17,
        };
        await player.Inventory!.AddItemAsync(17, item).ConfigureAwait(false);

        Assert.ThrowsAsync<OperationCanceledException>(async () =>
            await InvokeTryDropPkRedItemAsync(
                player,
                player.Inventory,
                player.CurrentMap!,
                item,
                saveOverride: () => throw new OperationCanceledException("save canceled")).ConfigureAwait(false));

        Assert.That(player.SavesDisabled, Is.True);
        Assert.That(player.DisconnectWithoutSaveTask, Is.Not.Null);
        Assert.That(player.Inventory.GetItem(17), Is.Null);
    }

    /// <summary>F1: Save returning false is treated as an unknown result: disconnects without save and does not restore in memory.</summary>
    [Test]
    public async Task F1_PkRedDrop_WhenSaveReturnsFalse_DisconnectsWithoutSaveAndDoesNotRestoreAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var item = new BasicModel.Item
        {
            Definition = new BasicModel.ItemDefinition { Group = 0, Number = 6, Width = 1, Height = 1, IsDroppable = true },
            ItemSlot = 18,
        };
        await player.Inventory!.AddItemAsync(18, item).ConfigureAwait(false);

        await InvokeTryDropPkRedItemAsync(
            player,
            player.Inventory,
            player.CurrentMap!,
            item,
            saveOverride: () => ValueTask.FromResult(false)).ConfigureAwait(false);

        Assert.That(player.SavesDisabled, Is.True);
        Assert.That(player.DisconnectWithoutSaveTask, Is.Not.Null);
        Assert.That(player.Inventory.GetItem(18), Is.Null);
    }

    /// <summary>SC-1: If another player already picked up the ground item before a later error, rollback skips bag restore.</summary>
    [Test]
    public async Task SC1_PkRedDrop_WhenItemAlreadyPickedUpBeforeThrow_SkipsBagRestoreAsync()
    {
        var dropper = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var picker = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var item = new BasicModel.Item
        {
            Definition = new BasicModel.ItemDefinition { Group = 0, Number = 7, Width = 1, Height = 1, IsDroppable = true },
            ItemSlot = 19,
        };
        await dropper.Inventory!.AddItemAsync(19, item).ConfigureAwait(false);

        await InvokeTryDropPkRedItemAsync(
            dropper,
            dropper.Inventory,
            dropper.CurrentMap!,
            item,
            addToMapOverride: async dropped =>
            {
                await dropper.CurrentMap!.AddAsync(dropped).ConfigureAwait(false);
                typeof(DroppedItem).GetField("_dropTimestamp", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .SetValue(dropped, DateTime.UtcNow.AddMinutes(-1));
                var (picked, _) = await dropped.TryPickUpByAsync(picker).ConfigureAwait(false);
                Assert.That(picked, Is.True);
                throw new InvalidOperationException("post-add failure");
            }).ConfigureAwait(false);

        Assert.That(dropper.Inventory.GetItem(19), Is.Null);
        Assert.That(picker.Inventory!.Items.Any(i => ReferenceEquals(i, item)), Is.True);
    }

    /// <summary>SC-2: If expiry already claimed the ground item before rollback, rollback skips bag restore.</summary>
    [Test]
    public async Task SC2_PkRedDrop_WhenExpiryAlreadyStartedBeforeThrow_SkipsBagRestoreAsync()
    {
        var dropper = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var item = new BasicModel.Item
        {
            Definition = new BasicModel.ItemDefinition { Group = 0, Number = 8, Width = 1, Height = 1, IsDroppable = true },
            ItemSlot = 20,
        };
        await dropper.Inventory!.AddItemAsync(20, item).ConfigureAwait(false);

        await InvokeTryDropPkRedItemAsync(
            dropper,
            dropper.Inventory,
            dropper.CurrentMap!,
            item,
            addToMapOverride: async dropped =>
            {
                await dropped.ExpireAsync().ConfigureAwait(false);
                throw new InvalidOperationException("map add failed during expiry");
            }).ConfigureAwait(false);

        Assert.That(dropper.Inventory.GetItem(20), Is.Null);
    }

    private static async ValueTask InvokeTryDropPkRedItemAsync(
        Player player,
        IStorage inv,
        GameMap deathMap,
        Item candidate,
        Func<ValueTask<bool>>? saveOverride = null,
        Func<DroppedItem, ValueTask>? addToMapOverride = null)
    {
        var method = typeof(Player).GetMethod("TryDropPkRedItemOnDeathAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var task = (ValueTask)method.Invoke(player, [inv, deathMap, candidate, saveOverride, addToMapOverride])!;
        await task.ConfigureAwait(false);
    }
}
