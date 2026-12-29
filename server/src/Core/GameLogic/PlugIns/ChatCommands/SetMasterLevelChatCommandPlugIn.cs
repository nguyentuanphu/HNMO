// <copyright file="SetMasterLevelChatCommandPlugIn.cs" company="HNMO">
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

/// <summary>Lets a game master change the master level of a character.</summary>
[Guid("E401CA16-7827-495B-9DD0-EABDFF39901E")]
[PlugIn]
[Display(Name = nameof(PlugInResources.SetMasterLevelChatCommandPlugIn_Name), Description = nameof(PlugInResources.SetMasterLevelChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(TargetValueChatCommandArgs))]
public class SetMasterLevelChatCommandPlugIn : TargetChatCommandPlugInBase<TargetValueChatCommandArgs>, IDisabledByDefault
{
    private const string Command = "/setmasterlevel";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    protected override ValueTask HandleTargetAsync(Player player, Player target, Character character, ItemAwareAttributeSystem attributes, TargetValueChatCommandArgs arguments)
    {
        var maximum = Seasons.SeasonRegistry.Get(target.GameContext.Realm).SupportsMasterSkills
            ? SeasonNineSystemsPlugIn.GetEffectiveMasterLevelCap(target, player.GameContext.Leveling.Rules.MaximumMasterLevel)
            : 0;
        if (arguments.Amount < 1 || arguments.Amount > maximum)
        {
            Show(player, () => PlayerMessage.InvalidCharacterLevel, maximum);
            return default;
        }

        Show(player, () => PlayerMessage.SetMasterLevelResult, arguments.Amount);
        return target.SetLevelAsync(arguments.Amount, isMaster: true);
    }
}
