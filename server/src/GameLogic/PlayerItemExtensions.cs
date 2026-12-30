// <copyright file="PlayerItemExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.AttributeSystem;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Persistence;

/// <summary>
/// Extensions for the items of a <see cref="Player"/>.
/// </summary>
public static class PlayerItemExtensions
{
    /// <summary>
    /// Determines whether the player complies with the requirements of the specified item.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="item">The item.</param>
    /// <returns><c>True</c>, if the player complies with the requirements of the specified item; Otherwise, <c>false</c>.</returns>
    public static bool CompliesRequirements(this Player player, Item item)
    {
        item.ThrowNotInitializedProperty(item.Definition is null, nameof(item.Definition));

        return UnmetRequirements(player.Attributes!, item, player.GameContext.Configuration).Count == 0
               && item.Definition.QualifiedCharacters is { } qualifiedCharacters
               && player.SelectedCharacter?.CharacterClass is { } characterClass
               && qualifiedCharacters.Contains(characterClass);
    }

    /// <summary>
    /// Gets the requirements of the item (see <see cref="ItemExtensions.GetRequirements"/>) which the attributes don't
    /// meet. <see cref="CompliesRequirements(Player, Item)"/> checks the same, for a player in the game; this one also
    /// serves where there's no player yet, e.g. a character which is about to be created.
    /// </summary>
    /// <param name="attributes">The attributes of the character.</param>
    /// <param name="item">The item.</param>
    /// <param name="gameConfiguration">The game configuration.</param>
    /// <returns>The unmet requirements, each with the required value; empty when all are met.</returns>
    public static IReadOnlyList<(AttributeDefinition Attr, int Value)> UnmetRequirements(IAttributeSystem attributes, Item item, GameConfiguration gameConfiguration)
    {
        item.ThrowNotInitializedProperty(item.Definition is null, nameof(item.Definition));

        List<(AttributeDefinition Attr, int Value)>? unmet = null;
        foreach (var requirement in item.GetRequirements(gameConfiguration))
        {
            if (attributes[requirement.Attr] < requirement.Value)
            {
                (unmet ??= new()).Add(requirement);
            }
        }

        return unmet ?? (IReadOnlyList<(AttributeDefinition Attr, int Value)>)Array.Empty<(AttributeDefinition Attr, int Value)>();
    }

    /// <summary>
    /// Destroys an item of the <see cref="Player.Inventory"/>.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="item">The item.</param>
    public static async ValueTask DestroyInventoryItemAsync(this Player player, Item item)
    {
        await player.Inventory!.RemoveItemAsync(item).ConfigureAwait(false);
        await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
        await player.InvokeViewPlugInAsync<IItemRemovedPlugIn>(p => p.RemoveItemAsync(item.ItemSlot)).ConfigureAwait(false);
        player.GameContext.PlugInManager.GetPlugInPoint<IItemDestroyedPlugIn>()?.ItemDestroyed(item);
    }

    /// <summary>
    /// Releases an item, which is in none of the player's storages anymore, from the persistence context of the
    /// player, so that it can be dropped on the ground.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="item">The item, which must have been removed from the storages of the player before.</param>
    /// <returns>The item which should be dropped, and whether it exists on the database.</returns>
    /// <remarks>
    /// The player who picks the item up tracks it in its own context. If the context of the dropping player still
    /// tracked it, one of them would update or delete a row which the other one changed or deleted, and every later
    /// save of it would fail. An item which was never saved is dropped as a copy, a <see cref="TemporaryItem"/>,
    /// which the context of the player who picks it up inserts. Otherwise, that context would update a row which
    /// doesn't exist.
    /// This doesn't save the dropping player: it's also called when another player causes the drop (e.g. a kill),
    /// whose flow must not wait for the persistence lock of the dropping player. Until the item is picked up or
    /// expires, a row which was saved before still belongs to the inventory of the dropping player. As it's the same
    /// row, the item is never doubled on the database.
    /// </remarks>
    public static (Item Item, bool WasPersisted) ReleaseItemForDrop(this Player player, Item item)
    {
        if (player.PersistenceContext.Detach(item))
        {
            return (item, true);
        }

        var temporaryItem = new TemporaryItem();
        temporaryItem.AssignValues(item);
        return (temporaryItem, false);
    }

    /// <summary>
    /// Logs the items of the vault of the account which have no item definition.
    /// </summary>
    /// <param name="player">The player.</param>
    internal static void LogInvalidVaultItems(this Player player)
    {
        var invalidItems = player.Account?.Vault?.Items.Where(i => i.Definition is null);
        if (invalidItems is null)
        {
            return;
        }

        foreach (var item in invalidItems)
        {
            player.Logger.LogWarning("Account {name} has item without definition in vault, Slot: {slot}, ID: {id}", player.Account?.LoginName, item.ItemSlot, item.GetId());
        }
    }

    /// <summary>
    /// Logs the items of the inventory of the selected character which have no item definition.
    /// </summary>
    /// <param name="player">The player.</param>
    internal static void LogInvalidInventoryItems(this Player player)
    {
        var invalidItems = player.SelectedCharacter?.Inventory?.Items.Where(i => i.Definition is null);
        if (invalidItems is null)
        {
            return;
        }

        foreach (var item in invalidItems)
        {
            player.Logger.LogWarning("Character {name} has item without definition in inventory, Slot: {slot}, ID: {id}", player.SelectedCharacter?.Name, item.ItemSlot, item.GetId());
        }
    }
}
