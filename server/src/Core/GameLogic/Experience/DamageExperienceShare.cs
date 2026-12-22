// <copyright file="DamageExperienceShare.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Shares the experience of a monster between its attackers by their damage.
/// </summary>
public static class DamageExperienceShare
{
    /// <summary>Groups the attackers by party and determines the share of each group.</summary>
    /// <typeparam name="T">The type of the players.</typeparam>
    /// <param name="damages">The damage of each attacker.</param>
    /// <param name="isConfigured">Whether experience is shared by damage at all.</param>
    /// <returns>The groups in the order of their first attacker, or <c>null</c> when the experience isn't shared.</returns>
    public static IReadOnlyList<DamageGroup<T>>? Split<T>(IReadOnlyCollection<DamageDealt<T>> damages, bool isConfigured)
    {
        if (!isConfigured || damages.Count <= 1)
        {
            return null;
        }

        var total = (double)Math.Max(1L, damages.Sum(damage => damage.Damage));
        return damages
            .Select((damage, index) => (Damage: damage, Single: damage.Party is null ? index : -1))
            .GroupBy(entry => (entry.Damage.Party, entry.Single), entry => entry.Damage)
            .Select(group => new DamageGroup<T>(
                group.Select(damage => damage.Attacker).ToArray(),
                group.MaxBy(damage => damage.Damage)!.Attacker,
                group.Key.Party is not null,
                group.Sum(damage => damage.Damage) / total))
            .ToArray();
    }

    /// <summary>Scales the experience of a single player by a share. Halves are rounded to the even number.</summary>
    /// <param name="experience">The experience, after the random roll.</param>
    /// <param name="share">The share of the damage.</param>
    /// <returns>The scaled experience.</returns>
    public static int Scale(int experience, double share) => (int)Math.Round(experience * Math.Clamp(share, 0, 1));
}
