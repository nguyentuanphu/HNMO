// <copyright file="HnmoJewelBankViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Sends jewel bank window state (F5:3B) to the client.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoJewelBankViewPlugIn_Name), Description = nameof(PlugInResources.HnmoJewelBankViewPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("4EA4C0B4-E49B-7940-8FC5-01EF661F6A5C")]
public class HnmoJewelBankViewPlugIn(RemotePlayer player) : IHnmoJewelBankViewPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowJewelBankAsync(string json, bool requested) => player.Connection.SendHnmoJewelBankStateAsync(json);
}
