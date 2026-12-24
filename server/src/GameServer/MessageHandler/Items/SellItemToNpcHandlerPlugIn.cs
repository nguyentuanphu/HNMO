// <copyright file="SellItemToNpcHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Items;

using System.Runtime.InteropServices;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Network.Packets.ClientToServer;
using HNMO.PlugIns;

/// <summary>
/// Handler for item sale to npc packets.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.SellItemToNpcHandlerPlugIn_Name), Description = nameof(PlugInResources.SellItemToNpcHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("8bbf8737-8731-4975-baa8-e14f77451b85")]
internal class SellItemToNpcHandlerPlugIn : IPacketHandlerPlugIn
{
    private static readonly HnmoPacketRateLimiter RateLimiter = new(burst: 10, perSecond: 4.0);

    private readonly SellItemToNpcAction _sellAction = new();

    /// <inheritdoc/>
    public bool IsEncryptionExpected => true;

    /// <inheritdoc/>
    public byte Key => SellItemToNpcRequest.Code;

    /// <inheritdoc/>
    public async ValueTask HandlePacketAsync(Player player, Memory<byte> packet)
    {
        if (packet.Length < SellItemToNpcRequest.Length)
        {
            return;
        }

        if (!RateLimiter.TryTake(player))
        {
            await player.InvokeViewPlugInAsync<IItemSoldToNpcPlugIn>(p => p.ItemSoldToNpcAsync(false)).ConfigureAwait(false);
            return;
        }

        SellItemToNpcRequest message = packet;
        await this._sellAction.SellItemAsync(player, message.ItemSlot).ConfigureAwait(false);
    }
}