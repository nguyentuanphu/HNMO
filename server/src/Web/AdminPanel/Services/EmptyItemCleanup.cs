// <copyright file="EmptyItemCleanup.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.Persistence;

/// <summary>
/// Removes items without a definition before an edit page saves. The create button of an item storage
/// adds an empty item which only gets a definition when one is chosen; saved without one, it stayed in the database
/// as an item which the game can't show nor move.
/// </summary>
public static class EmptyItemCleanup
{
    /// <summary>
    /// Removes the items without a definition from the item storages of the model. An item whose saved definition could
    /// just not be loaded stays: it isn't empty.
    /// </summary>
    /// <param name="model">The edited model (account, character, item storage or monster definition).</param>
    /// <param name="context">The persistence context of the page.</param>
    /// <returns>The number of removed items.</returns>
    public static async ValueTask<int> RemoveAsync(object? model, IContext context)
    {
        var removed = 0;
        foreach (var storage in GetStorages(model))
        {
            foreach (var item in storage.Items.Where(i => i.Definition is null && !HasSavedDefinition(i)).ToList())
            {
                storage.Items.Remove(item);
                await context.DeleteAsync(item).ConfigureAwait(false);
                removed++;
            }
        }

        return removed;
    }

    /// <summary>
    /// Determines whether the item refers to a definition in the database. The entities of the database keep this
    /// reference in their own property, also when the definition itself isn't in the loaded configuration.
    /// </summary>
    /// <param name="item">The item without a loaded definition.</param>
    /// <returns><c>true</c>, if the item has a saved definition; otherwise, <c>false</c>.</returns>
    private static bool HasSavedDefinition(Item item)
        => item.GetType().GetProperty("DefinitionId")?.GetValue(item) is Guid id && id != Guid.Empty;

    /// <summary>
    /// Gets the item storages of the model.
    /// </summary>
    /// <param name="model">The model.</param>
    /// <returns>The item storages.</returns>
    public static IEnumerable<ItemStorage> GetStorages(object? model)
    {
        switch (model)
        {
            case Account account:
                if (account.Vault is { } vault)
                {
                    yield return vault;
                }

                foreach (var character in account.Characters)
                {
                    if (character.Inventory is { } inventory)
                    {
                        yield return inventory;
                    }
                }

                break;
            case Character { Inventory: { } characterInventory }:
                yield return characterInventory;
                break;
            case ItemStorage storage:
                yield return storage;
                break;
            case MonsterDefinition { MerchantStore: { } store }:
                yield return store;
                break;
        }
    }
}
