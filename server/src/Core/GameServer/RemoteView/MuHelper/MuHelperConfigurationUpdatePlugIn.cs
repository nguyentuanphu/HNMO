// <copyright file="MuHelperConfigurationUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.MuHelper;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.MuHelper;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Sends the settings of the helper to the client.</summary>
/// <remarks>Unconfirmed: settings which are empty or too long aren't sent after a change either, not only when the character comes into the world.</remarks>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.MuHelperConfigurationUpdatePlugIn_Name), Description = nameof(PlugInResources.MuHelperConfigurationUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("E152E151-543C-437E-8BFD-2D92391822F5")]
public class MuHelperConfigurationUpdatePlugIn(RemotePlayer player) : IMuHelperConfigurationUpdatePlugIn
{
    /// <summary>The length of the settings in the packet. Shorter ones are filled up with zeros.</summary>
    private const int MaximumLength = 257;

    /// <inheritdoc />
    public ValueTask UpdateMuHelperConfigurationAsync(Memory<byte> data)
        => data.Length is 0 or > MaximumLength ? default : player.Connection.SendMuHelperConfigurationDataAsync(data);
}
