// <copyright file="DupChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Globalization;
using System.Runtime.InteropServices;
using HNMO.GameLogic.FunMode;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.Interfaces;
using HNMO.PlugIns;

/// <summary>
/// GM-only <c>/dup</c> command wired to <see cref="FunLuckyModeService.TryGmDup"/>.
/// Creates <c>[Fun/Clone]</c> copies in the GM's own bag and saves in the GM's save turn.
/// </summary>
[Guid("7F3A1D29-8C4E-4B11-9D02-5E8F6A1B2C34")]
[PlugIn]
[Display(Name = nameof(PlugInResources.DupChatCommandPlugIn_Name), Description = nameof(PlugInResources.DupChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(DupChatCommandArgs), CharacterStatus.GameMaster)]
public class DupChatCommandPlugIn : ChatCommandPlugInBase<DupChatCommandArgs>
{
    private const string Command = "/dup";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.GameMaster;

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player gameMaster, DupChatCommandArgs arguments)
    {
        if (gameMaster.CurrentMap is null)
        {
            return;
        }

        var isVi = gameMaster.Culture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);
        var seasonKey = HnmoSeasonInstance.Current;
        var funCfg = LiveReload.QuirksAndFunSettingsStore.Load().FunLucky;
        var policy = DeveloperHub.EvaluateFeaturePolicy();
        var isAuthorized = (gameMaster.SelectedCharacter?.CharacterStatus ?? CharacterStatus.Normal) >= CharacterStatus.GameMaster;

        var sourceItem = ResolveTargetItem(gameMaster, arguments.Slot);
        if (sourceItem is null)
        {
            await gameMaster.ShowBlueMessageAsync(isVi
                ? $"{Command}: không tìm thấy vật phẩm để nhân bản."
                : $"{Command}: no source item found in your bag.").ConfigureAwait(false);
            return;
        }

        var count = arguments.Count <= 0 ? 1 : arguments.Count;
        var gmActor = FunLuckyModeService.ResolveAccountCapKey(gameMaster);
        var reservedDate = FunLuckyModeService.Default.GetCurrentLocalDate();
        var result = FunLuckyModeService.Default.TryGmDup(
            seasonKey,
            policy,
            funCfg,
            isAuthorized,
            gmActor,
            sourceItem,
            count,
            reserveCap: true);

        if (!result.Succeeded || result.ClonedItems.Count == 0)
        {
            var reason = FormatFailureMessage(result.ReasonCode, result.RemainingDailyCap, isVi);
            await gameMaster.ShowBlueMessageAsync(reason).ConfigureAwait(false);
            return;
        }

        var consumedSlots = 0;
        foreach (var clone in result.ClonedItems)
        {
            var outcome = await FunLuckyModeService.TryAddFunCloneToInventoryAndSaveOutcomeAsync(gameMaster, clone).ConfigureAwait(false);
            if (outcome == FunCloneSaveOutcome.Saved)
            {
                consumedSlots++;
            }
            else if (outcome == FunCloneSaveOutcome.UncertainSaveFailure)
            {
                // Keep the reserved slot for this uncertain clone so a lost answer after a real commit never refunds the daily cap.
                consumedSlots++;
                break;
            }
            else
            {
                // CertainNotSaved (bag full / backup conflict / persistence conflict): safe to refund this slot and any remaining ones.
                break;
            }
        }

        var certainUnused = result.ClonedItems.Count - consumedSlots;
        if (certainUnused > 0)
        {
            FunLuckyModeService.Default.ReleaseGmDupCount(gmActor, certainUnused, reservedDate);
        }
    }

    private static Item? ResolveTargetItem(Player player, string? slotArg)
    {
        var inventory = player.Inventory;
        if (inventory is null)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(slotArg))
        {
            return inventory.Items.FirstOrDefault(i => i.ItemSlot >= InventoryConstants.FirstEquippableItemSlotIndex + 12)
                ?? inventory.Items.FirstOrDefault();
        }

        var trimmed = slotArg.Trim();
        if (trimmed.StartsWith("e", StringComparison.OrdinalIgnoreCase)
            && int.TryParse(trimmed[1..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var eqCell)
            && eqCell is >= 1 and <= 12)
        {
            return inventory.GetItem((byte)(eqCell - 1));
        }

        if (int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var bagCell)
            && bagCell is >= 1 and <= 64)
        {
            return inventory.GetItem((byte)(InventoryConstants.FirstEquippableItemSlotIndex + 12 + bagCell - 1));
        }

        return null;
    }

    private static string FormatFailureMessage(string reasonCode, int remaining, bool isVi) => reasonCode switch
    {
        "disabled" => isVi
            ? "Lệnh /dup đang tắt (cần bật cả Hub và Host Fun / Lucky x2)."
            : "/dup is disabled (both Hub and Host Fun / Lucky x2 switches must be enabled).",
        "forbidden" => isVi
            ? "Chỉ GM hoặc Admin mới được dùng /dup."
            : "Only GM or Admin accounts may use /dup.",
        "classic_purity_blocked" => isVi
            ? "Vật phẩm này không được phép nhân bản trong Classic 0.97d."
            : "This item is blocked by the Classic 0.97d purity guard.",
        "daily_cap_exceeded" => isVi
            ? $"Đã hết lượt /dup hôm nay (còn lại: {remaining})."
            : $"Daily /dup cap exceeded (remaining: {remaining}).",
        _ => isVi
            ? $"Không thể thực hiện /dup ({reasonCode})."
            : $"/dup failed ({reasonCode}).",
    };
}
