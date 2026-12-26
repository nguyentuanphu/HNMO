// <copyright file="ShowMoneyDrop075.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.World;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.World;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;
using HNMO.Pathfinding;

/// <summary>Shows money on the ground.</summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowMoneyDrop075_Name), Description = nameof(PlugInResources.ShowMoneyDrop075_Description), ResourceType = typeof(PlugInResources))]
[Guid("2C00F283-3229-48A8-A974-3DE0C543DC17")]
[MaximumClient(0, 89, ClientLanguage.Invariant)]
public class ShowMoneyDrop075(RemotePlayer player) : IShowMoneyDropPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowMoneyAsync(ushort itemId, bool isFreshDrop, uint amount, Point point)
        => player.Connection.SendMoneyDropped075Async(itemId, isFreshDrop, point.X, point.Y, amount);
}
