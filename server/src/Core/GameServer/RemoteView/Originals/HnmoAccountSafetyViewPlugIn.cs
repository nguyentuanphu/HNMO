// <copyright file="HnmoAccountSafetyViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Sends account safety window state (F5:21) to the client.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoAccountSafetyViewPlugIn_Name), Description = nameof(PlugInResources.HnmoAccountSafetyViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("9B41015B-B03E-0643-9928-5B159C424644")]
public class HnmoAccountSafetyViewPlugIn(RemotePlayer player) : IHnmoAccountSafetyViewPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowAccountSafetyAsync(string json, bool requested) => player.Connection.SendHnmoAccountSafetyStateAsync(json);
}
