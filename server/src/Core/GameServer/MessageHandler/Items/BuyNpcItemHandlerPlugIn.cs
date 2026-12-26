// <copyright file="BuyNpcItemHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Items;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Buys an item from an NPC.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.BuyNpcItemHandlerPlugIn_Name), Description = nameof(PlugInResources.BuyNpcItemHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("7C7A0944-341B-4CDF-A9B2-010C0C95FA41")]
public class BuyNpcItemHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly HnmoPacketRateLimiter _limiter = new(10, 4);
    private readonly BuyNpcItemAction _action = new();

    /// <inheritdoc />
    public override byte Key => BuyItemFromNpcRequest.Code;

    /// <inheritdoc />
    public override bool IsEncryptionExpected => true;

    /// <inheritdoc />
    protected override int MinimumLength => BuyItemFromNpcRequest.Length;

    /// <inheritdoc />
    protected override async ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        if (this._limiter.TryTake(player))
        {
            await this._action.BuyItemAsync(player, ((BuyItemFromNpcRequest)packet).ItemSlot).ConfigureAwait(false);
        }
        else
        {
            await player.InvokeViewPlugInAsync<IBuyNpcItemFailedPlugIn>(x => x.BuyNpcItemFailedAsync()).ConfigureAwait(false);
        }
    }
}
