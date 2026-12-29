// <copyright file="HnmoItemStackViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Sends item stack window state (F5:51) to the client.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoItemStackViewPlugIn_Name), Description = nameof(PlugInResources.HnmoItemStackViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("0CE1CB3A-264E-4141-86AF-2BA4AFF97A2F")]
public class HnmoItemStackViewPlugIn(RemotePlayer player) : IHnmoItemStackViewPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowItemStacksAsync(string json) => player.Connection.SendHnmoItemStackStateAsync(json);
}
