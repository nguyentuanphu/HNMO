// <copyright file="HnmoCommunityViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Sends community rewards window state (F5:15) to the client.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoCommunityViewPlugIn_Name), Description = nameof(PlugInResources.HnmoCommunityViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("BDBBF255-B5F7-B44A-B0D6-8BFBD2F549B0")]
public class HnmoCommunityViewPlugIn(RemotePlayer player) : IHnmoCommunityViewPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowCommunityAsync(string json, bool requested) => player.Connection.SendHnmoCommunityStateAsync(json);
}
