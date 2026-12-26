// <copyright file="MuHelperStatusChangeRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.MuHelper;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.PlayerActions.MuHelper;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Starts or stops the helper.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.MuHelperStatusChangeRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.MuHelperStatusChangeRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("91B5040E-44B6-41FC-A0AB-A881770B2A16")]
[BelongsToGroup(MuHelperGroupHandler.GroupKey)]
public class MuHelperStatusChangeRequestHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    private readonly ChangeMuHelperStateAction _action = new();

    /// <inheritdoc />
    public override byte Key => MuHelperStatusChangeRequest.SubCode;

    /// <inheritdoc />
    protected override int MinimumLength => MuHelperStatusChangeRequest.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet) => this._action.ChangeHelperStateAsync(player, ((MuHelperStatusChangeRequest)packet).PauseStatus ? MuHelperStatus.Disabled : MuHelperStatus.Enabled);
}
