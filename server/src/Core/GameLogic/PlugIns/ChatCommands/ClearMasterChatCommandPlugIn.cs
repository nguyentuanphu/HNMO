// <copyright file="ClearMasterChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.PlugIns.JewelBank;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Resets;
using HNMO.GameLogic.Seasons;
using HNMO.GameLogic.Views.Character;
using Microsoft.Extensions.Logging;

/// <summary>Handles <c>/clearmaster</c> to reset learned master skills and refund spent points atomically with fees.</summary>
[Guid("517f47da-8c31-428c-9f60-44a39b7e32c4")]
[PlugIn]
[Display(Name = nameof(PlugInResources.ClearMasterChatCommandPlugIn_Name), Description = nameof(PlugInResources.ClearMasterChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(EmptyChatCommandArgs))]
public class ClearMasterChatCommandPlugIn : ChatCommandPlugInBase<EmptyChatCommandArgs>
{
    private const string Command = "/clearmaster";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <summary>Executes master skill clearing with exact check ordering and persistence rollback/sign-out semantics.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    internal static ValueTask ExecuteAsync(Player player) => player.RunPersistenceExclusiveAsync(async () =>
    {
        if (!ResetSteps.IsFree(player) || player.DuelRoom is not null)
        {
            player.ShowMessage(() => player.GetText(
                "Close open trade, NPC windows, and finish any duel before using /clearmaster.",
                "Hãy đóng giao dịch, cửa sổ NPC và kết thúc đấu tay đôi trước khi dùng /clearmaster."));
            return;
        }

        if (player.SavesDisabled)
        {
            player.ShowMessage(() => player.GetText(
                "Your previous save is still being checked. Please try again after reconnecting.",
                "Lần lưu trước đang được kiểm tra. Vui lòng đăng nhập lại trước khi thử lại."));
            return;
        }

        if (JewelBankPlugIn.Find(player.GameContext)?.Configuration?.ClosingMode is true)
        {
            player.ShowMessage(() => player.GetText(
                "Master skill reset is closed while the Jewel Bank is closing.",
                "Chức năng tẩy điểm Master tạm ngưng khi Ngân hàng Ngọc đang đóng."));
            return;
        }

        if (player.SelectedCharacter is not { } character || player.Account is not { } account || player.SkillList is not { } skills)
        {
            player.ShowMessage(() => PlayerMessage.NotEnteredTheGame);
            return;
        }

        var settings = player.GameContext.ClearMasterRules.GetSettings(player.GameContext);
        if (!settings.AllowClearMasterSkills)
        {
            player.ShowMessage(() => player.GetText("Clearing master skills is disabled.", "Chức năng tẩy điểm Master đang tắt."));
            return;
        }

        var masterEntries = character.LearnedSkills.Where(s => s.Skill?.MasterDefinition is not null && s.Level > 0).ToList();
        var spentPoints = masterEntries.Sum(s => s.Level);
        if (spentPoints <= 0)
        {
            player.ShowMessage(() => player.GetText("You have no spent master skill points to refund.", "Bạn chưa cộng điểm kỹ năng Master nào để hoàn lại."));
            return;
        }

        var zenCost = Math.Max(0, settings.ClearMasterZen);
        if (zenCost > 0 && player.Money < zenCost)
        {
            player.ShowMessage(() => player.GetText($"You need {zenCost:N0} Zen to clear master skills.", $"Bạn cần {zenCost:N0} Zen để tẩy điểm Master."));
            return;
        }

        var coinCost = SeasonRegistry.Get(player.GameContext.Realm).SupportsCashShop ? Math.Max(0, settings.ClearMasterCoins) : 0;
        if (coinCost > 0 && account.GetCoins(settings.ClearMasterCoinType) < coinCost)
        {
            player.ShowMessage(() => player.GetText($"You need {coinCost} {settings.ClearMasterCoinType} to clear master skills.", $"Bạn cần {coinCost} {settings.ClearMasterCoinType} để tẩy điểm Master."));
            return;
        }

        if (zenCost > 0 && !player.TryRemoveMoney(zenCost))
        {
            player.ShowMessage(() => player.GetText($"You need {zenCost:N0} Zen to clear master skills.", $"Bạn cần {zenCost:N0} Zen để tẩy điểm Master."));
            return;
        }

        CashShopCoinGrant? receipt = null;
        var actualCoinChange = 0;
        if (coinCost > 0)
        {
            if (!account.TryChangeCoins(settings.ClearMasterCoinType, -coinCost, out actualCoinChange))
            {
                if (zenCost > 0)
                {
                    player.TryAddMoney(zenCost);
                }

                player.ShowMessage(() => player.GetText($"You need {coinCost} {settings.ClearMasterCoinType} to clear master skills.", $"Bạn cần {coinCost} {settings.ClearMasterCoinType} để tẩy điểm Master."));
                return;
            }

            receipt = CashShopBalanceReceipt.Record(
                player.PersistenceContext,
                account,
                (settings.ClearMasterCoinType, actualCoinChange),
                CashShopBalanceReason.ClearMaster,
                null,
                player.GameContext.Clock.UtcNow);
        }

        var removedEntries = character.LearnedSkills.Where(s => s.Skill?.MasterDefinition is not null).ToList();
        var removed = ((SkillList)skills).RemoveLearnedMasterSkills();
        foreach (var entry in removedEntries)
        {
            await player.PersistenceContext.DeleteAsync(entry).ConfigureAwait(false);
        }

        var refunded = removed.Sum(x => x.Level);
        character.MasterLevelUpPoints += refunded;

        var saved = await player.TrySaveProgressAsync().ConfigureAwait(false);
        if (saved is true)
        {
            await player.InvokeViewPlugInAsync<ISkillListViewPlugIn>(x => x.UpdateSkillListAsync()).ConfigureAwait(false);
            await player.InvokeViewPlugInAsync<IUpdateMasterSkillsPlugIn>(x => x.UpdateMasterSkillsAsync()).ConfigureAwait(false);
            await player.InvokeViewPlugInAsync<IUpdateCharacterStatsPlugIn>(x => x.UpdateCharacterStatsAsync()).ConfigureAwait(false);
            player.ShowMessage(() => player.GetText(
                $"Cleared master skills and refunded {refunded} Master points.",
                $"Đã xóa kỹ năng Master và hoàn lại {refunded} điểm Master."));
            return;
        }

        if (saved is false)
        {
            character.MasterLevelUpPoints = Math.Max(0, character.MasterLevelUpPoints - refunded);
            foreach (var (skillDef, lvl) in removed)
            {
                skills.Learn(skillDef, lvl);
            }

            if (receipt is not null)
            {
                await CashShopBalanceReceipt.RemoveAsync(player.PersistenceContext, receipt).ConfigureAwait(false);
                player.GiveCoinsBack(settings.ClearMasterCoinType, -actualCoinChange, CashShopBalanceReason.ClearMaster);
            }

            if (zenCost > 0)
            {
                player.TryAddMoney(zenCost);
            }

            player.ShowMessage(() => player.GetText("Could not save changes; all fees and master skills were restored.", "Lưu dữ liệu thất bại; chi phí và kỹ năng Master đã được hoàn lại."));
            return;
        }

        // Unclear save outcome: leave nothing restored, mark saves disabled/uncertain, and disconnect without a second save.
        player.Logger.LogWarning("Save state unclear after /clearmaster for {Character}; disconnecting without second save.", character.Name);
        await player.LeaveIfUnknownAsync(null).ConfigureAwait(false);
        await player.DisconnectAsync().ConfigureAwait(false);
    });

    /// <inheritdoc />
    protected override ValueTask DoHandleCommandAsync(Player player, EmptyChatCommandArgs arguments)
        => ExecuteAsync(player);
}
