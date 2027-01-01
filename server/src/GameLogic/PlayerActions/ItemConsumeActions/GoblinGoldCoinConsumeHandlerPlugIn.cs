// <copyright file="GoblinGoldCoinConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using System;
using System.Runtime.InteropServices;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlugIns;
using HNMO.Persistence;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging;

/// <summary>
/// Consume handler for the Goblin Gold Coin (<c>14:120</c>) when used directly from the inventory.
/// </summary>
[Guid("B91C4A7E-3D2F-4E81-9A5C-141200000003")]
[PlugIn]
[Display(Name = nameof(PlugInResources.GoblinGoldCoinConsumeHandlerPlugIn_Name), Description = nameof(PlugInResources.GoblinGoldCoinConsumeHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class GoblinGoldCoinConsumeHandlerPlugIn : BaseConsumeHandlerPlugIn
{
    /// <inheritdoc />
    public override ItemIdentifier Key => ItemConstants.GoblinGoldCoin;

    /// <inheritdoc />
    public override async ValueTask<bool> ConsumeItemAsync(Player player, Item item, Item? targetItem, FruitUsage fruitUsage)
    {
        if (!this.CheckPreconditions(player, item))
        {
            return false;
        }

        if (!CashShopFeaturePlugIn.GivesNewCoins)
        {
            var isVi = string.Equals(player.Culture?.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
            await player.ShowBlueMessageAsync(isVi
                ? "Hiện không thể nhận Goblin Point vì Cửa hàng Cash đang đóng."
                : "Goblin Points cannot be claimed right now because the Cash Shop is closed.").ConfigureAwait(false);
            return false;
        }

        const int points = 1;
        if (player.Account is not { } account || (long)account.GoblinPoints + points > int.MaxValue)
        {
            return false;
        }

        var succeeded = false;
        var saveConflict = false;
        await player.RunPersistenceExclusiveAsync(async () =>
        {
            if (item.Durability == 0 || (long)account.GoblinPoints + points > int.MaxValue)
            {
                return;
            }

            account.GoblinPoints += points;
            var receipt = CashShopBalanceReceipt.Record(player.PersistenceContext, account, CashShopCoinType.GoblinPoints, points, CashShopBalanceReason.PackageBonus);
            await this.ConsumeSourceItemAsync(player, item).ConfigureAwait(false);

            bool saved;
            try
            {
                saved = await player.SaveProgressAsync().ConfigureAwait(false);
            }
            catch (PersistenceConflictException ex)
            {
                player.Logger.LogWarning(ex, "Persistence conflict saving Goblin Gold Coin consume for {Player}.", player);
                account.GoblinPoints -= points;
                await CashShopBalanceReceipt.RemoveAsync(player.PersistenceContext, receipt).ConfigureAwait(false);
                item.Durability += 1;
                saveConflict = true;
                return;
            }
            catch (Exception ex)
            {
                player.Logger.LogError(ex, "Uncertain failure saving Goblin Gold Coin consume for {Player}; disconnecting without save.", player);
                player.DisconnectWithoutSave(account.GetId(), Guid.NewGuid());
                if (ex is OperationCanceledException)
                {
                    throw;
                }

                return;
            }

            if (!saved)
            {
                player.Logger.LogError("Saving Goblin Gold Coin consume returned false for {Player}; disconnecting without save.", player);
                player.DisconnectWithoutSave(account.GetId(), Guid.NewGuid());
                return;
            }

            succeeded = true;
        }).ConfigureAwait(false);

        if (saveConflict)
        {
            var isVi = string.Equals(player.Culture?.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
            await player.ShowBlueMessageAsync(isVi
                ? "Không thể lưu Goblin Point; vui lòng thử lại."
                : "Could not save Goblin Points; please try again.").ConfigureAwait(false);
            return false;
        }

        if (!succeeded)
        {
            return false;
        }

        await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.CashShopGoblinPointsReceived), points).ConfigureAwait(false);
        return true;
    }
}
