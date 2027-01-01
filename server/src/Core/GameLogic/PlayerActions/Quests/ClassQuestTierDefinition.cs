// <copyright file="ClassQuestTierDefinition.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Quests;

/// <summary>Metadata for one class-evolution quest step used when an administrator changes an offline character's class.</summary>
/// <param name="QuestNumber">Unique quest number representing this class-quest tier.</param>
/// <param name="TargetClassTier">Class tier reached once completed (e.g. 2 or 3).</param>
/// <param name="MinimumLevel">Minimum character level required to auto-complete skipped quests.</param>
/// <param name="OwedLevelUpPoints">Level-up points owed when this quest is completed.</param>
/// <param name="GrantedSkillNumbers">Class skill numbers granted when this quest is completed.</param>
public sealed record ClassQuestTierDefinition(
    int QuestNumber,
    int TargetClassTier,
    int MinimumLevel,
    int OwedLevelUpPoints,
    IReadOnlyList<short> GrantedSkillNumbers);
