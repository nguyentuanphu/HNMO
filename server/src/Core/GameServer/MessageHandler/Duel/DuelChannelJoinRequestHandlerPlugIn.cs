// <copyright file="DuelChannelJoinRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Duel;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Duel;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Goes to a duel to watch it.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.DuelChannelJoinRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.DuelChannelJoinRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("6A4DB859-A06E-4AA9-9E85-AAC712265492")]
[MinimumClient(4, 0, ClientLanguage.Invariant)]
[BelongsToGroup(DuelGroupHandlerPlugIn.GroupKey)]
public class DuelChannelJoinRequestHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    private readonly DuelActions _action = new();

    /// <inheritdoc />
    public override byte Key => DuelChannelJoinRequest.SubCode;

    /// <inheritdoc />
    public override bool IsEncryptionExpected => true;

    /// <inheritdoc />
    protected override int MinimumLength => DuelChannelJoinRequest.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet) => this._action.HandleDuelChannelJoinRequestAsync(player, ((DuelChannelJoinRequest)packet).ChannelId);
}
