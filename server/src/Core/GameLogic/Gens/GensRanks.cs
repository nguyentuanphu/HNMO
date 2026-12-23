// <copyright file="GensRanks.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Gens;

/// <summary>What the ranks in the gens ask for.</summary>
/// <remarks>Missing: the configuration of the ranks. These are its default values.</remarks>
public static class GensRanks
{
    private const int LastLeadingRank = 8;
    private const int LeadingContribution = 10_000;

    /// <summary>The contribution for each rank after the leading ones, which need a place in the ranking too.</summary>
    private static readonly int[] MinimumContributions = [LeadingContribution, 6_000, 3_000, 1_500, 500, 0];

    /// <summary>Gets the contribution which is missing for the next better rank.</summary>
    /// <param name="contribution">The contribution so far.</param>
    /// <param name="rank">The rank. The best one is 1.</param>
    /// <returns>The missing contribution. It's 0 if there is no better rank, or if only the place in the ranking is missing.</returns>
    public static int GetMissingContributionForNextRank(int contribution, byte rank)
    {
        var next = rank - 1;
        if (next < 1 || next > LastLeadingRank + MinimumContributions.Length)
        {
            return 0;
        }

        var needed = next <= LastLeadingRank ? LeadingContribution : MinimumContributions[next - LastLeadingRank - 1];
        return Math.Max(0, needed - contribution);
    }
}
