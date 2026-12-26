// <copyright file="TradeRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Trade;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Trade;
using HNMO.Network.Packets.ClientToServer;
using PlugInResources = HNMO.GameServer.Properties.PlugInResources;

/// <summary>Asks another player for a trade.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.TradeRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.TradeRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F2B8C4C0-2E9D-4F1F-8C42-76B0312E4021")]
public class TradeRequestHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly HnmoPacketRateLimiter _limiter = new(8, 3);
    private readonly TradeRequestAction _action = new();

    /// <inheritdoc />
    public override byte Key => TradeRequest.Code;

    /// <inheritdoc />
    public override bool IsEncryptionExpected => true;

    /// <inheritdoc />
    protected override int MinimumLength => TradeRequest.Length;

    /// <inheritdoc />
    protected override async ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        if (!this._limiter.TryTake(player))
        {
            await player.InvokeViewPlugInAsync<IShowTradeRequestAnswerPlugIn>(x => x.ShowTradeRequestAnswerAsync(false)).ConfigureAwait(false);
        }
        else if (await player.GetObservingPlayerWithIdAsync(((TradeRequest)packet).PlayerId).ConfigureAwait(false) is { } partner)
        {
            await this._action.RequestTradeAsync(player, partner).ConfigureAwait(false);
        }
        else
        {
            await player.ShowBlueMessageAsync(() => PlayerMessage.TradePartnerNotFound).ConfigureAwait(false);
        }
    }
}
