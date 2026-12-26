// <copyright file="ShowTradeRequestAnswerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Trade;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Views.Trade;
using HNMO.GameServer.Properties;
using HNMO.GameServer.RemoteView.Character;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows whether the other player wants to trade, and who it is.</summary>
/// <param name="player">The player.</param>
/// <remarks>Unconfirmed: the level is the one without the master level, and also a refusal names the other player if there is one.</remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowTradeRequestAnswerPlugIn_Name), Description = nameof(PlugInResources.ShowTradeRequestAnswerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("243CBC67-7AF3-48E2-9A56-D6E49C86B816")]
public class ShowTradeRequestAnswerPlugIn(RemotePlayer player) : IShowTradeRequestAnswerPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowTradeRequestAnswerAsync(bool tradeAccepted)
    {
        var partner = player.TradingPartner;
        var other = partner as Player;
        return player.Connection.SendTradeRequestAnswerAsync(
            tradeAccepted,
            partner?.Name ?? string.Empty,
            other?.SelectedCharacter?.GetLevel() ?? 0,
            other?.GuildStatus?.GuildId ?? 0);
    }
}
