// <copyright file="UpdateMasterStatsPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Character;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Views.Character;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows the master level and what belongs to it.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.UpdateMasterStatsPlugIn_Name), Description = nameof(PlugInResources.UpdateMasterStatsPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("41B27EC2-5BC6-4ACF-B395-DDF9E81A3611")]
public class UpdateMasterStatsPlugIn(RemotePlayer player) : IUpdateMasterStatsPlugIn
{
    /// <inheritdoc />
    public async ValueTask SendMasterStatsAsync()
    {
        if (player is not { Attributes: { } attributes, SelectedCharacter: { } character })
        {
            return;
        }

        await player.Connection.SendMasterStatsUpdateAsync(
            attributes.GetShort(Stats.MasterLevel),
            (ulong)character.MasterExperience,
            (ulong)player.GameContext.Leveling.GetMasterExperienceOfNextLevel((int)attributes[Stats.MasterLevel]),
            character.MasterLevelUpPoints.ToShort(),
            attributes.GetShort(Stats.MaximumHealth),
            attributes.GetShort(Stats.MaximumMana),
            attributes.GetShort(Stats.MaximumShield),
            attributes.GetShort(Stats.MaximumAbility)).ConfigureAwait(false);
        await player.InvokeViewPlugInAsync<IUpdateMasterSkillsPlugIn>(x => x.UpdateMasterSkillsAsync()).ConfigureAwait(false);
    }
}
