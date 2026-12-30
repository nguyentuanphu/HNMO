// <copyright file="UpdateCharacterStatsPlugIn075.cs" company="HNMO">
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
using HNMO.Network.Packets;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows the oldest clients the whole state of the own character.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.UpdateCharacterStatsPlugIn075_Name), Description = nameof(PlugInResources.UpdateCharacterStatsPlugIn075_Description), ResourceType = typeof(PlugInResources))]
[Guid("C180561D-E055-41CA-817C-44E7A985937C")]
[MinimumClient(0, 75, ClientLanguage.Invariant)]
public class UpdateCharacterStatsPlugIn075(RemotePlayer player) : IUpdateCharacterStatsPlugIn
{
    /// <inheritdoc />
    public async ValueTask UpdateCharacterStatsAsync()
    {
        if (player is not { Attributes: { } attributes, SelectedCharacter: { } character })
        {
            return;
        }

        await player.Connection.SendCharacterInformation075Async(
            player.Position.X,
            player.Position.Y,
            (byte)(character.CurrentMap?.Number ?? 0),
            (uint)character.Experience,
            (uint)player.GameContext.Leveling.GetExperienceOfNextLevel((int)attributes[Stats.Level]),
            character.LevelUpPoints.ToShort(),
            attributes.GetShort(Stats.BaseStrength),
            attributes.GetShort(Stats.BaseAgility),
            attributes.GetShort(Stats.BaseVitality),
            attributes.GetShort(Stats.BaseEnergy),
            attributes.GetDisplayHealthShort(Stats.CurrentHealth),
            attributes.GetShort(Stats.MaximumHealth),
            attributes.GetShort(Stats.CurrentMana),
            attributes.GetShort(Stats.MaximumMana),
            (uint)player.Money,
            (CharacterHeroState)character.State,
            character.CharacterStatus.Convert()).ConfigureAwait(false);
        await player.InvokeViewPlugInAsync<IApplyKeyConfigurationPlugIn>(x => x.ApplyKeyConfigurationAsync()).ConfigureAwait(false);
    }
}
