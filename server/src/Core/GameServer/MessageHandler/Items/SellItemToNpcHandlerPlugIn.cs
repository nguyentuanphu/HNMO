// <copyright file="SellItemToNpcHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Sells an item to an NPC.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.SellItemToNpcHandlerPlugIn_Name), Description = nameof(PlugInResources.SellItemToNpcHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("8BBF8737-8731-4975-BAA8-E14F77451B85")]
public class SellItemToNpcHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly HnmoPacketRateLimiter _limiter = new(10, 4);
    private readonly SellItemToNpcAction _action = new();

    /// <inheritdoc />
    public override byte Key => SellItemToNpcRequest.Code;

    /// <inheritdoc />
    public override bool IsEncryptionExpected => true;

    /// <inheritdoc />
    protected override int MinimumLength => SellItemToNpcRequest.Length;

    /// <inheritdoc />
    protected override async ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        if (this._limiter.TryTake(player))
        {
            await this._action.SellItemAsync(player, ((SellItemToNpcRequest)packet).ItemSlot).ConfigureAwait(false);
        }
        else
        {
            await player.InvokeViewPlugInAsync<IItemSoldToNpcPlugIn>(x => x.ItemSoldToNpcAsync(false)).ConfigureAwait(false);
        }
    }
}
