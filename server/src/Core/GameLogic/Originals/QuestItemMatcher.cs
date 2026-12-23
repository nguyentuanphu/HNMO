// <copyright file="QuestItemMatcher.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Configuration.Quests;
using HNMO.DataModel.Entities;

/// <summary>
/// Compares the kind of item, and its level if the drop group of the quest has one. It stands in for the original file, which stays.
/// </summary>
public sealed class QuestItemMatcher : IQuestItemMatcher
{
    /// <summary>Gets the instance.</summary>
    public static QuestItemMatcher Instance { get; } = new();

    /// <inheritdoc />
    public bool IsMatch(QuestItemRequirement requirement, Item item)
        => requirement.Item is { } definition && definition == item.Definition && (requirement.DropItemGroup?.ItemLevel ?? item.Level) == item.Level;
}
