// <copyright file="GameEvent.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System.Text.Json.Serialization;

/// <summary>Something that happened in the game.</summary>
/// <param name="ServerId">The identifier of the game server.</param>
/// <param name="TimestampUtc">The time.</param>
/// <remarks>As JSON, each event keeps the name of its type, so that it can be read again. These names are part of the contract.</remarks>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "$type")]
[JsonDerivedType(typeof(MiniGameEntranceOpenedEvent), nameof(MiniGameEntranceOpenedEvent))]
[JsonDerivedType(typeof(MiniGameStartedEvent), nameof(MiniGameStartedEvent))]
[JsonDerivedType(typeof(MiniGameEndedEvent), nameof(MiniGameEndedEvent))]
[JsonDerivedType(typeof(InvasionStartedEvent), nameof(InvasionStartedEvent))]
[JsonDerivedType(typeof(InvasionEndedEvent), nameof(InvasionEndedEvent))]
[JsonDerivedType(typeof(CastleSiegeStateChangedEvent), nameof(CastleSiegeStateChangedEvent))]
[JsonDerivedType(typeof(MonsterItemDroppedEvent), nameof(MonsterItemDroppedEvent))]
[JsonDerivedType(typeof(GlobalNoticeEvent), nameof(GlobalNoticeEvent))]
[JsonDerivedType(typeof(BossKilledEvent), nameof(BossKilledEvent))]
[JsonDerivedType(typeof(CharacterLevelMilestoneEvent), nameof(CharacterLevelMilestoneEvent))]
[JsonDerivedType(typeof(PlayerEnteredGameEvent), nameof(PlayerEnteredGameEvent))]
[JsonDerivedType(typeof(ChatMessageEvent), nameof(ChatMessageEvent))]
[JsonDerivedType(typeof(LetterReceivedEvent), nameof(LetterReceivedEvent))]
[JsonDerivedType(typeof(AccountLoginBlockedEvent), nameof(AccountLoginBlockedEvent))]
[JsonDerivedType(typeof(AccountUnlinkedEvent), nameof(AccountUnlinkedEvent))]
[JsonDerivedType(typeof(WorldBossAnnouncedEvent), nameof(WorldBossAnnouncedEvent))]
[JsonDerivedType(typeof(CommunityHighlightEvent), nameof(CommunityHighlightEvent))]
public abstract record GameEvent(byte ServerId, DateTime TimestampUtc);
