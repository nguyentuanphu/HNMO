// <copyright file="PublicItemTrailEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.ActivityLog;

/// <summary>Sanitized public-facing item trail entry (never exposes account login names).</summary>
/// <param name="TimestampUtc">The event timestamp in UTC.</param>
/// <param name="Kind">The event kind.</param>
/// <param name="Character">The primary character name (masked when enabled).</param>
/// <param name="PartnerCharacter">The partner character name (masked when enabled).</param>
/// <param name="ItemSummary">The concise item summary.</param>
/// <param name="OriginSerials">The permanent item origin serials.</param>
/// <param name="MapNumber">The map number.</param>
/// <param name="CombatMode">The combat mode, if any.</param>
public sealed record PublicItemTrailEntry(
    DateTime TimestampUtc,
    ActivityEventKind Kind,
    string Character,
    string? PartnerCharacter,
    string ItemSummary,
    IReadOnlyList<Guid> OriginSerials,
    short? MapNumber,
    string? CombatMode);
