// <copyright file="GlobalNoticeEvent.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>A message was sent to all players.</summary>
/// <param name="ServerId">The identifier of the game server.</param>
/// <param name="TimestampUtc">The time.</param>
/// <param name="Message">The message.</param>
/// <param name="MessageType">The way in which it was shown.</param>
public sealed record GlobalNoticeEvent(byte ServerId, DateTime TimestampUtc, string Message, MessageType MessageType) : GameEvent(ServerId, TimestampUtc);
