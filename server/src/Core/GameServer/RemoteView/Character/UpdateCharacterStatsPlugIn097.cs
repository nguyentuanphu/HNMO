// <copyright file="UpdateCharacterStatsPlugIn097.cs" company="HNMO">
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

/// <summary>Shows classic clients the whole state of the own character.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.UpdateCharacterStatsPlugIn097_Name), Description = nameof(PlugInResources.UpdateCharacterStatsPlugIn097_Description), ResourceType = typeof(PlugInResources))]
[Guid("8ACD9D6B-6FA7-42C3-8C07-E137655CB92F")]
[MinimumClient(0, 97, ClientLanguage.Invariant)]
public class UpdateCharacterStatsPlugIn097(RemotePlayer player) : IUpdateCharacterStatsPlugIn
{
    /// <inheritdoc />
    public async ValueTask UpdateCharacterStatsAsync()
    {
        if (player is not { Attributes: { } attributes, SelectedCharacter: { } character })
        {
            return;
        }

        var maximumFruitPoints = character.GetMaximumFruitPoints((int)attributes[Stats.Level]).ToShort();
        await player.Connection.SendCharacterInformation097Async(
            player.Position.X,
            player.Position.Y,
            (byte)(character.CurrentMap?.Number ?? 0),
            player.Rotation.ToPacketByte(),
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
            attributes.GetShort(Stats.CurrentAbility),
            attributes.GetShort(Stats.MaximumAbility),
            (uint)player.Money,
            (CharacterHeroState)character.State,
            character.CharacterStatus.Convert(),
            character.UsedFruitPoints.ToShort(),
            maximumFruitPoints,
            attributes.GetShort(Stats.BaseLeadership)).ConfigureAwait(false);
        await player.InvokeViewPlugInAsync<IApplyKeyConfigurationPlugIn>(x => x.ApplyKeyConfigurationAsync()).ConfigureAwait(false);
    }
}
