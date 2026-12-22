// <copyright file="TradeOffer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Limits;

/// <summary>The money of a player during a trade.</summary>
/// <param name="Money">The money which the player keeps.</param>
/// <param name="TradingMoney">The money which the player offers.</param>
public readonly record struct TradeOffer(int Money, int TradingMoney)
{
    /// <summary>Finishes a trade. If one player would get too much money, nothing changes, and both have to take back their offers.</summary>
    /// <param name="first">The money of the first player.</param>
    /// <param name="second">The money of the second player.</param>
    /// <param name="maximum">The most money which a player can have.</param>
    /// <returns>Whether the money could change hands, and the money of both players after that.</returns>
    public static (bool Succeeded, TradeOffer First, TradeOffer Second) Finish(TradeOffer first, TradeOffer second, int maximum)
    {
        var toFirst = (long)first.Money + second.TradingMoney;
        var toSecond = (long)second.Money + first.TradingMoney;
        return toFirst <= maximum && toSecond <= maximum
            ? (true, new((int)toFirst, 0), new((int)toSecond, 0))
            : (false, first, second);
    }

    /// <summary>Takes back the offer when a trade is cancelled.</summary>
    /// <returns>The money of the player after that, and the part of the offer for which there was no space.</returns>
    /// <remarks>Assumption: what doesn't fit into an <see cref="int"/> stays in the offer, so that no money is lost.</remarks>
    public TradeOffer TakeBack()
    {
        var amount = (int)Math.Min(this.TradingMoney, (long)int.MaxValue - this.Money);
        return new(this.Money + amount, this.TradingMoney - amount);
    }

    /// <summary>Changes the offered money.</summary>
    /// <param name="amount">The new offer.</param>
    /// <param name="maximum">The most money which a player can have.</param>
    /// <returns>The new amounts, or <c>null</c>, if the offer isn't possible. That includes a rest which is too large for an <see cref="int"/>, which is an assumption.</returns>
    public TradeOffer? Change(uint amount, int maximum)
    {
        var available = (long)this.Money + this.TradingMoney;
        var rest = available - amount;
        return rest is < 0 or > int.MaxValue || amount > maximum ? null : new((int)rest, (int)amount);
    }
}
