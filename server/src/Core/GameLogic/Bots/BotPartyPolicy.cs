// <copyright file="BotPartyPolicy.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

/// <summary>How bots form parties.</summary>
public static class BotPartyPolicy
{
    /// <summary>The fewest members of a party of bots.</summary>
    public const int MinPartySize = 2;

    /// <summary>The most members of a party of bots.</summary>
    public const int MaxPartySize = 5;

    /// <summary>How far the levels in a party can be apart.</summary>
    public const int MaxLevelGap = 12;

    private const double PartiedShare = 0.80;
    private const double AverageSize = 3.0;

    /// <summary>Estimates how many parties there will be. Each one should have an elf who supports it.</summary>
    /// <param name="botCount">The number of bots.</param>
    /// <returns>The number of parties.</returns>
    public static int EstimatePartyCount(int botCount) => (int)Math.Ceiling(botCount * PartiedShare / AverageSize);
}
