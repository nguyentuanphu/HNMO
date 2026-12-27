// <copyright file="ItemBoxDroppedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Items;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Character;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Pathfinding;

/// <summary>Opens a box which a player throws on the ground.</summary>
/// <remarks>
/// Unconfirmed: the level of the character counts for each group; only whoever opened it may take the content; the effect is shown to
/// everybody nearby; of several boxes in one slot only one is opened, and then the client is told that nothing was dropped.
/// </remarks>
[Guid("3D15D55D-EEFE-4B5F-89B1-6934AB3F0BEE")]
[PlugIn]
[Display(Name = nameof(PlugInResources.ItemBoxDroppedPlugIn_Name), Description = nameof(PlugInResources.ItemBoxDroppedPlugIn_Description), ResourceType = typeof(PlugInResources))]
public sealed class ItemBoxDroppedPlugIn : IItemDropPlugIn
{
    private readonly DropGeneratorSource _generators = new();

    /// <inheritdoc />
    public async ValueTask HandleItemDropAsync(Player player, Item sourceItem, Point target, IItemDropPlugIn.ItemDropArguments cancelArgs)
    {
        var groups = sourceItem.Definition?.DropItems.Where(x => x.SourceItemLevel == sourceItem.Level).ToList() ?? [];
        if (cancelArgs.Cancel || groups.Count == 0 || player.CurrentMap is not { } map)
        {
            return;
        }

        cancelArgs.Cancel = true;
        var level = player.Attributes?[Stats.Level] ?? 0;
        var possible = groups.Where(x => x.RequiredCharacterLevel <= level).ToList();
        if (possible.Count == 0)
        {
            player.ShowMessage(() => string.Format(PlayerMessage.Culture, PlayerMessage.ItemBoxRequiresLevel, groups.Min(x => x.RequiredCharacterLevel)));
            return;
        }

        var isOneOfMany = sourceItem.IsStackable() && sourceItem.Durability > 1;
        var place = player.Position;
        var effect = ItemDropEffect.Undefined;
        if (!await player.TryGiveAwayAsync(sourceItem, isOneOfMany ? 1 : null, OpenAsync).ConfigureAwait(false))
        {
            return;
        }

        cancelArgs.Success = !isOneOfMany;
        if (isOneOfMany)
        {
            player.Show<IItemDurabilityChangedPlugIn>(x => x.ItemDurabilityChangedAsync(sourceItem, true));
        }

        if (effect != ItemDropEffect.Undefined)
        {
            await player.ForEachWorldObserverAsync<IShowItemDropEffectPlugIn>(x => x.ShowEffectAsync(effect, place), true).ConfigureAwait(false);
        }

        async ValueTask<bool> OpenAsync()
        {
            (var isDropped, effect) = await this.TryOpenAsync(player, map, place, possible).ConfigureAwait(false);
            return isDropped;
        }
    }

    /// <summary>Puts the content on the ground.</summary>
    /// <returns><c>false</c> if there is content, but no place for any of it; and the effect.</returns>
    private async ValueTask<(bool IsDropped, ItemDropEffect Effect)> TryOpenAsync(Player player, GameMap map, Point place, IEnumerable<ItemDropItemGroup> groups)
    {
        var context = player.GameContext;
        var catalog = context.DropCatalog;
        var content = this._generators.Get(catalog).GenerateItemDrop(groups.Select(catalog.GetGroup));
        var drops = content.Items.Select(MapDrop (x) =>
        {
            var created = catalog.CreateItem(x);
            FixedItemOptionsPlugIn.ApplyIfEnabled(context, map, isBoxOrEvent: true, created);
            return new DroppedItem(created, place, map, context.Configuration.ItemDropDuration, [player], context.Clock);
        }).ToList();
        if (content.Money > 0)
        {
            drops.Insert(0, new DroppedMoney(content.Money, place, map, context.Configuration.MoneyDropDuration, [player], context.Clock));
        }

        var isDropped = drops.Count == 0;
        foreach (var drop in drops)
        {
            isDropped |= await map.TryAddDropAsync(drop).ConfigureAwait(false);
        }

        return (isDropped, content.DropEffect ?? ItemDropEffect.Undefined);
    }
}
