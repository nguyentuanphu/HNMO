// <copyright file="BotTestLevelStep.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots.TestRuns;

/// <summary>
/// A level on the way of a <see cref="BotTestParts.LevelRun"/>, and how long the bots of a class needed to it.
/// </summary>
/// <param name="Level">The level.</param>
/// <param name="Reached">How many bots have reached it.</param>
/// <param name="Time">How long they played for it from the start on, on average and as players' time: at speed x10 a minute counts ten.</param>
public sealed record BotTestLevelStep(int Level, int Reached, TimeSpan Time);
