// <copyright file="GensRanksTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.GameLogic.Gens;

/// <summary>Tests <see cref="GensRanks"/>.</summary>
[TestFixture]
internal class GensRanksTests
{
    /// <summary>The first four are the example GGW-13 of the specification.</summary>
    /// <param name="contribution">The contribution.</param>
    /// <param name="rank">The rank.</param>
    /// <param name="expected">What is missing.</param>
    [TestCase(10, 14, 490)]
    [TestCase(1_200, 13, 300)]
    [TestCase(10_000, 9, 0)]
    [TestCase(15_000, 2, 0)]
    [TestCase(1_500, 12, 1_500)]
    [TestCase(3_000, 11, 3_000)]
    [TestCase(6_000, 10, 4_000)]
    [TestCase(9_000, 9, 1_000)]
    [TestCase(9_000, 2, 1_000)]
    [TestCase(0, 1, 0)]
    [TestCase(0, 0, 0)]
    [TestCase(0, 15, 0)]
    [TestCase(0, 16, 0)]
    public void MissingContribution(int contribution, int rank, int expected)
        => Assert.That(GensRanks.GetMissingContributionForNextRank(contribution, (byte)rank), Is.EqualTo(expected));
}
