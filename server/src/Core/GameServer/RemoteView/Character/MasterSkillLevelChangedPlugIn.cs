// <copyright file="MasterSkillLevelChangedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Character;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Views.Character;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows the new level of a master skill.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.MasterSkillLevelChangedPlugIn_Name), Description = nameof(PlugInResources.MasterSkillLevelChangedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("0EBA687E-C7AF-421E-8E1E-921FCF31C027")]
public class MasterSkillLevelChangedPlugIn(RemotePlayer player) : IMasterSkillLevelChangedPlugIn
{
    /// <inheritdoc />
    public ValueTask MasterSkillLevelChangedAsync(SkillEntry learnedSkill)
        => learnedSkill.Skill is { } skill && player.SelectedCharacter is { CharacterClass: { } characterClass } character
            ? player.Connection.SendMasterSkillLevelUpdateAsync(
                true,
                character.MasterLevelUpPoints.ToShort(),
                skill.GetMasterSkillIndex(characterClass),
                (ushort)skill.Number,
                (byte)learnedSkill.Level,
                learnedSkill.CalculateDisplayValue(),
                learnedSkill.CalculateNextDisplayValue())
            : default;
}
