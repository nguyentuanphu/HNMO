// <copyright file="CashShopPricesShownHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.CashShop;

using System.Runtime.InteropServices;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.CashShop;
using HNMO.Network.Packets.ClientToServer;
using HNMO.PlugIns;

/// <summary>
/// Packet handler for the confirmation that the client shows the prices of the server (0xD2, 0x16 identifier).
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.CashShopPricesShownHandlerPlugIn_Name), Description = nameof(PlugInResources.CashShopPricesShownHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("6B0D8C52-3E97-4F1A-9C64-D21B7F5A80E3")]
[BelongsToGroup(CashShopGroupHandlerPlugIn.GroupKey)]
internal class CashShopPricesShownHandlerPlugIn : ISubPacketHandlerPlugIn
{
    private readonly CashShopActions _cashShopActions = new();

    /// <inheritdoc/>
    public bool IsEncryptionExpected => false;

    /// <inheritdoc/>
    public byte Key => CashShopPricesShownExtended.SubCode;

    /// <inheritdoc/>
    public ValueTask HandlePacketAsync(Player player, Memory<byte> packet)
    {
        if (packet.Length >= CashShopPricesShownExtended.Length)
        {
            CashShopPricesShownExtended message = packet;
            this._cashShopActions.ConfirmPrices(player, message.ListNumber);
        }

        return ValueTask.CompletedTask;
    }
}
