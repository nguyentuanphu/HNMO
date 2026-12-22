// <copyright file="CharacterLevelMilestoneEvent.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>A character reached a special level.</summary>
/// <param name="ServerId">The identifier of the game server.</param>
/// <param name="TimestampUtc">The time.</param>
/// <param name="CharacterName">The name of the character.</param>
/// <param name="CharacterClassName">The name of the character class.</param>
/// <param name="Level">The level.</param>
/// <param name="IsMasterLevel">If set to <c>true</c>, it is a master level.</param>
public sealed record CharacterLevelMilestoneEvent(byte ServerId, DateTime TimestampUtc, string CharacterName, string CharacterClassName, int Level, bool IsMasterLevel) : GameEvent(ServerId, TimestampUtc);
