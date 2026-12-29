// <copyright file="TalismanOfMobilityConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using System.ComponentModel.DataAnnotations;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.Pathfinding;

/// <summary>Uses a Talisman of Mobility (13:70) to save coordinates on first use and warp back on second use.</summary>
[Guid("B2200009-4E12-4F55-9A11-000000000070")]
[PlugIn]
[Display(Name = nameof(PlugInResources.TalismanOfMobilityConsumeHandlerPlugIn_Name), Description = nameof(PlugInResources.TalismanOfMobilityConsumeHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class TalismanOfMobilityConsumeHandlerPlugIn : BaseConsumeHandlerPlugIn
{
    private static readonly ConditionalWeakTable<Player, AnchorPoint> SavedAnchors = [];

    /// <inheritdoc />
    public override ItemIdentifier Key => new(70, 13);

    /// <summary>Gets the recorded mobility anchor for <paramref name="player"/>, if set.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The map number and coordinates, or <c>null</c> if none saved.</returns>
    public static (short MapNumber, Point Position)? GetSavedAnchor(Player player)
        => SavedAnchors.TryGetValue(player, out var anchor) ? (anchor.MapNumber, anchor.Position) : null;

    /// <inheritdoc />
    public override async ValueTask<bool> ConsumeItemAsync(Player player, Item item, Item? targetItem, FruitUsage fruitUsage)
    {
        if (!await base.ConsumeItemAsync(player, item, targetItem, fruitUsage).ConfigureAwait(false)
            || player.CurrentMap is not { } map
            || player.CurrentMiniGame is not null)
        {
            return false;
        }

        if (!SavedAnchors.TryGetValue(player, out var saved))
        {
            var pos = player.Position;
            SavedAnchors.AddOrUpdate(player, new AnchorPoint(map.Definition.Number, pos));
            player.ShowMessage(() => player.GetText(
                $"Mobility coordinates saved ({map.Definition.Name} {pos.X},{pos.Y}). Use again to return.",
                $"Đã lưu tọa độ dịch chuyển ({map.Definition.Name} {pos.X},{pos.Y}). Dùng lại để quay về."));
            return false; // Keep talisman until the player returns to the saved spot.
        }

        var targetMap = player.GameContext.Configuration.Maps.FirstOrDefault(m => m.Number == saved.MapNumber && m.IsActive);
        if (targetMap is null)
        {
            SavedAnchors.Remove(player);
            return false;
        }

        var gate = new Persistence.BasicModel.ExitGate
        {
            Map = targetMap,
            X1 = saved.Position.X,
            X2 = saved.Position.X,
            Y1 = saved.Position.Y,
            Y2 = saved.Position.Y,
        };
        if (!await player.WarpToAsync(gate).ConfigureAwait(false))
        {
            return false;
        }

        SavedAnchors.Remove(player);
        return true;
    }

    private sealed record AnchorPoint(short MapNumber, Point Position);
}
