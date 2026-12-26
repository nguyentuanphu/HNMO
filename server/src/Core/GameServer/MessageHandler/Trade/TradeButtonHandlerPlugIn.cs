// <copyright file="TradeButtonHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Trade;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;
using TradeButtonState = HNMO.GameLogic.Views.Trade.TradeButtonState;

/// <summary>Presses the button with which a player agrees to a trade, or takes that back.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.TradeButtonHandlerPlugIn_Name), Description = nameof(PlugInResources.TradeButtonHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("4E70BDEC-C890-4E7D-93A9-1801F821F322")]
public class TradeButtonHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly HnmoPacketRateLimiter _limiter = new(8, 3);
    private readonly TradeButtonAction _action = new();

    /// <inheritdoc />
    public override byte Key => TradeButtonStateChange.Code;

    /// <inheritdoc />
    protected override int MinimumLength => TradeButtonStateChange.Length;

    /// <inheritdoc />
    protected override async ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        if (this._limiter.TryTake(player))
        {
            await this._action.TradeButtonChangedAsync(player, (TradeButtonState)((TradeButtonStateChange)packet).NewState).ConfigureAwait(false);
        }
        else
        {
            await player.ShowBlueMessageAsync("You press the button too often. Please wait a moment.", "Bạn bấm nút quá nhanh. Hãy chờ một chút.").ConfigureAwait(false);
        }
    }
}
