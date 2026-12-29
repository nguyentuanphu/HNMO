// <copyright file="CastleSiegeTributeWithdrawAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege.Actions;

using HNMO.GameLogic.Views.CastleSiege;
using HNMO.GameLogic.Views.Inventory;

/// <summary>
/// Withdraws money from the Castle Siege treasury.
/// </summary>
public sealed class CastleSiegeTributeWithdrawAction
{
    /// <summary>
    /// Tries to withdraw tribute money into the castle owner guild master's inventory.
    /// </summary>
    /// <param name="player">The requesting player.</param>
    /// <param name="context">The Castle Siege context.</param>
    /// <param name="amount">The requested amount.</param>
    /// <returns><see langword="true"/> when the money was withdrawn.</returns>
    public async ValueTask<bool> WithdrawAsync(Player player, CastleSiegeContext? context, long amount)
    {
        var result = CastleSiegeRequestResult.Failed;
        using var operation = await CastleSeniorOperation.TryBeginAsync(player).ConfigureAwait(false);
        if (operation is not null && context is { Configuration.Enabled: true })
        {
            var ownerGuildId = await CastleSiegeTaxProvider.GetPersistentGuildMasterIdAsync(player).ConfigureAwait(false);
            await context.ExecutionLock.WaitAsync().ConfigureAwait(false);
            try
            {
                if (!context.SiegeData.IsOccupied
                    || ownerGuildId is null
                    || ownerGuildId != context.SiegeData.OwnerGuildId)
                {
                    result = CastleSiegeRequestResult.NotAuthorized;
                }
                else
                {
                    if (!context.IsRetired
                        && amount is > 0 and <= int.MaxValue
                        && amount <= context.Tribute)
                    {
                        // The money leaves the treasury in the database first, so it can never be given twice.
                        context.CollectTaxes();
                        context.SiegeData.TributeMoney -= amount;
                        try
                        {
                            await context.SaveOwnerAsync().ConfigureAwait(false);
                        }
                        catch
                        {
                            context.SiegeData.TributeMoney += amount;
                            throw;
                        }

                        if (player.TryAddMoney((int)amount))
                        {
                            result = CastleSiegeRequestResult.Success;
                        }
                        else
                        {
                            // It doesn't fit into the inventory. If this save fails, the next regular one repeats it.
                            context.SiegeData.TributeMoney += amount;
                            context.IsEconomyPersistencePending = true;
                            await context.SaveOwnerAsync().ConfigureAwait(false);
                        }
                    }
                }
            }
            finally
            {
                context.ExecutionLock.Release();
            }
        }

        if (result == CastleSiegeRequestResult.Success)
        {
            await player.InvokeViewPlugInAsync<IUpdateMoneyPlugIn>(view => view.UpdateMoneyAsync()).ConfigureAwait(false);
        }

        await player.InvokeViewPlugInAsync<ICastleSiegeTributeWithdrawResultPlugIn>(
                view => view.ShowTributeWithdrawResultAsync(
                    result,
                    result == CastleSiegeRequestResult.Success ? amount : 0))
            .ConfigureAwait(false);
        return result == CastleSiegeRequestResult.Success;
    }
}
