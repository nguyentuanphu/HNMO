// <copyright file="LetterReceivedEvent.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>A letter was received.</summary>
/// <param name="ServerId">The identifier of the game server.</param>
/// <param name="TimestampUtc">The time.</param>
/// <param name="ReceiverCharacterId">The identifier of the receiver.</param>
/// <param name="ReceiverName">The name of the receiver.</param>
/// <param name="SenderName">The name of the sender.</param>
/// <param name="Subject">The subject.</param>
public sealed record LetterReceivedEvent(byte ServerId, DateTime TimestampUtc, Guid ReceiverCharacterId, string ReceiverName, string SenderName, string Subject) : GameEvent(ServerId, TimestampUtc);
