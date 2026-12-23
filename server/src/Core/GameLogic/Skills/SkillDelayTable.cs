// <copyright file="SkillDelayTable.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Skills;

/// <summary>The times which have to pass between two uses of a skill. The skills of a group share one time.</summary>
public static class SkillDelayTable
{
    /// <summary>The part of the time which really has to pass, because of the way from the client to the server.</summary>
    public const double Tolerance = 0.8;

    private static readonly (int Milliseconds, short[] Skills)[] Groups =
    [
        (200, [441]),
        (700, [264, 560, 561]),
        (1200, [270]),
        (1500, [76]),
        (3000, [265, 564, 566]),
        (3000, [425]),
        (3000, [430, 433]),
        (4000, [221, 459]),
        (4000, [222, 460]),
        (4000, [223]),
        (4000, [224]),
        (4000, [225]),
        (5000, [65, 519]),
        (5000, [217]),
        (5000, [218, 469, 470, 472]),
        (10000, [62, 512, 516]),
        (10000, [344, 346]),
        (10000, [426, 429]),
        (10000, [427, 434]),
        (10000, [461, 463]),
        (10000, [495, 497]),
        (30000, [63]),
        (60000, [521, 524]),
        (60000, [618]),
        (60000, [619]),
        (60000, [621]),
        (120000, [565, 567]),
        (120000, [620]),
    ];

    private static readonly Dictionary<short, (short Group, TimeSpan Delay)> Delays = Groups
        .SelectMany(x => x.Skills.Select(skill => (skill, x.Skills[0], x.Milliseconds)))
        .ToDictionary(x => x.skill, x => (x.Item2, TimeSpan.FromMilliseconds(x.Milliseconds)));

    /// <summary>Gets the group of a skill and the time between two uses.</summary>
    /// <param name="skillNumber">The number of the skill.</param>
    /// <returns>The number which stands for the group, and the time; <c>null</c> if the skill can always be used.</returns>
    public static (short Group, TimeSpan Delay)? Get(short skillNumber) => Delays.TryGetValue(skillNumber, out var delay) ? delay : null;

    /// <summary>Determines whether enough time passed.</summary>
    /// <param name="elapsed">The time since the last use.</param>
    /// <param name="delay">The time between two uses.</param>
    /// <returns><c>true</c>, if the skill can be used again.</returns>
    public static bool IsOver(TimeSpan elapsed, TimeSpan delay) => elapsed >= delay * Tolerance;
}
