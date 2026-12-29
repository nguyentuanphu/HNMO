// <copyright file="HnmoNewsViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Sends server news notices to the client.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoNewsViewPlugIn_Name), Description = nameof(PlugInResources.HnmoNewsViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F5B00001-0000-4000-8000-000000000002")]
public class HnmoNewsViewPlugIn(RemotePlayer player) : IHnmoNewsViewPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowNewsNoticeAsync(string json) => player.Connection.SendHnmoNewsNoticeAsync(json);
}