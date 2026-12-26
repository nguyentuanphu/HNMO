// <copyright file="GensJoinRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Gens;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Gens;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Joins a gens.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.GensJoinRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.GensJoinRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("7A1C5E93-2B64-4D8F-A0E7-C3B9F5D21A46")]
[BelongsToGroup(GensGroupHandlerPlugIn.GroupKey)]
[MinimumClient(6, 0, ClientLanguage.Invariant)]
public class GensJoinRequestHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    private readonly GensActions _action = new();

    /// <inheritdoc />
    public override byte Key => GensJoinRequest.SubCode;

    /// <inheritdoc />
    protected override int MinimumLength => GensJoinRequest.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        GensJoinRequest message = packet;
        return this._action.JoinAsync(player, message.GensType.ToGame());
    }
}
