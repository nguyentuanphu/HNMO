// <copyright file="SetLevelChatCommandPlugIn.cs" company="HNMO">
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

/// <summary>Lets a game master change the level of a character.</summary>
[Guid("4BE779C9-E6B6-47F2-BC23-2E71D82A6C1D")]
[PlugIn]
[Display(Name = nameof(PlugInResources.SetLevelChatCommandPlugIn_Name), Description = nameof(PlugInResources.SetLevelChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(TargetValueChatCommandArgs))]
public class SetLevelChatCommandPlugIn : TargetChatCommandPlugInBase<TargetValueChatCommandArgs>, IDisabledByDefault
{
    private const string Command = "/setlevel";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    protected override ValueTask HandleTargetAsync(Player player, Player target, Character character, ItemAwareAttributeSystem attributes, TargetValueChatCommandArgs arguments)
    {
        var maximum = player.GameContext.Leveling.Rules.MaximumLevel;
        if (arguments.Amount < 1 || arguments.Amount > maximum)
        {
            Show(player, () => PlayerMessage.InvalidCharacterLevel, maximum);
            return default;
        }

        Show(player, () => PlayerMessage.SetLevelResult, arguments.Amount);
        return target.SetLevelAsync(arguments.Amount, isMaster: false);
    }
}
