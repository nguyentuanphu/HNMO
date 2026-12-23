// <copyright file="CastleSiegeTaxProvider.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>Adds the taxes of the guild which owns the castle to what players pay.</summary>
/// <param name="getTaxes">Gets the taxes of a player; <c>null</c> as long as nobody owns the castle, or if the player is exempt.</param>
/// <remarks>A stand-in for the original file. It doesn't know the castle, so it has to be told the taxes.</remarks>
public sealed class CastleSiegeTaxProvider(Func<Player, CastleSiegeTaxes?>? getTaxes = null) : ICastleSiegeTaxProvider
{
    private const int MaximumPercent = 3;

    /// <inheritdoc />
    public ValueTask<bool> TryPayStoreCostAsync(Player player, long cost) => new(TryPay(player, cost, getTaxes?.Invoke(player), x => x.Store));

    /// <inheritdoc />
    public ValueTask<bool> TryPayChaosCostAsync(Player player, long cost) => new(TryPay(player, cost, getTaxes?.Invoke(player), x => x.Chaos));

    /// <inheritdoc />
    /// <remarks>Missing: the fee comes with the castle siege.</remarks>
    public ValueTask<bool> TryPayHuntEntryFeeAsync(Player player) => new(true);

    private static bool TryPay(Player player, long cost, CastleSiegeTaxes? taxes, Func<CastleSiegeTaxes, int> getPercent)
    {
        var tax = taxes is null ? 0 : cost * Math.Clamp(getPercent(taxes), 0, MaximumPercent) / 100;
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
}
