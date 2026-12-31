// -----------------------------------------------------------------------
// <copyright file="TownPortalScrollConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using System.Runtime.InteropServices;
using HNMO.PlugIns;

/// <summary>
/// Consume handler for the town portal scroll.
/// It warps the player to the nearest town.
/// </summary>
/// <remarks>
/// We might need a field for the "nearest" town in the <see cref="GameMapDefinition"/>.
/// <see cref="GameMapDefinition.SafezoneMap"/> might not be suitable.
/// </remarks>
[Guid("825C3110-75F1-4157-A189-15B365B4791E")]
[PlugIn]
[Display(Name = nameof(PlugInResources.TownPortalScrollConsumeHandlerPlugIn_Name), Description = nameof(PlugInResources.TownPortalScrollConsumeHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class TownPortalScrollConsumeHandlerPlugIn : BaseConsumeHandlerPlugIn
{
    /// <inheritdoc />
    public override ItemIdentifier Key => ItemConstants.TownPortalScroll;

    /// <inheritdoc />
    public override async ValueTask<bool> ConsumeItemAsync(Player player, Item item, Item? targetItem, FruitUsage fruitUsage)
    {
        if (!this.CheckPreconditions(player, item))
        {
            return false;
        }

        // The town is looked up first: without one, the scroll is kept.
        var targetMapDef = player.CurrentMap is { } currentMap
            ? player.GameContext.Configuration.GetActiveSpawnMap(currentMap.Definition.SafezoneMap, player.SelectedCharacter!.CharacterClass!.HomeMap)
            : null;
        if (targetMapDef is null
            || await player.GameContext.GetMapAsync((ushort)targetMapDef.Number).ConfigureAwait(false) is not { SafeZoneSpawnGate: { } spawnGate })
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.MapIsNotActive)).ConfigureAwait(false);
            return false;
        }

        await this.ConsumeSourceItemAsync(player, item).ConfigureAwait(false);
        await player.WarpToAsync(spawnGate).ConfigureAwait(false);
        return true;
    }
}