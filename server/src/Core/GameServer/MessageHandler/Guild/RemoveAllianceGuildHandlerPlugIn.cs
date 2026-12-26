// <copyright file="RemoveAllianceGuildHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Removes a guild from the alliance.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.RemoveAllianceGuildHandlerPlugIn_Name), Description = nameof(PlugInResources.RemoveAllianceGuildHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("D5E6F7A8-B9C0-4D1E-2F3A-4B5C6D7E8F9A")]
[BelongsToGroup(AllianceGroupHandlerPlugIn.GroupKey)]
public class RemoveAllianceGuildHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    private readonly GuildRelationshipChangeAction _action = new();

    /// <inheritdoc />
    public override byte Key => RemoveAllianceGuildRequest.SubCode;

    /// <inheritdoc />
    protected override int MinimumLength => RemoveAllianceGuildRequest.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        var name = ((RemoveAllianceGuildRequest)packet).GuildName;
        return string.IsNullOrWhiteSpace(name) ? default : this._action.RequestLeaveAllianceAsync(player, name);
    }
}
