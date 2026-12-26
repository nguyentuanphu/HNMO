// <copyright file="ObjectMovedPlugIn075.cs" company="HNMO">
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

/// <summary>Shows how objects move; a walk without its steps.</summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ObjectMovedPlugIn075_Name), Description = nameof(PlugInResources.ObjectMovedPlugIn075_Description), ResourceType = typeof(PlugInResources))]
[Guid("3B387A61-F9E2-4866-BBD6-F236582E350A")]
public class ObjectMovedPlugIn075(RemotePlayer player) : ObjectMovedPlugInBase(player)
{
    /// <inheritdoc />
    private protected override ValueTask SendWalkAsync(ILocateable movedObject, Point target, WalkingSteps steps)
        => this.Player.Connection.SendObjectWalked075Async(movedObject.GetId(this.Player), target.X, target.Y, steps.Rotation.ToPacketByte());
}
