// <copyright file="BotTestLevels.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots.TestRuns;

/// <summary>
/// Sums up how fast the classes level up in a <see cref="BotTestParts.LevelRun"/>.
/// </summary>
public static class BotTestLevels
{
    /// <summary>
    /// Gets the levels which the report shows on the way to the goal.
    /// </summary>
    /// <param name="start">The level at which the bots start.</param>
    /// <param name="target">The goal.</param>
    /// <returns>The levels, the goal last.</returns>
    public static IReadOnlyList<int> GetSteps(int start, int target)
        => [.. new[] { 10, 20, 50 }.Concat(Enumerable.Range(2, Math.Max(0, (target / 50) - 1)).Select(i => i * 50)).Where(level => start < level && level < target), target];

    /// <summary>
    /// Sums up how the classes do.
    /// </summary>
    /// <param name="settings">The settings of the run.</param>
    /// <param name="participants">The bots.</param>
    /// <param name="speed">How much faster than normal they play.</param>
    /// <returns>A line for each class, in the order of the classes.</returns>
    internal static IReadOnlyList<BotTestLevelReport> GetReport(BotTestSettings settings, IReadOnlyList<BotTestParticipant> participants, int speed)
    {
        var steps = GetSteps(settings.Level, settings.TargetLevel);
        return [.. participants.GroupBy(bot => bot.ClassName).Select(bots => new BotTestLevelReport(
            bots.Key,
            bots.Count(),
            [.. steps.Select(level => GetStep(level, [.. bots.Select(bot => bot.GetTimeTo(level)).OfType<TimeSpan>()], speed))],
            bots.Max(bot => bot.Latest?.Level ?? 0),
            bots.Sum(bot => bot.Latest?.Monsters ?? 0),
            bots.Sum(bot => bot.Latest?.Deaths ?? 0)))];
    }

    private static BotTestLevelStep GetStep(int level, IReadOnlyCollection<TimeSpan> times, int speed)
        => new(level, times.Count, times.Count == 0 ? TimeSpan.Zero : TimeSpan.FromSeconds(times.Average(time => time.TotalSeconds) * speed));
}
