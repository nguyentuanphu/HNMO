// <copyright file="CancelGuildCreationHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Guild;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Guild;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Ends the dialog in which a guild is founded.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.CancelGuildCreationHandlerPlugIn_Name), Description = nameof(PlugInResources.CancelGuildCreationHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("CDB87F7F-24FC-42E1-B375-9EAAEAAC0F8C")]
public class CancelGuildCreationHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly GuildMasterAnswerAction _action = new();

    /// <inheritdoc />
    public override byte Key => CancelGuildCreation.Code;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet) => this._action.ProcessAnswerAsync(player, Answer.Cancel);
}
