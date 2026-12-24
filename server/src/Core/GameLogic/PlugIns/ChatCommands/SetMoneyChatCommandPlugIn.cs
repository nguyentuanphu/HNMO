// <copyright file="SetMoneyChatCommandPlugIn.cs" company="HNMO">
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

/// <summary>Lets a game master change the money of a character.</summary>
[Guid("00AA4F0E-911D-49FE-8D88-114C7496D383")]
[PlugIn]
[Display(Name = nameof(PlugInResources.SetMoneyChatCommandPlugIn_Name), Description = nameof(PlugInResources.SetMoneyChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(TargetValueChatCommandArgs))]
public class SetMoneyChatCommandPlugIn : TargetChatCommandPlugInBase<TargetValueChatCommandArgs>, IDisabledByDefault
{
    private const string Command = "/setmoney";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    protected override ValueTask HandleTargetAsync(Player player, Player target, Character character, ItemAwareAttributeSystem attributes, TargetValueChatCommandArgs arguments)
    {
        if (arguments.Amount < 0 || arguments.Amount > target.MaximumMoney)
        {
            Show(player, () => PlayerMessage.InvalidMoneyAmount, target.MaximumMoney);
            return default;
        }

        return target.ChangeStoredDataAsync(
            () => target.TryAddMoney(arguments.Amount - target.Money),
            () =>
            {
                Show(player, () => PlayerMessage.SetMoneyResult, arguments.Amount);
                return default;
            });
    }
}
