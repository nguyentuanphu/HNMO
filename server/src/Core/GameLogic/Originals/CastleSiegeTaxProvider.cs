// <copyright file="CastleSiegeTaxProvider.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.PlugIns;

/// <summary>Adds the taxes of the guild which owns the castle to what players pay.</summary>
/// <param name="getTaxes">
/// Gets the taxes of a player; <c>null</c> as long as nobody owns the castle, or if the player is exempt. Without it the castle siege
/// of the game tells them.
/// </param>
public sealed class CastleSiegeTaxProvider(Func<Player, CastleSiegeTaxes?>? getTaxes = null) : ICastleSiegeTaxProvider
{
    /// <inheritdoc />
    public async ValueTask<bool> TryPayStoreCostAsync(Player player, long cost) => TryPay(player, cost, await this.GetTaxesAsync(player).ConfigureAwait(false), x => x.Store);

    /// <inheritdoc />
    /// <remarks>Other NPCs which combine items don't take the tax.</remarks>
    public async ValueTask<bool> TryPayChaosCostAsync(Player player, long cost)
        => TryPay(player, cost, player.OpenedNpc?.Definition.NpcWindow == NpcWindow.ChaosMachine ? await this.GetTaxesAsync(player).ConfigureAwait(false) : null, x => x.Chaos);

    /// <inheritdoc />
    public ValueTask<bool> TryPayHuntEntryFeeAsync(Player player) => CastleSiegePlugIn.GetContext(player.GameContext)?.TryPayHuntZoneAsync(player) ?? new(true);

    private static bool TryPay(Player player, long cost, CastleSiegeTaxes? taxes, Func<CastleSiegeTaxes, int> getPercent)
    {
        var tax = taxes is null ? 0 : CastleSiegeRules.GetTax(cost, getPercent(taxes));
        if (cost < 0 || cost + tax > int.MaxValue || !player.TryRemoveMoney((int)(cost + tax)))
        {
            return false;
        }

        if (tax > 0)
        {
            taxes!.AddTribute(tax);
        }

        return true;
    }

    private ValueTask<CastleSiegeTaxes?> GetTaxesAsync(Player player)
        => getTaxes is not null ? new(getTaxes(player)) : CastleSiegePlugIn.GetContext(player.GameContext)?.GetTaxesAsync(player) ?? default;
}
