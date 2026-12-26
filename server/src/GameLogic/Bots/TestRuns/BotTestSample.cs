// <copyright file="BotTestSample.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots.TestRuns;

/// <summary>
/// How far a bot of a test run got.
/// </summary>
/// <param name="After">How long after the start of the run.</param>
/// <param name="Level">The level.</param>
/// <param name="Resets">The resets.</param>
/// <param name="Experience">The experience it gained since the start. Resets start it again from zero in the game, not here.</param>
/// <param name="Monsters">The monsters it killed since the start.</param>
/// <param name="Zen">The zen it has.</param>
/// <param name="Items">The items in its bag, without what it wears.</param>
/// <param name="NewItems">The items it got since the start and wears or carries.</param>
/// <param name="Deaths">How often it died since the start.</param>
/// <param name="Map">The map it is on.</param>
/// <param name="X">Where it is on the map.</param>
/// <param name="Y">Where it is on the map, the other direction.</param>
/// <param name="Activity">What it does.</param>
public sealed record BotTestSample(TimeSpan After, int Level, int Resets, long Experience, int Monsters, long Zen, int Items, int NewItems, int Deaths, string Map, byte X, byte Y, BotTestActivity Activity)
{
    /// <summary>Gets the number of the map it is on.</summary>
    public short MapNumber { get; init; }
}
