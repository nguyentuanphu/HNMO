// <copyright file="GetMasterLevelUpPointsChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Shows the free master points of a character to a game master.</summary>
[Guid("8ACCF267-F5F3-4003-B4C3-536ACCB5181D")]
[PlugIn]
[Display(Name = nameof(PlugInResources.GetMasterLevelUpPointsChatCommandPlugIn_Name), Description = nameof(PlugInResources.GetMasterLevelUpPointsChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(TargetChatCommandArgs))]
public class GetMasterLevelUpPointsChatCommandPlugIn : TargetChatCommandPlugInBase<TargetChatCommandArgs>, IDisabledByDefault
{
    private const string Command = "/getmasterleveluppoints";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    protected override ValueTask HandleTargetAsync(Player player, Player target, Character character, ItemAwareAttributeSystem attributes, TargetChatCommandArgs arguments)
    {
        Show(player, () => PlayerMessage.MasterLevelUpPointsInfo, character.Name, character.MasterLevelUpPoints);
        return default;
    }
}
