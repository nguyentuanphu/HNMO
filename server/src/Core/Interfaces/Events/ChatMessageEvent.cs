// <copyright file="ChatMessageEvent.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>A player wrote a message.</summary>
/// <param name="ServerId">The identifier of the game server.</param>
/// <param name="TimestampUtc">The time.</param>
/// <param name="Channel">The channel.</param>
/// <param name="SenderName">The name of the sender.</param>
/// <param name="Message">The message.</param>
/// <param name="TargetName">The name of the receiver, if it is only one.</param>
public sealed record ChatMessageEvent(byte ServerId, DateTime TimestampUtc, GameChatChannel Channel, string SenderName, string Message, string? TargetName) : GameEvent(ServerId, TimestampUtc);
