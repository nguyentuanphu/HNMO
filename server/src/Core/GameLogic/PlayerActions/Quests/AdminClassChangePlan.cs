// <copyright file="AdminClassChangePlan.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Quests;

/// <summary>Result plan for preserving and advancing class quests during an offline administrator character edit.</summary>
/// <param name="Applied">True when the rule applied (offline, non-Classic, master levels exist).</param>
/// <param name="PreservedCompletedQuests">All completed quests retained without rollback (always includes prior higher quests).</param>
/// <param name="NewlyCompletedQuests">Skipped earlier class quests newly marked completed together with the edit.</param>
/// <param name="OwedLevelUpPoints">Total owed level-up points to grant together with the edit.</param>
/// <param name="SkillsToGrant">Distinct class skill numbers to grant together with the edit.</param>
public sealed record AdminClassChangePlan(
    bool Applied,
    IReadOnlySet<int> PreservedCompletedQuests,
    IReadOnlyList<int> NewlyCompletedQuests,
    int OwedLevelUpPoints,
    IReadOnlyList<short> SkillsToGrant);
