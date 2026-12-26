// <copyright file="HnmoBanNoticeViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Login;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.Login;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Tells the client why somebody is blocked, in both languages.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoBanNoticeViewPlugIn_Name), Description = nameof(PlugInResources.HnmoBanNoticeViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("5B7C9D12-8A41-4F3D-9E67-B12F3C4A5D01")]
public class HnmoBanNoticeViewPlugIn(RemotePlayer player) : IHnmoBanNoticeViewPlugIn
{
    /// <inheritdoc />
    public ValueTask SendBanNoticeAsync(string json) => player.Connection.SendHnmoBanNoticeAsync(json);
}
