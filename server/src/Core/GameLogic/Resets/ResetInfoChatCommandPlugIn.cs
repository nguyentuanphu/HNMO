// <copyright file="ResetInfoChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Resets;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Tells a player what the next reset costs and gives.</summary>
[Guid("79F2C2C2-2E4C-4F4B-8A74-4227D1209D27")]
[PlugIn]
[Display(Name = nameof(PlugInResources.ResetInfoChatCommandPlugIn_Name), Description = nameof(PlugInResources.ResetInfoChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(EmptyChatCommandArgs))]
public class ResetInfoChatCommandPlugIn : ChatCommandPlugInBase<EmptyChatCommandArgs>
{
    private const string Command = "/resetinfo";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    protected override ValueTask DoHandleCommandAsync(Player player, EmptyChatCommandArgs arguments)
    {
        if (PlugIns.ResetOptionsPlugIn.Find(player.GameContext) is { } options && options.Configuration?.Tiers.Count > 0)
        {
            var info = options.BuildInfoText(player, forRelife: false);
            player.ShowMessage(() => info);
            return default;
        }

        if (ResetFeaturePlugIn.Find(player.GameContext)?.Configuration is not { } settings)
        {
            player.ShowMessage(() => PlayerMessage.ResetSystemInactive);
            return default;
        }

        if (player.Attributes is not { } attributes)
        {
            player.ShowMessage(() => PlayerMessage.NotEnteredTheGame);
            return default;
        }

        var count = ResetProgressionCalculator.GetNextResetCount((int)attributes[Stats.Resets]);
        if (settings.ResetLimit is > 0 and var limit && count > limit)
        {
            Show(player, () => PlayerMessage.MaximumResetsReached, limit);
            return default;
        }

        var characterPoints = (int)attributes[Stats.PointsPerReset];
        var price = ResetProgressionCalculator.GetRequiredMoney(settings, count, player.GameContext.Configuration.MaximumInventoryMoney);
        var points = ResetProgressionCalculator.GetGrantedPoints(settings, count, characterPoints);
        var total = ResetProgressionCalculator.GetTotalPointsAfterReset(settings, count, characterPoints);
        if (ResetProgressionCalculator.GetRequiredItems(settings, count) is > 0 and var amount)
        {
            Show(player, () => PlayerMessage.NextResetInfoCompactWithItem, count, settings.RequiredLevel, price, settings.RequiredResetItem!.Name, amount, points, total);
        }
        else
        {
            Show(player, () => PlayerMessage.NextResetInfoCompactNoItem, count, settings.RequiredLevel, price, points, total);
        }

        return default;
    }
}
