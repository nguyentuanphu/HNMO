// <copyright file="UpdateMasterSkillsPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Character;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Views.Character;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows the learned master skills.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.UpdateMasterSkillsPlugIn_Name), Description = nameof(PlugInResources.UpdateMasterSkillsPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("72942FE8-925D-43B0-A908-B814B2BAA1F3")]
public class UpdateMasterSkillsPlugIn(RemotePlayer player) : IUpdateMasterSkillsPlugIn
{
    /// <inheritdoc />
    public ValueTask UpdateMasterSkillsAsync()
    {
        if (player is not { SkillList.Skills: { } all, SelectedCharacter.CharacterClass: { } characterClass })
        {
            return default;
        }

        var skills = all.Where(x => x.Skill?.MasterDefinition is not null)
            .Select(x => (Index: x.Skill!.GetMasterSkillIndex(characterClass), Level: (byte)x.Level, Value: x.CalculateDisplayValue(), Next: x.CalculateNextDisplayValue())).ToList();
        return player.Connection.SendPacketAsync(MasterSkillListRef.GetRequiredSize(skills.Count), data =>
        {
            var packet = new MasterSkillListRef(data) { MasterSkillCount = (uint)skills.Count };
            for (var i = 0; i < skills.Count; i++)
            {
                var entry = packet[i];
                (entry.MasterSkillIndex, entry.Level, entry.DisplayValue, entry.DisplayValueOfNextLevel) = skills[i];
            }
        });
    }
}
