// <copyright file="CastleSeniorOperation.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege.Actions;

using HNMO.GameLogic.Properties;

/// <summary>
/// An operation at the castle senior which changes money, items or the castle. The senior also has a mix box, so an
/// operation needs an empty box, and no item can be moved into the box until the operation is disposed.
/// </summary>
/// <remarks>
/// The backup of the inventory, which is restored when the player leaves the game with items in the box, is taken when
/// the dialog opens. It's renewed after the operation, so that it always contains the result of the operation.
/// </remarks>
internal sealed class CastleSeniorOperation : IDisposable
{
    private readonly Player _player;
    private readonly IDisposable _boxLock;

    private CastleSeniorOperation(Player player, IDisposable boxLock)
    {
        this._player = player;
        this._boxLock = boxLock;
    }

    /// <summary>
    /// Begins an operation. If the mix box isn't empty, the player gets a message.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <returns>The operation, which has to be disposed when it's done; <c>null</c>, if it's refused.</returns>
    public static async ValueTask<CastleSeniorOperation?> TryBeginAsync(Player player)
    {
        var boxLock = await player.CastleSeniorBoxLock.LockAsync().ConfigureAwait(false);
        var isStarted = false;
        try
        {
            if (player.TradingPartner is not null)
            {
                // The temporary storage and the backup belong to the trade.
                return null;
            }

            if (player.TemporaryStorage is { ItemStorage.Items.Count: > 0 })
            {
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.CastleSeniorMixBoxNotEmpty)).ConfigureAwait(false);
                return null;
            }

            isStarted = true;
            return new CastleSeniorOperation(player, boxLock);
        }
        finally
        {
            if (!isStarted)
            {
                boxLock.Dispose();
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        // Also after a failure: the box is empty, so the inventory is always the state to go back to. Without a backup,
        // the dialog was closed or left in the meantime.
        if (this._player is { BackupInventory: not null, Inventory: { } inventory })
        {
            this._player.BackupInventory = new BackupItemStorage(inventory.ItemStorage);
        }

        this._boxLock.Dispose();
    }
}
