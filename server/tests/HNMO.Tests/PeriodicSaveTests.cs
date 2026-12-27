// <copyright file="PeriodicSaveTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;

/// <summary>Who is saved every minute: everybody whose items are all in a storage which is saved.</summary>
[TestFixture]
public sealed class PeriodicSaveTests
{
    /// <summary>An open vault or shop doesn't keep a player from being saved.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task APlayerWithAnOpenVaultIsSavedAsync()
    {
        var player = await CreatePlayerInWorldAsync().ConfigureAwait(false);
        Assert.That(await player.SaveProgressWhilePlayingAsync().ConfigureAwait(false), Is.True, "in the world");
        Assert.That(await player.PlayerState.TryAdvanceToAsync(PlayerState.NpcDialogOpened).ConfigureAwait(false), Is.True);
        Assert.That(await player.SaveProgressWhilePlayingAsync().ConfigureAwait(false), Is.True, "with a dialog");
    }

    /// <summary>An item in a crafting machine is only in memory, before the mix and after it.</summary>
    /// <param name="mixed">The mix is done, so there is no copy of the inventory any more.</param>
    /// <returns>A task.</returns>
    [TestCase(true)]
    [TestCase(false)]
    public async Task APlayerWithAnItemInTheMachineIsNotSavedAsync(bool mixed)
    {
        var player = await CreatePlayerInWorldAsync().ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.NpcDialogOpened).ConfigureAwait(false);
        player.BackupInventory = mixed ? null : new BackupItemStorage(player.Inventory!.ItemStorage);
        var item = new Item { Definition = new ItemDefinition { Width = 1, Height = 1, Durability = 1 }, Durability = 1 };
        Assert.That(await player.TemporaryStorage!.AddItemAsync(0, item).ConfigureAwait(false), Is.True);
        Assert.That(await player.SaveProgressWhilePlayingAsync().ConfigureAwait(false), Is.False);

        await player.TemporaryStorage.RemoveItemAsync(item).ConfigureAwait(false);
        Assert.That(await player.SaveProgressWhilePlayingAsync().ConfigureAwait(false), Is.EqualTo(mixed), "nothing is in the machine any more");
    }

    /// <summary>Nobody is saved in the middle of a trade.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task ATradingPlayerIsNotSavedAsync()
    {
        var player = await CreatePlayerInWorldAsync().ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.TradeRequested).ConfigureAwait(false);
        Assert.That(await player.PlayerState.TryAdvanceToAsync(PlayerState.TradeOpened).ConfigureAwait(false), Is.True);
        Assert.That(await player.SaveProgressWhilePlayingAsync().ConfigureAwait(false), Is.False);
    }

    private static async Task<Player> CreatePlayerInWorldAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        if (player.PlayerState.CurrentState != PlayerState.EnteredWorld)
        {
            Assert.That(await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false), Is.True);
        }

        return player;
    }
}
