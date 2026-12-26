// <copyright file="BotTestLevelReport.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots.TestRuns;

/// <summary>
/// How fast the bots of one class levelled up in a <see cref="BotTestParts.LevelRun"/>.
/// </summary>
/// <param name="ClassName">The class.</param>
/// <param name="Bots">How many bots of it play.</param>
/// <param name="Steps">The levels on the way, the goal last.</param>
/// <param name="HighestLevel">The highest level which one of them has now.</param>
/// <param name="Kills">The monsters they killed.</param>
/// <param name="Deaths">How often they died.</param>
public sealed record BotTestLevelReport(string ClassName, int Bots, IReadOnlyList<BotTestLevelStep> Steps, int HighestLevel, int Kills, int Deaths);
