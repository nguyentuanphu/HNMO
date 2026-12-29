// <copyright file="HnmoCatchupCapViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Sends catch-up cap window state (F5:3D) to the client.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoCatchupCapViewPlugIn_Name), Description = nameof(PlugInResources.HnmoCatchupCapViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F595F880-1039-3C47-AE14-FFC287340C2D")]
public class HnmoCatchupCapViewPlugIn(RemotePlayer player) : IHnmoCatchupCapViewPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowCatchupCapAsync(string json, bool requested) => player.Connection.SendHnmoCatchupCapStateAsync(json);
}
