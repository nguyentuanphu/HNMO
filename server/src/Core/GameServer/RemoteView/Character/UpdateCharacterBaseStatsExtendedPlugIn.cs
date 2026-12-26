// <copyright file="UpdateCharacterBaseStatsExtendedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Character;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Views.Character;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows extended clients the stats without what items and effects add.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.UpdateCharacterBaseStatsExtendedPlugIn_Name), Description = nameof(PlugInResources.UpdateCharacterBaseStatsExtendedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("851C4579-FB3D-454C-A238-217542E8E6B9")]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class UpdateCharacterBaseStatsExtendedPlugIn(RemotePlayer player) : IUpdateCharacterBaseStatsPlugIn
{
    /// <inheritdoc />
    public ValueTask UpdateCharacterBaseStatsAsync()
        => player.Attributes is { } attributes
            ? player.Connection.SendBaseStatsExtendedAsync(
                attributes.GetInteger(Stats.BaseStrength),
                attributes.GetInteger(Stats.BaseAgility),
                attributes.GetInteger(Stats.BaseVitality),
                attributes.GetInteger(Stats.BaseEnergy),
                attributes.GetInteger(Stats.BaseLeadership))
            : default;
}
