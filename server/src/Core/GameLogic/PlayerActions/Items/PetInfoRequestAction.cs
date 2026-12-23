// <copyright file="PetInfoRequestAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Items;

using HNMO.DataModel;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Views.Pet;

/// <summary>Shows how far a pet is which the player sees somewhere.</summary>
public class PetInfoRequestAction
{
    /// <summary>Shows the level, the experience and the health of a pet. If there is no pet, nothing happens.</summary>
    /// <param name="player">The player.</param>
    /// <param name="slot">The slot of the pet.</param>
    /// <param name="petStorageLocation">Where the pet is.</param>
    /// <returns>The task.</returns>
    public ValueTask RequestPetInfoAsync(Player player, byte slot, PetStorageLocation petStorageLocation)
        => Find(player, slot, petStorageLocation) is { } pet && pet.IsTrainablePet()
            ? player.InvokeViewPlugInAsync<IPetInfoViewPlugIn>(x => x.ShowPetInfoAsync(pet, slot, petStorageLocation))
            : default;

    private static Item? Find(Player player, byte slot, PetStorageLocation location) => location switch
    {
        PetStorageLocation.Inventory or PetStorageLocation.InventoryPetSlot => player.Inventory?.GetItem(slot),
        PetStorageLocation.Vault => player.GetStorage(Storages.Vault)?.GetItem(slot),
        PetStorageLocation.TradeOwn => player.GetStorage(Storages.Trade)?.GetItem(slot),
        PetStorageLocation.TradeOther => (player.TradingPartner as Player)?.GetStorage(Storages.Trade)?.GetItem(slot),
        PetStorageLocation.Crafting => player.GetStorage(Storages.ChaosMachine)?.GetItem(slot),

        // Unconfirmed: it's the store which the player looked at last, or the own one.
        PetStorageLocation.PersonalShop => player.GetOfferedItem(slot),
        PetStorageLocation.NpcShop => player.OpenedNpc?.Definition.MerchantStore?.Items.FirstOrDefault(x => x.ItemSlot == slot),
        _ => null,
    };
}
