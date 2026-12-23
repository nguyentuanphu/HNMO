// <copyright file="ItemBoxDroppedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Items;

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
/// everybody nearby; of several boxes in one slot only one is opened; the identifier of the plug-in.
/// </remarks>
[Guid("72DB64C3-DE39-43DE-8255-85B37A4D4056")]
[PlugIn]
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
            player.ShowMessage(string.Format(PlayerMessage.Culture, PlayerMessage.ItemBoxRequiresLevel, groups.Min(x => x.RequiredCharacterLevel)));
            return;
        }

        var isOneOfMany = sourceItem.IsStackable() && sourceItem.Durability > 1;
        var place = player.Position;
        if (!await player.TryUseUpAsync(sourceItem, isOneOfMany ? 1 : null).ConfigureAwait(false))
        {
            return;
        }

        // The client removes what was thrown away.
        cancelArgs.Success = !isOneOfMany;
        if (isOneOfMany)
        {
            player.Show<IItemDurabilityChangedPlugIn>(x => x.ItemDurabilityChangedAsync(sourceItem, true));
        }

        await this.OpenAsync(player, map, place, possible).ConfigureAwait(false);
    }

    private async ValueTask OpenAsync(Player player, GameMap map, Point place, IEnumerable<ItemDropItemGroup> groups)
    {
        var context = player.GameContext;
        var catalog = context.DropCatalog;
        var content = this._generators.Get(catalog).GenerateItemDrop(groups.Select(catalog.GetGroup));
        if (content.Money > 0)
        {
            await map.AddAsync(new DroppedMoney(content.Money, place, map, context.Configuration.MoneyDropDuration, [player], context.Clock)).ConfigureAwait(false);
        }

        foreach (var item in content.Items)
        {
            await map.AddAsync(new DroppedItem(catalog.CreateItem(item), place, map, context.Configuration.ItemDropDuration, [player], context.Clock)).ConfigureAwait(false);
        }

        if (content.DropEffect is { } effect && effect != ItemDropEffect.Undefined)
        {
            await player.ForEachWorldObserverAsync<IShowItemDropEffectPlugIn>(x => x.ShowEffectAsync(effect, place), true).ConfigureAwait(false);
        }
    }
}
