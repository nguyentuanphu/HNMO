// <copyright file="LiveEventSnapshot.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

using System.Text.Json.Serialization;

/// <summary>Read-only snapshot of one running Blood Castle or Devil Square instance.</summary>
/// <param name="Type">The event type (<c>BloodCastle</c> or <c>DevilSquare</c>).</param>
/// <param name="GameLevel">The event tier level.</param>
/// <param name="State">The current mini-game state.</param>
/// <param name="MapNumber">The map number.</param>
/// <param name="MapName">The map name.</param>
/// <param name="RemainingSeconds">Remaining seconds rounded up, or <c>null</c> when zero.</param>
/// <param name="Players">Visible participant dots (invisible players and hidden GMs omitted).</param>
/// <param name="Monsters">Alive monster dots (capped at 200).</param>
public sealed record LiveEventSnapshot(
    string Type,
    int GameLevel,
    string State,
    short MapNumber,
    string MapName,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? RemainingSeconds,
    IReadOnlyList<LiveEventParticipantDot> Players,
    IReadOnlyList<LiveEventMonsterDot> Monsters);
