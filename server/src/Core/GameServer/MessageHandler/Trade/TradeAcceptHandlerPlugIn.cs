// <copyright file="TradeAcceptHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Trade;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.Views.Trade;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Answers the question for a trade.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.TradeAcceptHandlerPlugIn_Name), Description = nameof(PlugInResources.TradeAcceptHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("79014C54-17A3-4E5E-85BE-3E9C6051DBEF")]
public class TradeAcceptHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly HnmoPacketRateLimiter _limiter = new(8, 3);
    private readonly TradeAcceptAction _action = new();

    /// <inheritdoc />
    public override byte Key => TradeRequestResponse.Code;

    /// <inheritdoc />
    protected override int MinimumLength => TradeRequestResponse.Length;

    /// <inheritdoc />
    protected override async ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        if (this._limiter.TryTake(player))
        {
            await this._action.HandleTradeAcceptAsync(player, ((TradeRequestResponse)packet).TradeAccepted).ConfigureAwait(false);
        }
        else if (player.PlayerState.CurrentState == PlayerState.TradeRequested)
        {
            // Otherwise the other player would wait for an answer.
            await this._action.HandleTradeAcceptAsync(player, false).ConfigureAwait(false);
        }
        else if (player.PlayerState.CurrentState != PlayerState.TradeOpened && player.PlayerState.CurrentState != PlayerState.TradeButtonPressed)
        {
            await player.InvokeViewPlugInAsync<IShowTradeRequestAnswerPlugIn>(x => x.ShowTradeRequestAnswerAsync(false)).ConfigureAwait(false);
        }
    }
}
