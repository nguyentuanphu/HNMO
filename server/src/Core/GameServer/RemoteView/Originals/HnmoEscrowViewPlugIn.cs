// <copyright file="HnmoEscrowViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Sends escrow contracts window state (F5:4D) to the client.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoEscrowViewPlugIn_Name), Description = nameof(PlugInResources.HnmoEscrowViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("3C3757C8-9F1C-7546-BD35-6E8B9092EA00")]
public class HnmoEscrowViewPlugIn(RemotePlayer player) : IHnmoEscrowViewPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowEscrowAsync(string json, bool requested) => player.Connection.SendHnmoEscrowStateAsync(json);
}
