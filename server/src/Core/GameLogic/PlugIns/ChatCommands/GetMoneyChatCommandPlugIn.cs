// <copyright file="GetMoneyChatCommandPlugIn.cs" company="HNMO">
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

/// <summary>Shows the money of a character to a game master.</summary>
[Guid("207F5872-33AB-4764-B67F-95AB7C6313E3")]
[PlugIn]
[Display(Name = nameof(PlugInResources.GetMoneyChatCommandPlugIn_Name), Description = nameof(PlugInResources.GetMoneyChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(TargetChatCommandArgs))]
public class GetMoneyChatCommandPlugIn : TargetChatCommandPlugInBase<TargetChatCommandArgs>, IDisabledByDefault
{
    private const string Command = "/getmoney";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    protected override ValueTask HandleTargetAsync(Player player, Player target, Character character, ItemAwareAttributeSystem attributes, TargetChatCommandArgs arguments)
    {
        Show(player, () => PlayerMessage.MoneyInfo, character.Name, target.Money);
        return default;
    }
}
