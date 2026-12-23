// <copyright file="WarpHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.Globalization;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Lets a player warp to a place of the list.</summary>
[PlugIn]
[Guid("3D261A26-4357-4367-B999-703EA936F4E9")]
public class WarpHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly WarpAction _action = new();

    /// <inheritdoc />
    public override byte Key => WarpCommandRequest.Code;

    /// <inheritdoc />
    protected override int MinimumLength => WarpCommandRequest.Length;

    /// <inheritdoc />
    protected override async ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        var index = ((WarpCommandRequest)packet).WarpInfoIndex;
        if (player.GameContext.Configuration.WarpList.FirstOrDefault(x => x.Index == index) is { } info)
        {
            await this._action.WarpToAsync(player, info).ConfigureAwait(false);
        }
        else
        {
            var text = string.Format(CultureInfo.InvariantCulture, PlayerMessage.UnknownWarpIndex, index);
            await player.InvokeViewPlugInAsync<IShowMessagePlugIn>(x => x.ShowMessageAsync(text, MessageType.BlueNormal)).ConfigureAwait(false);
        }
    }
}
