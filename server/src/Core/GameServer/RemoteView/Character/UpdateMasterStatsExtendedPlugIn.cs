// <copyright file="UpdateMasterStatsExtendedPlugIn.cs" company="HNMO">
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

/// <summary>Shows extended clients the master level and what belongs to it.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.UpdateMasterStatsExtendedPlugIn_Name), Description = nameof(PlugInResources.UpdateMasterStatsExtendedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("EF19E11B-AE26-44F0-AB3E-5ADD5CDEBC56")]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class UpdateMasterStatsExtendedPlugIn(RemotePlayer player) : IUpdateMasterStatsPlugIn
{
    /// <inheritdoc />
    public async ValueTask SendMasterStatsAsync()
    {
        if (player is not { Attributes: { } attributes, SelectedCharacter: { } character })
        {
            return;
        }

        await player.Connection.SendMasterStatsUpdateExtendedAsync(
            attributes.GetShort(Stats.MasterLevel),
            (ulong)character.MasterExperience,
            (ulong)player.GameContext.Leveling.GetMasterExperienceOfNextLevel((int)attributes[Stats.MasterLevel]),
            character.MasterLevelUpPoints.ToShort(),
            attributes.GetInteger(Stats.MaximumHealth),
            attributes.GetInteger(Stats.MaximumMana),
            attributes.GetInteger(Stats.MaximumShield),
            attributes.GetInteger(Stats.MaximumAbility)).ConfigureAwait(false);
        await player.InvokeViewPlugInAsync<IUpdateMasterSkillsPlugIn>(x => x.UpdateMasterSkillsAsync()).ConfigureAwait(false);
    }
}
