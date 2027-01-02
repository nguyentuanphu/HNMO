// <copyright file="ArcaBattleResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

/// <summary>Final result snapshot emitted when an Arca Battle ends.</summary>
/// <param name="WinnerGuild">The winning guild name, or <c>null</c> if none.</param>
/// <param name="WinnerScore">The winning guild's final score.</param>
/// <param name="RegisteredGuilds">Number of guilds that entered the battle.</param>
/// <param name="RegisteredMembers">Number of members registered across all guilds.</param>
/// <param name="Standings">All guilds ordered by descending score, then ordinal-ignore-case name.</param>
public sealed record ArcaBattleResult(
    string? WinnerGuild,
    int WinnerScore,
    int RegisteredGuilds,
    int RegisteredMembers,
    IReadOnlyList<KeyValuePair<string, int>> Standings);
