// <copyright file="ArenaScheduleEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Arena;

/// <summary>An Arena battle schedule entry published to home realms.</summary>
/// <param name="Kind">The battle kind (<c>"royale"</c> or <c>"guildwar"</c>).</param>
/// <param name="StartUtc">The scheduled UTC start time.</param>
/// <param name="DurationMinutes">The battle duration in minutes.</param>
public sealed record ArenaScheduleEntry(string Kind, DateTime StartUtc, int DurationMinutes = 15);
