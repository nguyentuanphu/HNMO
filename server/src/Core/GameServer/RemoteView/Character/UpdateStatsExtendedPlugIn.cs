// <copyright file="UpdateStatsExtendedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Character;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Attributes;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows extended clients health, mana, shield, ability and the speeds.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.UpdateStatsExtendedPlugIn_Name), Description = nameof(PlugInResources.UpdateStatsExtendedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("E9A1CCBE-416F-41BA-8E74-74CBEB7042DD")]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class UpdateStatsExtendedPlugIn(RemotePlayer player) : UpdateStatsBasePlugIn(player, true)
{
    /// <inheritdoc />
    protected override ValueTask UpdateCurrentStatsAsync(IAttributeSystem attributes) => this.Player.Connection.SendCurrentStatsExtendedAsync(
        attributes.GetDisplayHealthInteger(Stats.CurrentHealth),
        attributes.GetInteger(Stats.CurrentShield),
        attributes.GetInteger(Stats.CurrentMana),
        attributes.GetInteger(Stats.CurrentAbility),
        attributes.GetShort(Stats.AttackSpeed),
        attributes.GetShort(Stats.MagicSpeed));

    /// <inheritdoc />
    protected override ValueTask UpdateMaximumStatsAsync(IAttributeSystem attributes) => this.Player.Connection.SendMaximumStatsExtendedAsync(
        attributes.GetInteger(Stats.MaximumHealth),
        attributes.GetInteger(Stats.MaximumShield),
        attributes.GetInteger(Stats.MaximumMana),
        attributes.GetInteger(Stats.MaximumAbility));
}
