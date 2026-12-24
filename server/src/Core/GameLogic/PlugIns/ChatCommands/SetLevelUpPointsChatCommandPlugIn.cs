// <copyright file="SetLevelUpPointsChatCommandPlugIn.cs" company="HNMO">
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
using HNMO.GameLogic.Views.Character;

/// <summary>Lets a game master change the free points of a character.</summary>
[Guid("50EF670A-DF7A-4FEE-8E42-7C7A18A68941")]
[PlugIn]
[Display(Name = nameof(PlugInResources.SetLevelUpPointsChatCommandPlugIn_Name), Description = nameof(PlugInResources.SetLevelUpPointsChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(TargetValueChatCommandArgs))]
public class SetLevelUpPointsChatCommandPlugIn : TargetChatCommandPlugInBase<TargetValueChatCommandArgs>, IDisabledByDefault
{
    private const string Command = "/setleveluppoints";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    protected override ValueTask HandleTargetAsync(Player player, Player target, Character character, ItemAwareAttributeSystem attributes, TargetValueChatCommandArgs arguments)
    {
        if (arguments.Amount < 0)
        {
            player.ShowMessage(() => PlayerMessage.InvalidLevelUpPoints);
            return default;
        }

        Show(player, () => PlayerMessage.SetLevelUpPointsResult, arguments.Amount);
        return target.ChangeStoredDataAsync(
            () => character.LevelUpPoints = arguments.Amount,
            () => target.InvokeViewPlugInAsync<IUpdateCharacterStatsPlugIn>(x => x.UpdateCharacterStatsAsync()));
    }
}
