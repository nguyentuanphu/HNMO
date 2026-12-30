// <copyright file="UpdateCharacterStatsExtendedPlugIn.cs" company="HNMO">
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

/// <summary>Shows extended clients the whole state of the own character.</summary>
/// <param name="player">The player.</param>
/// <remarks>Unconfirmed: the greatest attack speed is the one of the attribute.</remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.UpdateCharacterStatsExtendedPlugIn_Name), Description = nameof(PlugInResources.UpdateCharacterStatsExtendedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("851C4579-FB3D-454C-A238-217542E8E6B8")]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class UpdateCharacterStatsExtendedPlugIn(RemotePlayer player) : IUpdateCharacterStatsPlugIn
{
    /// <inheritdoc />
    public async ValueTask UpdateCharacterStatsAsync()
    {
        if (player is not { Attributes: { } attributes, SelectedCharacter: { } character })
        {
            return;
        }

        var maximumFruitPoints = character.GetMaximumFruitPoints((int)attributes[Stats.Level]).ToShort();
        await player.Connection.SendCharacterInformationExtendedAsync(
            player.Position.X,
            player.Position.Y,
            (ushort)(character.CurrentMap?.Number ?? 0),
            (ulong)character.Experience,
            (ulong)player.GameContext.Leveling.GetExperienceOfNextLevel((int)attributes[Stats.Level]),
            character.LevelUpPoints.ToShort(),
            attributes.GetShort(Stats.BaseStrength),
            attributes.GetShort(Stats.BaseAgility),
            attributes.GetShort(Stats.BaseVitality),
            attributes.GetShort(Stats.BaseEnergy),
            attributes.GetShort(Stats.BaseLeadership),
            attributes.GetDisplayHealthInteger(Stats.CurrentHealth),
            attributes.GetInteger(Stats.MaximumHealth),
            attributes.GetInteger(Stats.CurrentMana),
            attributes.GetInteger(Stats.MaximumMana),
            attributes.GetInteger(Stats.CurrentShield),
            attributes.GetInteger(Stats.MaximumShield),
            attributes.GetInteger(Stats.CurrentAbility),
            attributes.GetInteger(Stats.MaximumAbility),
            (uint)player.Money,
            (CharacterHeroState)character.State,
            character.CharacterStatus.Convert(),
            character.UsedFruitPoints.ToShort(),
            maximumFruitPoints,
            character.UsedNegFruitPoints.ToShort(),
            maximumFruitPoints,
            attributes.GetShort(Stats.AttackSpeed),
            attributes.GetShort(Stats.MagicSpeed),
            (Stats.AttackSpeed.MaximumValue ?? ushort.MaxValue).ToUInt16Clamped(),
            (byte)character.InventoryExtensions,
            attributes.GetShort(Stats.Resets),
            character.CurrentMap?.Discriminator is >= 0 and <= byte.MaxValue and var discriminator ? (byte)discriminator : (byte)0).ConfigureAwait(false);
        if (character.CharacterClass?.IsMasterClass is true)
        {
            await player.InvokeViewPlugInAsync<IUpdateMasterStatsPlugIn>(x => x.SendMasterStatsAsync()).ConfigureAwait(false);
        }
    }
}
