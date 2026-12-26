// <copyright file="UpdateLevelExtendedPlugIn.cs" company="HNMO">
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

/// <summary>Shows extended clients a new level.</summary>
/// <param name="player">The player.</param>
/// <remarks>Unconfirmed: the greatest number of master points is the highest master level.</remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.UpdateLevelExtendedPlugIn_Name), Description = nameof(PlugInResources.UpdateLevelExtendedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("6F358202-6678-4417-9537-D8739AEF78C2")]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class UpdateLevelExtendedPlugIn(RemotePlayer player) : IUpdateLevelPlugIn
{
    /// <inheritdoc />
    public ValueTask UpdateLevelAsync()
    {
        if (player is not { Attributes: { } attributes, SelectedCharacter: { } character })
        {
            return default;
        }

        var maximumFruitPoints = character.GetMaximumFruitPoints((int)attributes[Stats.Level]).ToShort();
        return player.Connection.SendCharacterLevelUpdateExtendedAsync(
            attributes.GetShort(Stats.Level),
            character.LevelUpPoints.ToShort(),
            attributes.GetInteger(Stats.MaximumHealth),
            attributes.GetInteger(Stats.MaximumMana),
            attributes.GetInteger(Stats.MaximumShield),
            attributes.GetInteger(Stats.MaximumAbility),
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

        return player.Connection.SendMasterCharacterLevelUpdateExtendedAsync(
            attributes.GetShort(Stats.MasterLevel),
            attributes.GetShort(Stats.MasterPointsPerLevelUp),
            character.MasterLevelUpPoints.ToShort(),
            player.GameContext.Leveling.Rules.MaximumMasterLevel.ToShort(),
            attributes.GetInteger(Stats.MaximumHealth),
            attributes.GetInteger(Stats.MaximumMana),
            attributes.GetInteger(Stats.MaximumShield),
            attributes.GetInteger(Stats.MaximumAbility));
    }
}
