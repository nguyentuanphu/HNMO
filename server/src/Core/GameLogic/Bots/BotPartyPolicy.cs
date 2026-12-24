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

    /// <summary>How many members a party has on average.</summary>
    public const double ExpectedPartySize = 3.0;

    private const double PartiedShare = 0.80;

    /// <summary>Estimates how many parties there will be. Each one should have an elf who supports it.</summary>
    /// <param name="botCount">The number of bots.</param>
    /// <returns>The number of parties.</returns>
    public static int EstimatePartyCount(int botCount) => (int)Math.Ceiling(botCount * PartiedShare / ExpectedPartySize);

    /// <summary>Gets how many bots should be in a party.</summary>
    /// <param name="botCount">The number of bots.</param>
    /// <returns>The number, rounded down.</returns>
    public static int GetPartiedCount(int botCount) => (int)(botCount * PartiedShare);

    /// <summary>Determines whether two levels are near enough for a party.</summary>
    /// <param name="first">The level of a character, with those of its resets.</param>
    /// <param name="second">The one of the other character.</param>
    /// <returns><c>true</c>, if they are.</returns>
    public static bool IsLevelGapAllowed(double first, double second) => Math.Abs(first - second) <= MaxLevelGap;
}
