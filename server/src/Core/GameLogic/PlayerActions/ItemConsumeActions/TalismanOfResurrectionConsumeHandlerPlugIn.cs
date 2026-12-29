// <copyright file="TalismanOfResurrectionConsumeHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Uses a Talisman of Resurrection (13:69) to record the player's current map and coordinates as a resurrection anchor.</summary>
[Guid("B2200008-4E12-4F55-9A11-000000000069")]
[PlugIn]
[Display(Name = nameof(PlugInResources.TalismanOfResurrectionConsumeHandlerPlugIn_Name), Description = nameof(PlugInResources.TalismanOfResurrectionConsumeHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class TalismanOfResurrectionConsumeHandlerPlugIn : BaseConsumeHandlerPlugIn
{
    private static readonly ConditionalWeakTable<Player, AnchorPoint> SavedAnchors = [];

    /// <inheritdoc />
    public override ItemIdentifier Key => new(69, 13);

    /// <summary>Gets the recorded resurrection anchor for <paramref name="player"/>, if set.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The map number and coordinates, or <c>null</c> if none saved.</returns>
    public static (short MapNumber, Point Position)? GetSavedAnchor(Player player)
        => SavedAnchors.TryGetValue(player, out var anchor) ? (anchor.MapNumber, anchor.Position) : null;

    /// <summary>Clears the saved resurrection anchor for <paramref name="player"/>.</summary>
    /// <param name="player">The player.</param>
    public static void ClearAnchor(Player player) => SavedAnchors.Remove(player);

    /// <inheritdoc />
    public override async ValueTask<bool> ConsumeItemAsync(Player player, Item item, Item? targetItem, FruitUsage fruitUsage)
    {
        if (!await base.ConsumeItemAsync(player, item, targetItem, fruitUsage).ConfigureAwait(false)
            || player.CurrentMap is not { } map
            || player.CurrentMiniGame is not null)
        {
            return false;
        }

        var pos = player.Position;
        SavedAnchors.AddOrUpdate(player, new AnchorPoint(map.Definition.Number, pos));
        player.ShowMessage(() => player.GetText(
            $"Resurrection point saved ({map.Definition.Name} {pos.X},{pos.Y}).",
            $"Đã lưu điểm hồi sinh ({map.Definition.Name} {pos.X},{pos.Y})."));
        return true;
    }

    private sealed record AnchorPoint(short MapNumber, Point Position);
}
