// <copyright file="GensLeaveRequestHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Leaves the gens.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.GensLeaveRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.GensLeaveRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("C58E3B17-9D42-4A6E-8F31-B2D7A4E90C65")]
[BelongsToGroup(GensGroupHandlerPlugIn.GroupKey)]
[MinimumClient(6, 0, ClientLanguage.Invariant)]
public class GensLeaveRequestHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    private readonly GensActions _action = new();

    /// <inheritdoc />
    public override byte Key => GensLeaveRequest.SubCode;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet) => this._action.LeaveAsync(player);
}
