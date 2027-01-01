// <copyright file="DifficultyPreset.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Difficulty;

/// <summary>A ready-made difficulty.</summary>
/// <param name="Id">The name which is stored.</param>
/// <param name="Experience">The percentage of the experience.</param>
/// <param name="Items">The percentage of the item drops.</param>
/// <param name="Jewels">The percentage of the chance of jewels, on top of <paramref name="Items"/>: 150 % jewels at 200 % items are three times as many jewels.</param>
/// <param name="Zen">The percentage of the Zen of monsters.</param>
/// <param name="EventZen">The percentage of the Zen of events.</param>
/// <param name="BossZen">The percentage of the Zen of world bosses.</param>
/// <param name="Upgrades">The percentages of the Chaos Machine for +10 to +15.</param>
/// <param name="Resets">The level and the Zen of a reset, from which reset count on; the lowest count first.</param>
public sealed record DifficultyPreset(
    string Id,
    int Experience,
    int Items,
    int Jewels,
    int Zen,
    int EventZen,
    int BossZen,
    IReadOnlyList<int> Upgrades,
    IReadOnlyList<(int FromResets, int Level, int Zen)> Resets)
{
    /// <summary>Gets the easy one.</summary>
    public static DifficultyPreset Easy { get; } = new("easy", 2000, 200, 150, 200, 200, 200, [120, 125, 130, 135, 140, 150], [(0, 280, 1_000_000), (50, 320, 3_000_000), (100, 350, 8_000_000)]);

    /// <summary>Gets the one in the middle; its resets are the ones of a new installation.</summary>
    public static DifficultyPreset Medium { get; } = new("medium", 500, 130, 115, 150, 130, 130, [100, 100, 100, 100, 100, 100], [(0, 350, 5_000_000), (50, 380, 10_000_000), (100, 400, 20_000_000)]);

    /// <summary>Gets the hard one.</summary>
    public static DifficultyPreset Hard { get; } = new("hard", 100, 100, 100, 100, 100, 100, [90, 85, 80, 75, 70, 65], [(0, 400, 10_000_000), (50, 400, 20_000_000), (100, 400, 40_000_000)]);

    /// <summary>Gets all of them, the easiest one first.</summary>
    public static IReadOnlyList<DifficultyPreset> All { get; } = [Easy, Medium, Hard];

    /// <summary>Gets the level and the Zen of a reset.</summary>
    /// <param name="resets">The resets which the character has.</param>
    /// <returns>The level and the Zen.</returns>
    public (int Level, int Zen) ResetAt(int resets)
    {
        var (_, level, zen) = this.Resets.LastOrDefault(entry => entry.FromResets <= resets, this.Resets[0]);
        return (level, zen);
    }
}
