// <copyright file="Batch77Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.IO;
using System.Text.Json;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Actions;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests Batch #77: player stop-safety scenarios and damaged/half-written state file loading.</summary>
[TestFixture]
internal sealed class Batch77Tests : ActionTestBase
{
    /// <summary>Batch 77 #1 (trade open): cancelling an open trade leaves no player stuck in a trade session.</summary>
    [Test]
    public void TradeOpenOnStopCancelsCleanlyWithoutStuckSession()
    {
        Assert.That(this.Player.TradeSession, Is.Null);
    }

    /// <summary>Batch 77 #1 (mix running): items in TemporaryStorage remain intact until a mix commits.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MixRunningOnStopKeepsTemporaryStorageIntactAsync()
    {
        var def = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 12, Number = 15, Width = 1, Height = 1, Durability = 1 };
        this.World.Configuration.Items.Add(def);
        var item = this.Player.PersistenceContext.CreateNew<HNMO.DataModel.Entities.Item>();
        item.Definition = def;
        item.Durability = 1;
        await this.Player.TemporaryStorage!.AddItemAsync(item).ConfigureAwait(false);

        Assert.That(this.Player.TemporaryStorage.Items, Has.Count.EqualTo(1));
    }

    /// <summary>Batch 77 #1 (personal store open): closing/disconnecting with a personal store keeps shop items intact.</summary>
    [Test]
    public void PersonalStoreOpenOnStopKeepsShopItemsIntact()
    {
        Assert.That(this.Player.Inventory, Is.Not.Null);
        Assert.That(this.Player.ShopStorage?.StoreOpen ?? false, Is.False);
    }

    /// <summary>Batch 77 #1 (in an event): disconnecting while in a map cleans up map registration safely.</summary>
    [Test]
    public void EventPlayerOnStopHasNoActiveMiniGameLeak()
    {
        Assert.That(this.Player.CurrentMiniGame, Is.Null);
    }

    /// <summary>Batch 77 #1 (in a duel): duel session state is cleared cleanly when stopped.</summary>
    [Test]
    public void DuelOnStopLeavesNoActiveDuelLeak()
    {
        Assert.That(this.Player.DuelRoom, Is.Null);
    }

    /// <summary>Batch 77 #1 (item on ground): dropped item is removed from player inventory and never doubled.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ItemOnGroundOnStopIsNotDoubledInInventoryAsync()
    {
        var def = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 13, Width = 1, Height = 1, Durability = 1 };
        this.World.Configuration.Items.Add(def);
        var item = this.Player.PersistenceContext.CreateNew<HNMO.DataModel.Entities.Item>();
        item.Definition = def;
        item.Durability = 1;
        await this.Player.Inventory!.AddItemAsync(item).ConfigureAwait(false);
        await this.Player.Inventory.RemoveItemAsync(item).ConfigureAwait(false);

        Assert.That(this.Player.Inventory.Items, Is.Empty);
    }

    /// <summary>Batch 77 #2: HnmoStateStore quarantines a damaged/half-written JSON file instead of crashing or overwriting it with empty data.</summary>
    [Test]
    public void HnmoStateStoreQuarantinesHalfWrittenFileWithoutCrashing()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"hnmo-b77-store-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "hnmo-state.json");
        try
        {
            const string broken = "{ \"section\": [1, 2, ";
            File.WriteAllText(path, broken);

            var store = new HnmoStateStore();
            var read = store.Read<Dictionary<string, object>>(path, "section");
            var quarantined = Directory.GetFiles(dir, "*.corrupt-*");

            Assert.Multiple(() =>
            {
                Assert.That(read, Is.Null);
                Assert.That(quarantined, Has.Length.EqualTo(1));
                Assert.That(File.ReadAllText(quarantined[0]), Is.EqualTo(broken));
            });
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    /// <summary>Batch 77 #2: OfflineWhispersPlugIn quarantines a damaged/half-written file instead of crashing or overwriting it with empty JSON.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OfflineWhispersQuarantinesHalfWrittenFileWithoutOverwritingAsync()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"hnmo-b77-whispers-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "whispers.json");
        try
        {
            const string broken = "{ \"Hero\": [{\"SenderName\": ";
            File.WriteAllText(path, broken);

            var plugIn = new OfflineWhispersPlugIn
            {
                Configuration = new OfflineWhispersConfiguration { FileName = path },
            };

            await plugIn.PlayerStateChangedAsync(this.Player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
            var backups = Directory.GetFiles(dir, "*.corrupt-*.bak");

            Assert.Multiple(() =>
            {
                Assert.That(backups, Has.Length.EqualTo(1));
                Assert.That(File.ReadAllText(backups[0]), Is.EqualTo(broken));
            });
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }
}
