// <copyright file="HnmoMarketViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Sends item market window state (F5:39) to the client.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoMarketViewPlugIn_Name), Description = nameof(PlugInResources.HnmoMarketViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("C48A5392-7E4A-A84F-B25F-506439A77924")]
public class HnmoMarketViewPlugIn(RemotePlayer player) : IHnmoMarketViewPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowMarketAsync(string json, bool requested) => player.Connection.SendHnmoMarketStateAsync(json);
}
