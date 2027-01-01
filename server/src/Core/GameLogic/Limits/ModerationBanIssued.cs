// <copyright file="ModerationBanIssued.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Limits;

/// <summary>Event raised when an active moderation ban is issued so running servers can close matching sessions.</summary>
/// <param name="Kind">The kind of ban issued.</param>
/// <param name="Block">The moderation record that was issued.</param>
/// <param name="MatchesValue">Returns <c>true</c> if a candidate login name, character name, IP address, or device identifier matches the banned target.</param>
public sealed record ModerationBanIssued(BlockKind Kind, AccountBlock Block, Func<string?, bool> MatchesValue);
