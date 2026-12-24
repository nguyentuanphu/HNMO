// <copyright file="SetMasterLevelUpPointsChatCommandPlugIn.cs" company="HNMO">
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

/// <summary>Lets a game master change the free master points of a character.</summary>
[Guid("69AC0B9E-1063-448E-ABD6-C5837A1E8A4B")]
[PlugIn]
[Display(Name = nameof(PlugInResources.SetMasterLevelUpPointsChatCommandPlugIn_Name), Description = nameof(PlugInResources.SetMasterLevelUpPointsChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(TargetValueChatCommandArgs))]
public class SetMasterLevelUpPointsChatCommandPlugIn : TargetChatCommandPlugInBase<TargetValueChatCommandArgs>, IDisabledByDefault
{
    private const string Command = "/setmasterleveluppoints";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    protected override ValueTask HandleTargetAsync(Player player, Player target, Character character, ItemAwareAttributeSystem attributes, TargetValueChatCommandArgs arguments)
    {
        if (arguments.Amount < 0)
        {
            player.ShowMessage(() => PlayerMessage.InvalidMasterLevelUpPoints);
            return default;
        }

        Show(player, () => PlayerMessage.SetMasterLevelUpPointsResult, arguments.Amount);
        return target.ChangeStoredDataAsync(
            () => character.MasterLevelUpPoints = arguments.Amount,
            () => target.InvokeViewPlugInAsync<IUpdateMasterStatsPlugIn>(x => x.SendMasterStatsAsync()));
    }
}
