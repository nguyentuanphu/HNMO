// <copyright file="ShowMoneyDropPlugIn.cs" company="HNMO">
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
[Display(Name = nameof(PlugInResources.ShowMoneyDropPlugIn_Name), Description = nameof(PlugInResources.ShowMoneyDropPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F89308C3-5FE7-46E2-ADFC-85A56BA23232")]
[MinimumClient(0, 90, ClientLanguage.Invariant)]
public class ShowMoneyDropPlugIn(RemotePlayer player) : IShowMoneyDropPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowMoneyAsync(ushort itemId, bool isFreshDrop, uint amount, Point point)
        => player.Connection.SendMoneyDroppedAsync(itemId, isFreshDrop, point.X, point.Y, amount);
}
