// <copyright file="HnmoMissionsViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Sends missions window state (F5:09) to the client.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoMissionsViewPlugIn_Name), Description = nameof(PlugInResources.HnmoMissionsViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("6ECDDAD6-ECD1-9A4F-B5F8-AFCAD6475B8C")]
public class HnmoMissionsViewPlugIn(RemotePlayer player) : IHnmoMissionsViewPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowMissionsAsync(string json, bool requested) => player.Connection.SendHnmoMissionsStateAsync(json);
}
