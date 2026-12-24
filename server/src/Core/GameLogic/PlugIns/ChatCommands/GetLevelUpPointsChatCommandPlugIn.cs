// <copyright file="GetLevelUpPointsChatCommandPlugIn.cs" company="HNMO">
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

/// <summary>Shows the free points of a character to a game master.</summary>
[Guid("E4D65354-CCD2-4960-BDCA-D4582A57BBCB")]
[PlugIn]
[Display(Name = nameof(PlugInResources.GetLevelUpPointsChatCommandPlugIn_Name), Description = nameof(PlugInResources.GetLevelUpPointsChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(TargetChatCommandArgs))]
public class GetLevelUpPointsChatCommandPlugIn : TargetChatCommandPlugInBase<TargetChatCommandArgs>, IDisabledByDefault
{
    private const string Command = "/getleveluppoints";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    protected override ValueTask HandleTargetAsync(Player player, Player target, Character character, ItemAwareAttributeSystem attributes, TargetChatCommandArgs arguments)
    {
        Show(player, () => PlayerMessage.LevelUpPointsInfo, character.Name, character.LevelUpPoints);
        return default;
    }
}
