// <copyright file="AdminClassChangeQuestHelper.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Quests;

using HNMO.GameLogic.Seasons;

/// <summary>
/// Preserves already-completed class quests during offline administrator character edits outside Classic
/// where master levels exist, and auto-completes skipped prior class quests (granting owed points and skills)
/// when promoting a character past earlier tiers at or above their required levels.
/// </summary>
public static class AdminClassChangeQuestHelper
{
    /// <summary>Computes the non-regressing quest and reward update plan for an administrator character edit.</summary>
    /// <param name="realm">Target realm kind.</param>
    /// <param name="isOffline">Whether the character is offline.</param>
    /// <param name="hasMasterLevels">Whether master levels exist for this realm/world.</param>
    /// <param name="characterLevel">Character's current level.</param>
    /// <param name="newClassTier">Target class tier being saved (e.g. 1, 2, or 3).</param>
    /// <param name="existingCompletedQuests">Quest numbers already marked completed on the character.</param>
    /// <param name="classQuestChain">Ordered class quest definitions for this class line.</param>
    /// <returns>The <see cref="AdminClassChangePlan"/>.</returns>
    public static AdminClassChangePlan PlanClassEdit(
        RealmKind realm,
        bool isOffline,
        bool hasMasterLevels,
        int characterLevel,
        int newClassTier,
        IEnumerable<int> existingCompletedQuests,
        IEnumerable<ClassQuestTierDefinition> classQuestChain)
    {
        ArgumentNullException.ThrowIfNull(existingCompletedQuests);
        ArgumentNullException.ThrowIfNull(classQuestChain);

        var preserved = existingCompletedQuests.ToHashSet();
        if (!isOffline || realm == RealmKind.Classic || !hasMasterLevels)
        {
            return new AdminClassChangePlan(false, preserved, [], 0, []);
        }

        var newlyCompleted = new List<int>();
        var owedPoints = 0;
        var skills = new List<short>();
        var seenSkills = new HashSet<short>();

        foreach (var step in classQuestChain.OrderBy(q => q.TargetClassTier).ThenBy(q => q.QuestNumber))
        {
            if (step.TargetClassTier > newClassTier)
            {
                // Never roll back higher completed class quests.
                continue;
            }

            if (preserved.Contains(step.QuestNumber))
            {
                continue;
            }

            if (characterLevel >= step.MinimumLevel)
            {
                preserved.Add(step.QuestNumber);
                newlyCompleted.Add(step.QuestNumber);
                owedPoints += Math.Max(0, step.OwedLevelUpPoints);
                foreach (var skill in step.GrantedSkillNumbers)
                {
                    if (seenSkills.Add(skill))
                    {
                        skills.Add(skill);
                    }
                }
            }
        }

        return new AdminClassChangePlan(true, preserved, newlyCompleted, owedPoints, skills);
    }
}
