// <copyright file="SetResetsChatCommandPlugIn.cs" company="HNMO">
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
using HNMO.GameLogic.Resets;
using HNMO.GameLogic.Views.Character;

/// <summary>Lets a game master change the number of resets of a character.</summary>
[Guid("47A8644C-B6C5-439E-BAB0-C1A7AE72691C")]
[PlugIn]
[Display(Name = nameof(PlugInResources.SetResetsChatCommandPlugIn_Name), Description = nameof(PlugInResources.SetResetsChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(TargetValueChatCommandArgs))]
public class SetResetsChatCommandPlugIn : TargetChatCommandPlugInBase<TargetValueChatCommandArgs>, IDisabledByDefault
{
    private const string Command = "/setresets";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    protected override ValueTask HandleTargetAsync(Player player, Player target, Character character, ItemAwareAttributeSystem attributes, TargetValueChatCommandArgs arguments)
    {
        var options = ResetOptionsPlugIn.Find(player.GameContext)?.Configuration;
        var settings = ResetFeaturePlugIn.Find(player.GameContext)?.Configuration;
        if (options is null && settings is null)
        {
            player.ShowMessage(() => PlayerMessage.ResetSystemInactive);
            return default;
        }

        var limit = options is not null
            ? (options.MaximumResets > 0 ? options.MaximumResets : 0)
            : (settings?.ResetLimit ?? 0);
        if (limit > 0 && (arguments.Amount < 0 || arguments.Amount > limit))
        {
            Show(player, () => PlayerMessage.InvalidResetsWithLimits, limit);
            return default;
        }

        if (arguments.Amount < 0)
        {
            player.ShowMessage(() => PlayerMessage.InvalidResetsAmount);
            return default;
        }

        return target.ChangeStoredDataAsync(
            () => ResetSteps.SetCount(target, character, arguments.Amount),
            async () =>
            {
                await target.InvokeViewPlugInAsync<IUpdateCharacterStatsPlugIn>(x => x.UpdateCharacterStatsAsync()).ConfigureAwait(false);
                Show(player, () => PlayerMessage.SetResetsResult, arguments.Amount);
            });
    }
}
