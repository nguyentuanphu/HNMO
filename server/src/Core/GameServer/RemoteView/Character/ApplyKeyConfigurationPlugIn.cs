// <copyright file="ApplyKeyConfigurationPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Character;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.Character;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Gives the client its keys back which it saved.</summary>
/// <param name="player">The player.</param>
/// <remarks>A character which has none yet gets no packet.</remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.ApplyKeyConfigurationPlugIn_Name), Description = nameof(PlugInResources.ApplyKeyConfigurationPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("6DFF0BF8-2E35-4C1D-9778-3406FCFB4716")]
public class ApplyKeyConfigurationPlugIn(RemotePlayer player) : IApplyKeyConfigurationPlugIn
{
    /// <inheritdoc />
    public ValueTask ApplyKeyConfigurationAsync()
        => player.SelectedCharacter?.KeyConfiguration is { Length: > 0 } keys
            ? player.Connection.SendPacketAsync(ApplyKeyConfigurationRef.GetRequiredSize(keys.Length), packet => keys.CopyTo(new ApplyKeyConfigurationRef(packet).Configuration))
            : default;
}
