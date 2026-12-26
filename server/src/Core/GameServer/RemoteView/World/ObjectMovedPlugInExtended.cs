// <copyright file="ObjectMovedPlugInExtended.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.World;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;
using HNMO.Pathfinding;

/// <summary>Shows how objects move; a walk with its start.</summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ObjectMovedPlugInExtended_Name), Description = nameof(PlugInResources.ObjectMovedPlugInExtended_Description), ResourceType = typeof(PlugInResources))]
[Guid("A56B7400-E51D-4FD6-930B-479C14673719")]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class ObjectMovedPlugInExtended(RemotePlayer player) : ObjectMovedPlugInBase(player)
{
    /// <inheritdoc />
    private protected override ValueTask SendWalkAsync(ILocateable movedObject, Point target, WalkingSteps steps)
        => this.Player.Connection.SendPacketAsync(ObjectWalkedExtendedRef.GetRequiredSize(steps.Data.Length), data =>
        {
            var packet = new ObjectWalkedExtendedRef(data)
            {
                HeaderCode = this.Player.ClientVersion.GetWalkCode(),
                ObjectId = movedObject.GetId(this.Player),
                SourceX = movedObject.Position.X,
                SourceY = movedObject.Position.Y,
                TargetX = target.X,
                TargetY = target.Y,
                TargetRotation = steps.Rotation.ToPacketByte(),
                StepCount = (byte)steps.Count,
            };
            steps.Data.CopyTo(packet.StepData);
        });
}
