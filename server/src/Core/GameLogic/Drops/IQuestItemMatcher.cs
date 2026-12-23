// <copyright file="IQuestItemMatcher.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Configuration.Quests;
using HNMO.DataModel.Entities;

/// <summary>Knows which items a quest needs.</summary>
public interface IQuestItemMatcher
{
    /// <summary>Checks an item.</summary>
    /// <param name="requirement">What the quest needs.</param>
    /// <param name="item">The item.</param>
    /// <returns><c>true</c> if the quest needs this kind of item.</returns>
    bool IsMatch(QuestItemRequirement requirement, Item item);
}
