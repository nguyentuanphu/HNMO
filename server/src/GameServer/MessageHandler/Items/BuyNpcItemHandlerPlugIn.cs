// <copyright file="BuyNpcItemHandlerPlugIn.cs" company="HNMO">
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
/// Handler for npc item buy requests.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.BuyNpcItemHandlerPlugIn_Name), Description = nameof(PlugInResources.BuyNpcItemHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("7c7a0944-341b-4cdf-a9b2-010c0c95fa41")]
internal class BuyNpcItemHandlerPlugIn : IPacketHandlerPlugIn
{
    private static readonly HnmoPacketRateLimiter RateLimiter = new(burst: 10, perSecond: 4.0);

    private readonly BuyNpcItemAction _buyAction = new();

    /// <inheritdoc/>
    public bool IsEncryptionExpected => true;

    /// <inheritdoc/>
    public byte Key => BuyItemFromNpcRequest.Code;

    /// <inheritdoc/>
    public async ValueTask HandlePacketAsync(Player player, Memory<byte> packet)
    {
        if (packet.Length < BuyItemFromNpcRequest.Length)
        {
            return;
        }

        if (!RateLimiter.TryTake(player))
        {
            await player.InvokeViewPlugInAsync<IBuyNpcItemFailedPlugIn>(p => p.BuyNpcItemFailedAsync()).ConfigureAwait(false);
            return;
        }

        BuyItemFromNpcRequest message = packet;
        await this._buyAction.BuyItemAsync(player, message.ItemSlot).ConfigureAwait(false);
    }
}