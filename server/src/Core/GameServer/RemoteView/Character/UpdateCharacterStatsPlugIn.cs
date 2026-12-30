// <copyright file="UpdateCharacterStatsPlugIn.cs" company="HNMO">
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

/// <summary>Shows the whole state of the own character.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.UpdateCharacterStatsPlugIn_Name), Description = nameof(PlugInResources.UpdateCharacterStatsPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("6EB967C2-B5A2-4510-9D88-5ECCC963A6EA")]
[MinimumClient(5, 0, ClientLanguage.Invariant)]
public class UpdateCharacterStatsPlugIn(RemotePlayer player) : IUpdateCharacterStatsPlugIn
{
    /// <inheritdoc />
    public async ValueTask UpdateCharacterStatsAsync()
    {
        if (player is not { Attributes: { } attributes, SelectedCharacter: { } character })
        {
            return;
        }

        var maximumFruitPoints = character.GetMaximumFruitPoints((int)attributes[Stats.Level]).ToShort();
        await player.Connection.SendCharacterInformationAsync(
            player.Position.X,
            player.Position.Y,
            (byte)(character.CurrentMap?.Number ?? 0),
            (ulong)character.Experience,
            (ulong)player.GameContext.Leveling.GetExperienceOfNextLevel((int)attributes[Stats.Level]),
            character.LevelUpPoints.ToShort(),
            attributes.GetShort(Stats.BaseStrength),
            attributes.GetShort(Stats.BaseAgility),
            attributes.GetShort(Stats.BaseVitality),
            attributes.GetShort(Stats.BaseEnergy),
            attributes.GetDisplayHealthShort(Stats.CurrentHealth),
            attributes.GetShort(Stats.MaximumHealth),
            attributes.GetShort(Stats.CurrentMana),
            attributes.GetShort(Stats.MaximumMana),
            attributes.GetShort(Stats.CurrentShield),
            attributes.GetShort(Stats.MaximumShield),
            attributes.GetShort(Stats.CurrentAbility),
            attributes.GetShort(Stats.MaximumAbility),
            (uint)player.Money,
            (CharacterHeroState)character.State,
            character.CharacterStatus.Convert(),
            character.UsedFruitPoints.ToShort(),
            maximumFruitPoints,
            attributes.GetShort(Stats.BaseLeadership),
            character.UsedNegFruitPoints.ToShort(),
            maximumFruitPoints,
            (byte)character.InventoryExtensions,
            player.Rotation.ToPacketByte()).ConfigureAwait(false);
        if (character.CharacterClass?.IsMasterClass is true)
        {
            await player.InvokeViewPlugInAsync<IUpdateMasterStatsPlugIn>(x => x.SendMasterStatsAsync()).ConfigureAwait(false);
        }
    }
}
