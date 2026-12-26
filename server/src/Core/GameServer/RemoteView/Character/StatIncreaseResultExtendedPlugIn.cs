// <copyright file="StatIncreaseResultExtendedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Character;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Views.Character;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows extended clients how many points were added to a stat.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.StatIncreaseResultExtendedPlugIn_Name), Description = nameof(PlugInResources.StatIncreaseResultExtendedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("4B9AEFF1-B139-45F9-9277-0FBDA7A3C020")]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class StatIncreaseResultExtendedPlugIn(RemotePlayer player) : IStatIncreaseResultPlugIn
{
    /// <inheritdoc />
    public ValueTask StatIncreaseResultAsync(AttributeDefinition statType, ushort addedPoints)
        => player.Attributes is { } attributes
            ? player.Connection.SendCharacterStatIncreaseResponseExtendedAsync(
                statType.GetCharacterStatAttribute(),
                addedPoints,
                attributes.GetInteger(Stats.MaximumHealth),
                attributes.GetInteger(Stats.MaximumMana),
                attributes.GetInteger(Stats.MaximumShield),
                attributes.GetInteger(Stats.MaximumAbility))
            : default;
}
