// <copyright file="PeriodItemInfoPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Inventory;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Sends the expiration timestamp of a time-limited item slot to the client.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.PeriodItemInfoPlugIn_Name), Description = nameof(PlugInResources.PeriodItemInfoPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("5F1E9B42-8C3A-4D7E-A912-3B6D4E8F2012")]
public class PeriodItemInfoPlugIn(RemotePlayer player) : IPeriodItemInfoPlugIn
{
    /// <inheritdoc />
    public ValueTask SendPeriodItemInfoAsync(ushort itemSlot, uint expirationUnixSeconds)
        => player.Connection.SendPeriodItemInfoAsync(itemSlot, expirationUnixSeconds);
}
