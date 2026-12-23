// <copyright file="MoneyPayment.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>Gives money from the ground to those among whom it's split.</summary>
internal static class MoneyPayment
{
    /// <summary>Gives the money.</summary>
    /// <param name="drop">The money.</param>
    /// <param name="picker">Who picks it up, and always has a part of it.</param>
    /// <returns><c>false</c> if nobody got anything.</returns>
    /// <remarks>
    /// The parts of those who can't get any are split once more among the others. What somebody can't take isn't. Unconfirmed: money
    /// without shares, for example from a plug-in, is only for the picker.
    /// </remarks>
    public static bool Pay(DroppedMoney drop, Player picker)
    {
        var distribution = picker.GameContext.MoneyDistribution;
        var shares = drop.Shares.Any(x => x.Player == picker) ? drop.Shares : [.. drop.Shares, new(picker, 0)];
        var parts = shares.Zip(distribution.Split(drop.Amount, [.. shares.Select(x => x.Experience)]), (share, amount) => (share.Player, Amount: amount)).ToList();
        var eligible = parts.Where(x => x.Player == picker || IsEligible(x.Player, picker, drop.CurrentMap)).ToList();
        var forfeited = (uint)(drop.Amount - eligible.Sum(x => x.Amount));
        var more = distribution.Split(forfeited, [.. eligible.Select(x => (long)x.Amount)]);
        var isPaid = false;
        foreach (var ((player, amount), addition) in eligible.Zip(more))
        {
            isPaid |= player == picker ? player.TryReceiveMoney(amount + addition) : player.TryReceivePartyMoney(amount + addition);
        }

        return isPaid;
    }

    private static bool IsEligible(Player player, Player picker, GameMap map)
        => picker.Party is { } party && player.Party == party && player.CurrentMap == map && player.Attributes is not null
            && !map.Terrain.SafezoneMap[player.Position.X, player.Position.Y];
}
