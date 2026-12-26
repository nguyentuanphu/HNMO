// <copyright file="BotTestPartReport.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots.TestRuns;

/// <summary>
/// How one part of the game went in a test run.
/// </summary>
/// <param name="Part">The part.</param>
/// <param name="Worked">How often it worked.</param>
/// <param name="Bots">How many different bots it worked for.</param>
/// <param name="Faults">How often it didn't work.</param>
/// <param name="LastFault">What the last fault was.</param>
public sealed record BotTestPartReport(BotTestParts Part, int Worked, int Bots, int Faults, string? LastFault);
