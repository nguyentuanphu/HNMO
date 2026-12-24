// <copyright file="BotPartyComposer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

/// <summary>Decides which bots go together.</summary>
/// <remarks>
/// Unconfirmed: how many bots a party gets (2 to 4 at random, so that it's 3 on average); that a bot is only alone if it's more than the
/// share which should be in a party or if nobody fits; and that the leader is the strongest one who doesn't only help others.
/// </remarks>
public static class BotPartyComposer
{
    /// <summary>The largest number of members which is drawn. Players can join until <see cref="BotPartyPolicy.MaxPartySize"/>.</summary>
    private const int LargestDraw = 4;

    /// <summary>Makes groups of bots: about the same level, each build only once, and with an elf who helps if possible.</summary>
    /// <param name="members">The bots.</param>
    /// <param name="random">The random source.</param>
    /// <returns>The groups. The first one of each group leads it.</returns>
    public static IReadOnlyList<IReadOnlyList<BotPartyCandidate>> Compose(IEnumerable<BotPartyCandidate> members, IRandomizer random)
    {
        var free = members.ToList();
        for (var i = free.Count - 1; i > 0; i--)
        {
            var other = random.NextInt(0, i + 1);
            (free[i], free[other]) = (free[other], free[i]);
        }

        // Each elf who helps should have an own party.
        free = [.. free.OrderByDescending(x => x.Build.IsSupportElf)];
        var left = BotPartyPolicy.GetPartiedCount(free.Count);
        var result = new List<IReadOnlyList<BotPartyCandidate>>();
        while (left >= BotPartyPolicy.MinPartySize && free.Count > 0)
        {
            var party = new List<BotPartyCandidate> { free[0] };
            free.RemoveAt(0);
            var size = Math.Min(left, random.NextInt(BotPartyPolicy.MinPartySize, LargestDraw + 1));
            while (party.Count < size && free.FindIndex(x => Fits(party, x)) is >= 0 and var index)
            {
                party.Add(free[index]);
                free.RemoveAt(index);
            }

            if (party.Count >= BotPartyPolicy.MinPartySize)
            {
                left -= party.Count;
                result.Add([.. party.OrderBy(x => x.Build.IsSupportElf).ThenByDescending(x => x.Level)]);
            }
        }

        return result;
    }

    private static bool Fits(List<BotPartyCandidate> party, BotPartyCandidate other)
        => party.TrueForAll(x => x.Build != other.Build && BotPartyPolicy.IsLevelGapAllowed(x.Level, other.Level));
}
