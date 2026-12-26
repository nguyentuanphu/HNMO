// <copyright file="ObjectMovedPlugIn.cs" company="HNMO">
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

/// <summary>Shows how objects move.</summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ObjectMovedPlugIn_Name), Description = nameof(PlugInResources.ObjectMovedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("29EE689F-636C-47E7-A930-B60CE8E8993C")]
[MinimumClient(1, 0, ClientLanguage.Invariant)]
public class ObjectMovedPlugIn(RemotePlayer player) : ObjectMovedPlugInBase(player)
{
    /// <inheritdoc />
    private protected override ValueTask SendWalkAsync(ILocateable movedObject, Point target, WalkingSteps steps)
        => this.Player.Connection.SendPacketAsync(ObjectWalkedRef.GetRequiredSize(steps.Data.Length), data =>
        {
            var packet = new ObjectWalkedRef(data)
            {
                HeaderCode = this.Player.ClientVersion.GetWalkCode(),
                ObjectId = movedObject.GetId(this.Player),
                TargetX = target.X,
                TargetY = target.Y,
                TargetRotation = steps.Rotation.ToPacketByte(),
                StepCount = (byte)steps.Count,
            };
            steps.Data.CopyTo(packet.StepData);
        });
}
