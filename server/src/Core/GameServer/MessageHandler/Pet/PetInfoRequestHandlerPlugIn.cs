// <copyright file="PetInfoRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Pet;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Shows the level and the health of a pet.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.PetInfoRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.PetInfoRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("DA535FF5-A23D-4C36-877F-73D1D811F146")]
[MinimumClient(0, 97, ClientLanguage.Invariant)]
public class PetInfoRequestHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly PetInfoRequestAction _action = new();

    /// <inheritdoc />
    public override byte Key => PetInfoRequest.Code;

    /// <inheritdoc />
    protected override int MinimumLength => PetInfoRequest.Length;

    /// <inheritdoc />
    protected override async ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        PetInfoRequest message = packet;
        PetStorageLocation? location = message.Storage switch
        {
            StorageType.Inventory => PetStorageLocation.Inventory,
            StorageType.Vault => PetStorageLocation.Vault,
            StorageType.TradeOwn => PetStorageLocation.TradeOwn,
            StorageType.TradeOther => PetStorageLocation.TradeOther,
            StorageType.Crafting => PetStorageLocation.Crafting,
            StorageType.PersonalShop => PetStorageLocation.PersonalShop,
            StorageType.NpcShop => PetStorageLocation.NpcShop,
            StorageType.InventoryPetSlot => PetStorageLocation.InventoryPetSlot,
            _ => null,
        };
        if (location is { } known)
        {
            await this._action.RequestPetInfoAsync(player, message.ItemSlot, known).ConfigureAwait(false);
        }
    }
}
