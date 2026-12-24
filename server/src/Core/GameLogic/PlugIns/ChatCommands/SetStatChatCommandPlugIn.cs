// <copyright file="SetStatChatCommandPlugIn.cs" company="HNMO">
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

/// <summary>Lets a game master change a stat of a character.</summary>
/// <remarks>The free points stay as they are.</remarks>
[Guid("D074E8AB-9D6E-49A4-956F-1F4818188AF1")]
[PlugIn]
[Display(Name = nameof(PlugInResources.SetStatChatCommandPlugIn_Name), Description = nameof(PlugInResources.SetStatChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(TargetStatValueChatCommandArgs))]
public class SetStatChatCommandPlugIn : TargetChatCommandPlugInBase<TargetStatValueChatCommandArgs>, IDisabledByDefault
{
    private const string Command = "/set";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    protected override ValueTask HandleTargetAsync(Player player, Player target, Character character, ItemAwareAttributeSystem attributes, TargetStatValueChatCommandArgs arguments)
    {
        var (name, amount) = (arguments.Stat, arguments.Amount);
        if (StatNames.Find(target, name, out var error) is not { Attribute: { } stat } definition)
        {
            Show(player, error, name);
            return default;
        }

        var maximum = StatNames.GetMaximum(definition);
        if (amount < 0 || amount > maximum)
        {
            Show(player, () => PlayerMessage.InvalidStatValueRange, name, maximum);
            return default;
        }

        return target.ChangeStoredDataAsync(
            () => attributes[stat] = amount,
            async () =>
            {
                await target.InvokeViewPlugInAsync<IUpdateCharacterStatsPlugIn>(x => x.UpdateCharacterStatsAsync()).ConfigureAwait(false);
                Show(player, () => PlayerMessage.SetStatResult, name, amount, character.Name);
            });
    }
}
