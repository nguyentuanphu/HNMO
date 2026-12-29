// <copyright file="HnmoMarriageViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Sends marriage window state (F5:37) to the client.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoMarriageViewPlugIn_Name), Description = nameof(PlugInResources.HnmoMarriageViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("6221B3B4-19A9-0247-A21E-7B72D6B722E0")]
public class HnmoMarriageViewPlugIn(RemotePlayer player) : IHnmoMarriageViewPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowMarriageAsync(string json, bool requested) => player.Connection.SendHnmoMarriageStateAsync(json);
}
