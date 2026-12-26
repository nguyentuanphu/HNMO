// <copyright file="UpdateLevelPlugIn.cs" company="HNMO">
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

/// <summary>Shows a new level.</summary>
/// <param name="player">The player.</param>
/// <remarks>Unconfirmed: the greatest number of master points is the highest master level.</remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.UpdateLevelPlugIn_Name), Description = nameof(PlugInResources.UpdateLevelPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("1FF3709E-D99B-4C00-B926-EFCE281B3997")]
public class UpdateLevelPlugIn(RemotePlayer player) : IUpdateLevelPlugIn
{
    /// <inheritdoc />
    public ValueTask UpdateLevelAsync()
    {
        if (player is not { Attributes: { } attributes, SelectedCharacter: { } character })
        {
            return default;
        }

        var maximumFruitPoints = character.GetMaximumFruitPoints((int)attributes[Stats.Level]).ToShort();
        return player.Connection.SendCharacterLevelUpdateAsync(
            attributes.GetShort(Stats.Level),
            character.LevelUpPoints.ToShort(),
            attributes.GetShort(Stats.MaximumHealth),
            attributes.GetShort(Stats.MaximumMana),
            attributes.GetShort(Stats.MaximumShield),
            attributes.GetShort(Stats.MaximumAbility),
            character.UsedFruitPoints.ToShort(),
            maximumFruitPoints,
            character.UsedNegFruitPoints.ToShort(),
            maximumFruitPoints);
    }

    /// <inheritdoc />
    public ValueTask UpdateMasterLevelAsync()
    {
        if (player is not { Attributes: { } attributes, SelectedCharacter: { } character })
        {
            return default;
        }

        return player.Connection.SendMasterCharacterLevelUpdateAsync(
            attributes.GetShort(Stats.MasterLevel),
            attributes.GetShort(Stats.MasterPointsPerLevelUp),
            character.MasterLevelUpPoints.ToShort(),
            player.GameContext.Leveling.Rules.MaximumMasterLevel.ToShort(),
            attributes.GetShort(Stats.MaximumHealth),
            attributes.GetShort(Stats.MaximumMana),
            attributes.GetShort(Stats.MaximumShield),
            attributes.GetShort(Stats.MaximumAbility));
    }
}
