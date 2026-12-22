// <copyright file="MoneySplit.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Shares the money of a kill between the members of a party.
/// </summary>
public static class MoneySplit
{
    /// <summary>Gets the experience which counts for the money of a kill, without the rate of the server.</summary>
    /// <param name="gainedExperience">The sum of the experience shares of the kill.</param>
    /// <param name="serverRate">The normal experience rate of the server.</param>
    /// <returns>The experience. Halves are rounded to the even number.</returns>
    public static long ExperienceForMoney(long gainedExperience, float serverRate)
    {
        return serverRate > 0 && gainedExperience > 0
            ? (long)Math.Round(gainedExperience / (double)serverRate)
            : gainedExperience;
    }

    /// <summary>
    /// Splits an amount by weight without losing a unit. Units which can't be divided go to the largest fractions, and
    /// to the first ones among equal fractions.
    /// </summary>
    /// <param name="amount">The amount.</param>
    /// <param name="weights">The weights. Negative ones count as 0; when no weight is positive, all are equal.</param>
    /// <returns>The share for each weight.</returns>
    public static uint[] ByWeight(uint amount, IReadOnlyList<long> weights)
    {
        var positive = weights.Select(weight => (Int128)Math.Max(0, weight)).ToArray();
        if (positive.All(weight => weight == 0))
        {
            Array.Fill(positive, 1);
        }

        var sum = positive.Aggregate(Int128.Zero, (current, weight) => current + weight);
        var shares = positive.Select(weight => (uint)(amount * weight / sum)).ToArray();
        var missing = (int)(amount - shares.Sum(share => share));
        var byFraction = Enumerable.Range(0, positive.Length).OrderByDescending(i => (amount * positive[i]) % sum);
        foreach (var index in byFraction.Take(missing))
        {
            shares[index]++;
        }

        return shares;
    }

    /// <summary>
    /// Splits an amount by experience. What members who aren't eligible would get is split once more between the others,
    /// by their first shares.
    /// </summary>
    /// <param name="amount">The amount.</param>
    /// <param name="experienceShares">The experience share of each member.</param>
    /// <param name="eligible">Whether each member is eligible, see <see cref="IsEligible"/>.</param>
    /// <returns>The amount for each member; 0 for those who aren't eligible.</returns>
    public static uint[] ForParty(uint amount, IReadOnlyList<long> experienceShares, IReadOnlyList<bool> eligible)
    {
        if (experienceShares.Count != eligible.Count)
        {
            throw new ArgumentException("Each member needs both values.", nameof(eligible));
        }

        var shares = ByWeight(amount, experienceShares);
        var receivers = Enumerable.Range(0, shares.Length).Where(i => eligible[i]).ToArray();
        var forfeited = (uint)shares.Where((_, i) => !eligible[i]).Sum(share => share);
        var extra = ByWeight(forfeited, receivers.Select(i => (long)shares[i]).ToArray());

        var result = new uint[shares.Length];
        for (var i = 0; i < receivers.Length; i++)
        {
            result[receivers[i]] = shares[receivers[i]] + extra[i];
        }

        return result;
    }

    /// <summary>Determines whether a member gets a share of the money.</summary>
    /// <param name="isInParty">Whether the member is in the party.</param>
    /// <param name="isOnSameMap">Whether the member is on the same map.</param>
    /// <param name="isInSafezone">Whether the member is in a safezone.</param>
    /// <param name="hasAttributes">Whether the attributes of the member are available.</param>
    /// <param name="isPickingUp">Whether the member is the player who picks the money up, who is eligible as well.</param>
    /// <returns><c>true</c> if the member is eligible.</returns>
    public static bool IsEligible(bool isInParty, bool isOnSameMap, bool isInSafezone, bool hasAttributes, bool isPickingUp)
    {
        return isPickingUp || (isInParty && isOnSameMap && !isInSafezone && hasAttributes);
    }
}
