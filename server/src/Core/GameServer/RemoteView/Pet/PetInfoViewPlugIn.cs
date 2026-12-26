// <copyright file="PetInfoViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Pet;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Views.Pet;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Shows how far a pet is.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.PetInfoViewPlugIn_Name), Description = nameof(PlugInResources.PetInfoViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("9346B880-7B4E-4FEF-A342-419E88392250")]
public class PetInfoViewPlugIn(RemotePlayer player) : IPetInfoViewPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowPetInfoAsync(Item petItem, byte slot, PetStorageLocation petStorageLocation)
    {
        var storage = petStorageLocation switch
        {
            PetStorageLocation.Vault => StorageType.Vault,
            PetStorageLocation.TradeOwn => StorageType.TradeOwn,
            PetStorageLocation.TradeOther => StorageType.TradeOther,
            PetStorageLocation.Crafting => StorageType.Crafting,
            PetStorageLocation.PersonalShop => StorageType.PersonalShop,
            PetStorageLocation.NpcShop => StorageType.NpcShop,
            PetStorageLocation.InventoryPetSlot => StorageType.InventoryPetSlot,
            _ => StorageType.Inventory,
        };
        return player.Connection.SendPetInfoResponseAsync(petItem.GetPetType(), storage, slot, petItem.Level, (uint)petItem.PetExperience, petItem.Durability());
    }
}
