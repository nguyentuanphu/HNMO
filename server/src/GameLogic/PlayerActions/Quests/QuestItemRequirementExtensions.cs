// <copyright file="QuestItemRequirementExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Quests;

using HNMO.DataModel.Configuration.Quests;

/// <summary>
/// Shared matching rules for <see cref="QuestItemRequirement"/> so packet counting,
/// serialized display data, completion verification, inventory consumption, and quest item pickup
/// never diverge.
/// </summary>
public static class QuestItemRequirementExtensions
{
    /// <summary>
    /// Gets the specific item level required by this quest requirement, or <c>null</c> when any level matches.
    /// </summary>
    /// <param name="requirement">The quest item requirement.</param>
    /// <returns>The required item level, if constrained.</returns>
    public static byte? GetRequiredItemLevel(this QuestItemRequirement requirement)
    {
        ArgumentNullException.ThrowIfNull(requirement);
        return requirement.DropItemGroup?.ItemLevel;
    }

    /// <summary>
    /// Determines whether <paramref name="item"/> satisfies <paramref name="requirement"/>.
    /// </summary>
    /// <param name="requirement">The quest item requirement.</param>
    /// <param name="item">The candidate item.</param>
    /// <returns><c>true</c> if the item definition and optional required level match; otherwise, <c>false</c>.</returns>
    public static bool MatchesItem(this QuestItemRequirement requirement, Item item)
    {
        ArgumentNullException.ThrowIfNull(requirement);
        ArgumentNullException.ThrowIfNull(item);

        return item.Definition is not null
               && Equals(item.Definition, requirement.Item)
               && (requirement.GetRequiredItemLevel() is not { } requiredLevel || requiredLevel == item.Level);
    }

    /// <summary>
    /// Returns all items in <paramref name="inventory"/> that match <paramref name="requirement"/>.
    /// Equipped items don't count, because they aren't handed in.
    /// </summary>
    /// <param name="inventory">The player's inventory storage.</param>
    /// <param name="requirement">The quest item requirement.</param>
    /// <returns>The matching inventory items.</returns>
    public static IEnumerable<Item> GetMatchingItems(this IStorage? inventory, QuestItemRequirement requirement)
    {
        ArgumentNullException.ThrowIfNull(requirement);
        return inventory?.Items.Where(item => item.ItemSlot > InventoryConstants.LastEquippableItemSlotIndex && requirement.MatchesItem(item)) ?? [];
    }

    /// <summary>
    /// Gets the items of the inventory which are handed in for the required items of the quest. Each item is handed in
    /// for one requirement only. The requirements of a certain level pick first, so that a requirement of any level
    /// doesn't take the item which they need.
    /// </summary>
    /// <param name="inventory">The player's inventory storage.</param>
    /// <param name="quest">The quest.</param>
    /// <param name="missing">The first requirement which isn't fulfilled, if the result is <c>null</c>.</param>
    /// <returns>The handed in items, or <c>null</c> if the inventory doesn't have all the required items.</returns>
    public static List<Item>? GetHandedInItems(this IStorage? inventory, QuestDefinition quest, out QuestItemRequirement? missing)
    {
        ArgumentNullException.ThrowIfNull(quest);
        missing = null;
        var handedInItems = new List<Item>();
        foreach (var requirement in quest.RequiredItems.OrderBy(requirement => requirement.GetRequiredItemLevel() is null))
        {
            var items = inventory.GetMatchingItems(requirement)
                .Where(item => !handedInItems.Exists(handedIn => ReferenceEquals(handedIn, item)))
                .Take(requirement.MinimumNumber)
                .ToList();
            if (items.Count < requirement.MinimumNumber)
            {
                missing = requirement;
                return null;
            }

            handedInItems.AddRange(items);
        }

        return handedInItems;
    }
}
