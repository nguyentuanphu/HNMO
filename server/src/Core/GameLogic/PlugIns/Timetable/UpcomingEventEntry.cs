// <copyright file="UpcomingEventEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Timetable;

/// <summary>A single upcoming or currently active scheduled event entry in server UTC time.</summary>
/// <param name="Key">Stable event key (for example <c>BloodCastle</c> or plug-in type name).</param>
/// <param name="Kind">Event kind (<c>minigame</c>, <c>invasion</c>, <c>siege</c>, <c>crywolf</c>, <c>bonus</c>, or <c>scheduled</c>).</param>
/// <param name="DisplayName">Localized display name of the event.</param>
/// <param name="NextStartUtc">Next scheduled start time in UTC (<c>utcNow</c> when currently active).</param>
/// <param name="SecondsUntilStart">Whole seconds until <paramref name="NextStartUtc"/> (<c>0</c> when currently active).</param>
/// <param name="IsActive">Whether the event is currently active/running.</param>
/// <param name="SourceType">The CLR type name of the owning schedule plug-in.</param>
public sealed record UpcomingEventEntry(
    string Key,
    string Kind,
    string DisplayName,
    DateTime NextStartUtc,
    long SecondsUntilStart,
    bool IsActive,
    string SourceType);
