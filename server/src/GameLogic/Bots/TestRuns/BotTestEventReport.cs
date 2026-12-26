// <copyright file="BotTestEventReport.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots.TestRuns;

using HNMO.DataModel.Configuration;

/// <summary>
/// How an event of a test run went.
/// </summary>
/// <param name="Type">The event.</param>
/// <param name="GameLevel">Which one of its parts by level; 0 when none fits.</param>
/// <param name="State">How far it is.</param>
/// <param name="Guests">How many bots went in.</param>
/// <param name="Remaining">How many are still inside, or were at its end.</param>
/// <param name="Time">How long it was played.</param>
/// <param name="LongestTime">How long it can take.</param>
/// <param name="Kills">The monsters which the bots killed.</param>
/// <param name="Deaths">How often a bot died.</param>
/// <param name="Experience">The experience which the bots gained, with the reward.</param>
/// <param name="Winner">The bot which won; <c>null</c> when nobody did, or when the event has no winner.</param>
public sealed record BotTestEventReport(MiniGameType Type, int GameLevel, BotTestEventState State, int Guests, int Remaining, TimeSpan Time, TimeSpan LongestTime, int Kills, int Deaths, long Experience, string? Winner);
