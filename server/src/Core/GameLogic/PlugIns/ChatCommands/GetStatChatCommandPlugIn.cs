// <copyright file="GetStatChatCommandPlugIn.cs" company="HNMO">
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

/// <summary>Shows a stat of a character to a game master.</summary>
[Guid("F8CACA47-D486-45AE-814F-C6218AD87652")]
[PlugIn]
[Display(Name = nameof(PlugInResources.GetStatChatCommandPlugIn_Name), Description = nameof(PlugInResources.GetStatChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(TargetStatChatCommandArgs))]
public class GetStatChatCommandPlugIn : TargetChatCommandPlugInBase<TargetStatChatCommandArgs>, IDisabledByDefault
{
    private const string Command = "/get";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    protected override ValueTask HandleTargetAsync(Player player, Player target, Character character, ItemAwareAttributeSystem attributes, TargetStatChatCommandArgs arguments)
    {
        if (StatNames.Find(target, arguments.Stat, out var error) is { Attribute: { } stat })
        {
            Show(player, () => PlayerMessage.StatPointInfo, character.Name, (int)attributes[stat]);
        }
        else
        {
            Show(player, error, arguments.Stat);
        }

        return default;
    }
}
