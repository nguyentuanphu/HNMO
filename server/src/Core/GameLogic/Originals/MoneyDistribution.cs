// <copyright file="MoneyDistribution.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Splits money: each one gets the whole part of its share, and the rest goes to those with the greatest remainders, one each. It
/// stands in for the original file, which stays.
/// </summary>
public sealed class MoneyDistribution : IMoneyDistribution
{
    /// <summary>Gets the instance.</summary>
    public static MoneyDistribution Instance { get; } = new();

    /// <inheritdoc />
    public IReadOnlyList<uint> Split(uint amount, IReadOnlyList<long> weights)
    {
        Int128[] own = [.. weights.Select(x => (Int128)Math.Max(0, x))];
        if (own.All(x => x == 0))
        {
            Array.Fill(own, 1);
        }

        var sum = own.Aggregate((Int128)0, (x, y) => x + y);
        uint[] result = [.. own.Select(x => (uint)(amount * x / sum))];
        var rest = (int)(amount - result.Sum(x => x));

        // The sorting keeps the order of equal ones.
        foreach (var index in Enumerable.Range(0, own.Length).OrderByDescending(x => (amount * own[x]) % sum).Take(rest))
        {
            result[index]++;
        }

        return result;
    }
}
