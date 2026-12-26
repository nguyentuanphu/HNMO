// <copyright file="CloseNpcDialogHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Ends the talk with an NPC.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.CloseNpcDialogHandlerPlugIn_Name), Description = nameof(PlugInResources.CloseNpcDialogHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("ECB920E3-ECA7-4F40-A453-BDEE67E1DABF")]
public class CloseNpcDialogHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly CloseNpcDialogAction _action = new();

    /// <inheritdoc />
    public override byte Key => CloseNpcRequest.Code;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet) => this._action.CloseNpcDialogAsync(player);
}
