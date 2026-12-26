// <copyright file="CharacterListRequestPacketHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Character;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Character;
using HNMO.GameLogic.Views.Login;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Shows a player its characters.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.CharacterListRequestPacketHandlerPlugIn_Name), Description = nameof(PlugInResources.CharacterListRequestPacketHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("EBB70865-EF6B-4178-A84A-F94015900812")]
[BelongsToGroup(CharacterGroupHandlerPlugIn.GroupKey)]
public class CharacterListRequestPacketHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    private readonly HnmoPacketRateLimiter _limiter = new(6, 2);
    private readonly RequestCharacterListAction _action = new();

    /// <inheritdoc />
    public override byte Key => RequestCharacterList.SubCode;

    /// <inheritdoc />
    protected override async ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        if (this._limiter.TryTake(player))
        {
            await this._action.RequestCharacterListAsync(player).ConfigureAwait(false);
        }
        else if (player.PlayerState.CurrentState == PlayerState.Authenticated)
        {
            // Without the list, the client would wait for ever.
            await player.InvokeViewPlugInAsync<ILogoutPlugIn>(x => x.LogoutAsync(LogoutType.BackToServerSelection)).ConfigureAwait(false);
            await player.DisconnectAsync().ConfigureAwait(false);
        }
        else
        {
            await player.ShowBlueMessageAsync(
                "You open the list of characters too often. Please wait a moment.",
                "Bạn mở danh sách nhân vật quá nhanh. Hãy chờ một chút.").ConfigureAwait(false);
        }
    }
}
