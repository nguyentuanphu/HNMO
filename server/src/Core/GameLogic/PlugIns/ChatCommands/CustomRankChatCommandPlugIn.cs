// <copyright file="CustomRankChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Handles <c>/title</c> to view unlocked titles or pick the active custom title.</summary>
[Guid("E2F4A891-5B7C-4D32-9E10-7A3B2C8D5F19")]
[PlugIn]
[Display(Name = nameof(PlugInResources.CustomRankChatCommandPlugIn_Name), Description = nameof(PlugInResources.CustomRankChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(CustomRankChatCommandArgs))]
public class CustomRankChatCommandPlugIn : ChatCommandPlugInBase<CustomRankChatCommandArgs>
{
    private const string Command = "/title";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player player, CustomRankChatCommandArgs arguments)
    {
        if (CustomRanksPlugIn.Find(player.GameContext) is not { } plugIn || !(plugIn.Configuration ??= new()).Enabled)
        {
            player.ShowMessage(() => player.GetText("Custom titles are disabled.", "Danh hiệu tùy chỉnh đang tắt."));
            return;
        }

        var target = arguments.RankId?.Trim();
        if (string.IsNullOrEmpty(target) || string.Equals(target, "list", StringComparison.OrdinalIgnoreCase))
        {
            var unlocked = plugIn.GetUnlockedRanks(player);
            var active = plugIn.GetActiveRank(player);
            var activeText = active is not null ? player.GetText(active.TitleEn, active.TitleVi) : player.GetText("None", "Chưa có");
            var listText = unlocked.Count == 0
                ? player.GetText("No custom titles unlocked yet.", "Bạn chưa mở khóa danh hiệu nào.")
                : string.Join(", ", unlocked.Select(t => $"{t.Id} ({player.GetText(t.TitleEn, t.TitleVi)})"));

            await plugIn.SendStateAsync(player, requested: true).ConfigureAwait(false);
            player.ShowMessage(() => player.GetText(
                $"Active title: {activeText}. Unlocked: {listText}. Use /title <id|auto>.",
                $"Danh hiệu hiện tại: {activeText}. Đã mở: {listText}. Dùng /title <id|auto>."));
            return;
        }

        var (_, message) = await plugIn.SelectRankAsync(player, target).ConfigureAwait(false);
        player.ShowMessage(() => message);
    }
}
