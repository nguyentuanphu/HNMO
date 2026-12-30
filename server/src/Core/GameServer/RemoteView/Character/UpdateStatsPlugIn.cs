// <copyright file="UpdateStatsPlugIn.cs" company="HNMO">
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

/// <summary>Shows health, mana, shield and ability.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.UpdateStatsPlugIn_Name), Description = nameof(PlugInResources.UpdateStatsPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("2A8BFB0C-2AFF-4A52-B390-5A68D5C5F26A")]
public class UpdateStatsPlugIn(RemotePlayer player) : UpdateStatsBasePlugIn(player, false)
{
    /// <inheritdoc />
    protected override async ValueTask UpdateCurrentStatsAsync(IAttributeSystem attributes)
    {
        await this.Player.Connection.SendCurrentHealthAndShieldAsync(attributes.GetDisplayHealthShort(Stats.CurrentHealth), attributes.GetShort(Stats.CurrentShield)).ConfigureAwait(false);
        await this.Player.Connection.SendCurrentManaAndAbilityAsync(attributes.GetShort(Stats.CurrentMana), attributes.GetShort(Stats.CurrentAbility)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    protected override async ValueTask UpdateMaximumStatsAsync(IAttributeSystem attributes)
    {
        await this.Player.Connection.SendMaximumHealthAndShieldAsync(attributes.GetShort(Stats.MaximumHealth), attributes.GetShort(Stats.MaximumShield)).ConfigureAwait(false);
        await this.Player.Connection.SendMaximumManaAndAbilityAsync(attributes.GetShort(Stats.MaximumMana), attributes.GetShort(Stats.MaximumAbility)).ConfigureAwait(false);
    }
}
