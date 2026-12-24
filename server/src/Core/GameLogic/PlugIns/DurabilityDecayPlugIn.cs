// <copyright file="DurabilityDecayPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bridge;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Inventory;

/// <summary>Wears off rings, pendants and wings by the time for which they are worn.</summary>
[Guid("D8F4A1C7-3B9E-4D2F-A6C5-1E7B8F3A9C2D")]
[PlugIn]
[Display(Name = nameof(PlugInResources.DurabilityDecayPlugIn_Name), Description = nameof(PlugInResources.DurabilityDecayPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class DurabilityDecayPlugIn : PlayerTaskPlugInBase
{
    private const double DefaultHits = 564;
    private const double TransformationRingWear = 11.28;
    private const int PeriodSeconds = 10;

    /// <inheritdoc />
    protected override async ValueTask UpdateAsync(Player player)
    {
        if (player.PlayerState.CurrentState != PlayerState.EnteredWorld || player.Inventory is not { } inventory || player.Attributes is not { } attributes)
        {
            return;
        }

        var configured = player.GameContext.Configuration.HitsPerOneItemDurability;
        var hits = configured > 0 ? configured : DefaultHits;
        foreach (var item in inventory.EquippedItems.ToList())
        {
            if (item.Definition is not { } definition || IsWarriorsRing(item))
            {
                continue;
            }

            if (definition.IsTransformationRing())
            {
                player.WearOff(item, TransformationRingWear / hits);
                if (item.Durability <= 0)
                {
                    await DestroyAsync(player, item).ConfigureAwait(false);
                }
            }
            else if (definition.IsWing() || (definition.IsJewelry() && !player.IsInSafezone))
            {
                var periods = Math.Floor((hits + Math.Max(0, attributes[Stats.JewelryAndWingsDurationIncrease])) / GetWear(item)) + 1;
                player.WearOff(item, 1 / (PeriodSeconds * periods));
            }
        }
    }

    /// <summary>Checks for a gift for a level, which is worn as long as somebody likes.</summary>
    private static bool IsWarriorsRing(Item item) => item is { Definition: { Group: 13, Number: 20 }, Level: > 0 };

    private static int GetWear(Item item) => item.Definition switch
    {
        { Group: 13, Number: 20 } => 70,
        { Group: 13, Number: 38 } => 63,
        _ => 1,
    };

    /// <remarks>It doesn't wait for an open window. If that is cancelled, the ring doesn't come back.</remarks>
    private static ValueTask DestroyAsync(Player player, Item item) => player.RunPersistenceExclusiveAsync(async () =>
    {
        var slot = item.ItemSlot;
        if (player.Inventory is { } inventory && await inventory.RemoveItemAsync(item).ConfigureAwait(false))
        {
            player.BackupInventory?.Forget(item);
            await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
            player.Show<IItemRemovedPlugIn>(x => x.RemoveItemAsync(slot));
            if (player.GameContext.PlugInManager.GetPlugInPoint<IItemDestroyedPlugIn>() is { } destroyed)
            {
                await player.RunLoggedAsync(() => destroyed.ItemDestroyedAsync(player, item)).ConfigureAwait(false);
            }
        }
    });
}
