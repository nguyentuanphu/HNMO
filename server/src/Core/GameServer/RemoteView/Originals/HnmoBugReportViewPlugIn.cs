// <copyright file="HnmoBugReportViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Sends bug report window state (F5:55) to the client.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoBugReportViewPlugIn_Name), Description = nameof(PlugInResources.HnmoBugReportViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("92030167-4DC5-DA42-8220-1356DD0CCB40")]
public class HnmoBugReportViewPlugIn(RemotePlayer player) : IHnmoBugReportViewPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowBugReportsAsync(string json) => player.Connection.SendHnmoBugReportStateAsync(json);
}
