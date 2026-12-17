// <copyright file="TradeButtonHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Trade;

using System.Runtime.InteropServices;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.Views.Trade;
using HNMO.Network.Packets.ClientToServer;
using HNMO.PlugIns;
using TradeButtonState = HNMO.GameLogic.Views.Trade.TradeButtonState;

/// <summary>
/// Handles the trade button packets.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.TradeButtonHandlerPlugIn_Name), Description = nameof(PlugInResources.TradeButtonHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("4e70bdec-c890-4e7d-93a9-1801f821f322")]
internal class TradeButtonHandlerPlugIn : IPacketHandlerPlugIn
{
    private static readonly HnmoPacketRateLimiter RateLimiter = new(burst: 8, perSecond: 3.0);

    private readonly TradeButtonAction _buttonAction = new();

    /// <inheritdoc/>
    public bool IsEncryptionExpected => false;

    /// <inheritdoc/>
    public byte Key => TradeButtonStateChange.Code;

    /// <inheritdoc/>
    public async ValueTask HandlePacketAsync(Player player, Memory<byte> packet)
    {
        if (!RateLimiter.TryTake(player))
        {
            await player.ShowBlueMessageAsync(player.Culture.TwoLetterISOLanguageName == "vi"
                ? "Thao tác xác nhận giao dịch quá nhanh, vui lòng chờ một chút."
                : "Too many trade confirm changes. Please wait a moment.").ConfigureAwait(false);
            return;
        }

        TradeButtonStateChange message = packet;
        if (packet.Length < 4)
        {
            return;
        }

        await this._buttonAction.TradeButtonChangedAsync(player, (TradeButtonState)message.NewState).ConfigureAwait(false);
    }
}