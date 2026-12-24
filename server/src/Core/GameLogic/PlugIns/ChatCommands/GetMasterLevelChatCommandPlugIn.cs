// <copyright file="GetMasterLevelChatCommandPlugIn.cs" company="HNMO">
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

/// <summary>Shows the master level of a character to a game master.</summary>
[Guid("4CED4BF8-9D91-47F9-82DE-51E2646F77C8")]
[PlugIn]
[Display(Name = nameof(PlugInResources.GetMasterLevelChatCommandPlugIn_Name), Description = nameof(PlugInResources.GetMasterLevelChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(TargetChatCommandArgs))]
public class GetMasterLevelChatCommandPlugIn : TargetChatCommandPlugInBase<TargetChatCommandArgs>, IDisabledByDefault
{
    private const string Command = "/getmasterlevel";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    protected override ValueTask HandleTargetAsync(Player player, Player target, Character character, ItemAwareAttributeSystem attributes, TargetChatCommandArgs arguments)
    {
        Show(player, () => PlayerMessage.MasterLevelInfo, character.Name, (int)attributes[Stats.MasterLevel]);
        return default;
    }
}
