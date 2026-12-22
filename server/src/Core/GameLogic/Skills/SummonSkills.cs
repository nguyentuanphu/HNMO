// <copyright file="SummonSkills.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Skills;

/// <summary>The skills which summon a monster.</summary>
public static class SummonSkills
{
    private static readonly Dictionary<short, short[]> Monsters = new()
    {
        [30] = [26],
        [31] = [32],
        [32] = [21],
        [33] = [20],
        [34] = [10],
        [35] = [150],
        [36] = [151],
        [432] = [597, 353],
        [711] = [351],
        [721] = [37],
    };

    /// <summary>Gets the monster which a skill summons.</summary>
    /// <param name="skillNumber">The number of the skill.</param>
    /// <param name="exists">Tells whether the server has a monster with this number.</param>
    /// <returns>The number of the monster, or <c>null</c>, if the skill doesn't summon one.</returns>
    public static short? GetMonsterNumber(short skillNumber, Func<short, bool> exists)
        => Monsters.TryGetValue(skillNumber, out var numbers) ? numbers.Where(exists).Select(number => (short?)number).FirstOrDefault() : null;
}
