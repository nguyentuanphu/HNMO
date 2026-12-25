// <copyright file="ResetInfoChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Resets;

using System.Runtime.InteropServices;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.ResetOptions;
using HNMO.PlugIns;

/// <summary>
/// A chat command plugin which shows reset costs and rewards.
/// </summary>
[Guid("79F2C2C2-2E4C-4F4B-8A74-4227D1209D27")]
[PlugIn]
[Display(Name = nameof(PlugInResources.ResetInfoChatCommandPlugIn_Name), Description = nameof(PlugInResources.ResetInfoChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command)]
public class ResetInfoChatCommandPlugIn : IChatCommandPlugIn
{
    private const string Command = "/resetinfo";

    /// <inheritdoc />
    public string Key => Command;

    /// <inheritdoc />
    public CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    public async ValueTask HandleCommandAsync(Player player, string command)
    {
        if (ResetOptionsPlugIn.Get(player.GameContext) is { } options)
        {
            // HNMO's reset options are on: /reset follows them, so the info has to come from them, too.
            await options.InfoAsync(player).ConfigureAwait(false);
            return;
        }

        var configuration = player.GameContext.FeaturePlugIns.GetPlugIn<ResetFeaturePlugIn>()?.Configuration;
        if (configuration is null)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.ResetSystemInactive)).ConfigureAwait(false);
            return;
        }

        if (player.Attributes is null || player.SelectedCharacter is null)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.NotEnteredTheGame)).ConfigureAwait(false);
            return;
        }

        var requiredLevel = ResetLevel.Limit(configuration.RequiredLevel, player.GameContext.Configuration.MaximumLevel);
        var progression = ResetProgressionCalculator.Calculate(
            (int)player.Attributes[Stats.Resets],
            (int)player.Attributes[Stats.PointsPerReset],
            configuration,
            player.GameContext.Configuration.MaximumInventoryMoney);
        if (progression.RequiredItemAmount > 0 && configuration.RequiredResetItem is { Name: { } itemName })
        {
            await player.ShowLocalizedBlueMessageAsync(
                    nameof(PlayerMessage.NextResetInfoCompactWithItem),
                    progression.NextResetCount,
                    requiredLevel,
                    progression.RequiredZen,
                    itemName,
                    progression.RequiredItemAmount,
                    progression.PointsForReset,
                    progression.TotalPointsAfterReset)
                .ConfigureAwait(false);
            return;
        }

        await player.ShowLocalizedBlueMessageAsync(
                nameof(PlayerMessage.NextResetInfoCompactNoItem),
                progression.NextResetCount,
                requiredLevel,
                progression.RequiredZen,
                progression.PointsForReset,
                progression.TotalPointsAfterReset)
            .ConfigureAwait(false);
    }
}
