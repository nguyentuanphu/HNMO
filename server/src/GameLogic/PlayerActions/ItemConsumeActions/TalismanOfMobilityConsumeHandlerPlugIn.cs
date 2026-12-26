// <copyright file="TalismanOfMobilityConsumeHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.ItemConsumeActions;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HNMO.PlugIns;

/// <summary>
/// Consume handler for the Talisman of Mobility. The first use saves the place, the second one returns to it.
/// </summary>
/// <remarks>
/// The place is forgotten when the player leaves the game. A talisman which was used once then saves a new place
/// without wearing out, so that the player doesn't lose the return.
/// </remarks>
[Guid("0C6E4C1B-3F7E-4C52-9C0E-7B8E1D4A2F93")]
[PlugIn]
[Display(Name = nameof(PlugInResources.TalismanOfMobilityConsumeHandlerPlugIn_Name), Description = nameof(PlugInResources.TalismanOfMobilityConsumeHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class TalismanOfMobilityConsumeHandlerPlugIn : BaseConsumeHandlerPlugIn
{
    private const double UnusedDurability = 2;

    private readonly ConditionalWeakTable<HNMO.DataModel.Entities.Character, TalismanPlace> _savedPlaces = new();

    /// <inheritdoc />
    public override ItemIdentifier Key => ItemConstants.TalismanOfMobility;

    /// <inheritdoc />
    public override async ValueTask<bool> ConsumeItemAsync(Player player, Item item, Item? targetItem, FruitUsage fruitUsage)
    {
        if (!this.CheckPreconditions(player, item) || player.SelectedCharacter is not { } character)
        {
            return false;
        }

        if (TalismanPlace.OfPlayer(player) is not { } currentPlace)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.TalismanNotUsableHere)).ConfigureAwait(false);
            return false;
        }

        this._savedPlaces.TryGetValue(character, out var savedPlace);
        if (savedPlace is not null && item.Durability >= UnusedDurability
            && player.Inventory?.Items.Any(other => other != item && other.Durability is > 0 and < UnusedDurability && other.Definition is { Group: 13, Number: 70 }) == true)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.TalismanAlreadyInUse)).ConfigureAwait(false);
            return false;
        }

        if (savedPlace is null || item.Durability >= UnusedDurability)
        {
            this._savedPlaces.AddOrUpdate(character, currentPlace);
            item.Durability = 1;
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.TalismanPlaceSaved)).ConfigureAwait(false);
            return true;
        }

        if (savedPlace.GetRefusal(player) is { } refusal)
        {
            await player.ShowBlueMessageAsync(refusal).ConfigureAwait(false);
            return false;
        }

        await this.ConsumeSourceItemAsync(player, item).ConfigureAwait(false);
        this._savedPlaces.Remove(character);
        await savedPlace.ReturnAsync(player, TalismanPlace.ForgetSavedPlace).ConfigureAwait(false);
        return true;
    }
}
