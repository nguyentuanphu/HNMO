// <copyright file="DismantleService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Dismantle;

using System.Collections.Concurrent;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.Seasons;

/// <summary>
/// Equipment dismantling rules and two-step 15-second confirmation flow.
/// Disabled by default and always refused in Arena worlds.
/// Reuses <see cref="BotStoreService.IsBotSold"/> so bot-sold items fail closed (no jewels) across restarts and reload errors.
/// </summary>
public sealed class DismantleService
{
    private const short BlessGroup = 14;
    private const short BlessNumber = 13;
    private const short SoulGroup = 14;
    private const short SoulNumber = 14;
    private const short ChaosGroup = 12;
    private const short ChaosNumber = 15;

    private readonly BotStoreService? _botStoreService;
    private readonly ConcurrentDictionary<Guid, PendingConfirmation> _confirmations = new();

    /// <summary>Initializes a new instance of the <see cref="DismantleService"/> class.</summary>
    /// <param name="configuration">Optional dismantle configuration (off by default).</param>
    /// <param name="botStoreService">Optional bot-store service used to suppress jewels on bot-sold items (fails closed if unreadable).</param>
    public DismantleService(DismantleConfiguration? configuration = null, BotStoreService? botStoreService = null)
    {
        this.Configuration = configuration ?? new DismantleConfiguration();
        this._botStoreService = botStoreService;
    }

    /// <summary>Gets the confirmation window duration (15 seconds).</summary>
    public static TimeSpan ConfirmationWindow { get; } = TimeSpan.FromSeconds(15);

    /// <summary>Gets or sets the dismantling configuration.</summary>
    public DismantleConfiguration Configuration { get; set; }

    /// <summary>
    /// Handles a dismantle request: the first call previews exact Zen and jewels for 15 seconds,
    /// and repeating it for the exact same character, slot, and item within 15 seconds performs the dismantle
    /// (saving reward changes before reporting completion).
    /// </summary>
    /// <param name="item">Evaluated item context.</param>
    /// <param name="catalog">World item catalog used to verify every reward jewel exists.</param>
    /// <param name="utcNow">Current UTC timestamp.</param>
    /// <param name="applyAndSaveAsync">Callback that atomically removes the item, grants Zen/jewels, persists, and returns <c>true</c> only after save succeeds.</param>
    /// <returns>The bilingual <see cref="DismantleResult"/>.</returns>
    public async ValueTask<DismantleResult> RequestAsync(
        DismantleItemContext item,
        IReadOnlyCollection<ItemDefinition> catalog,
        DateTime utcNow,
        Func<DismantleRewardPreview, ValueTask<bool>> applyAndSaveAsync)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(applyAndSaveAsync);

        var nowUtc = utcNow.Kind == DateTimeKind.Utc ? utcNow : DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        var refusal = this.CheckEligibility(item);
        if (refusal is not null)
        {
            return refusal;
        }

        var (zen, jewels, jewelsSuppressed, missingJewel) = this.CalculateYield(item, catalog);
        if (missingJewel)
        {
            return Fail("missingJewelCatalog", "A required reward jewel is missing from the world catalog.", "Ngọc thưởng cần thiết không có trong danh mục vật phẩm.");
        }

        if (item.CurrentZen + zen > item.MaximumZen)
        {
            return Fail("zenOverflow", "Resulting Zen would exceed your bag limit.", "Số Zen nhận được sẽ vượt quá giới hạn túi đồ.");
        }

        var fingerprint = BuildFingerprint(item);
        if (this._confirmations.TryGetValue(item.CharacterId, out var pending)
            && nowUtc <= pending.ExpiresAtUtc
            && pending.Slot == item.Slot
            && string.Equals(pending.Fingerprint, fingerprint, StringComparison.Ordinal))
        {
            this._confirmations.TryRemove(item.CharacterId, out _);
            var confirmedPreview = new DismantleRewardPreview(zen, jewels, jewelsSuppressed, pending.ExpiresAtUtc);
            var saved = await applyAndSaveAsync(confirmedPreview).ConfigureAwait(false);
            if (!saved)
            {
                return Fail("saveFailed", "Could not save dismantling rewards; no item was consumed.", "Không thể lưu phần thưởng phân giải; vật phẩm được giữ nguyên.");
            }

            return new DismantleResult(
                true,
                false,
                string.Empty,
                $"Dismantled item for {zen} Zen and {jewels.Count} jewel(s).",
                $"Đã phân giải vật phẩm nhận {zen} Zen và {jewels.Count} ngọc.",
                confirmedPreview);
        }

        var expiresAt = nowUtc + ConfirmationWindow;
        var preview = new DismantleRewardPreview(zen, jewels, jewelsSuppressed, expiresAt);
        this._confirmations[item.CharacterId] = new PendingConfirmation(item.Slot, fingerprint, expiresAt);

        return new DismantleResult(
            false,
            true,
            string.Empty,
            $"Repeat within 15 seconds to dismantle for {zen} Zen and {jewels.Count} jewel(s).",
            $"Lặp lại trong vòng 15 giây để phân giải nhận {zen} Zen và {jewels.Count} ngọc.",
            preview);
    }

    private static DismantleResult Fail(string code, string en, string vi)
        => new(false, false, code, en, vi, null);

    private static bool IsEquipmentGroup(short group) => group is (>= 0 and <= 11) or 13;

    private static string BuildFingerprint(DismantleItemContext item)
        => $"{item.ItemSerial:N}:{item.Group}:{item.Number}:{item.Level}:{item.IsExcellent}:{item.IsAncient}:{item.HasSockets}:{item.IsWingOrCape}";

    private static ItemDefinition? FindJewel(IReadOnlyCollection<ItemDefinition> catalog, short group, short number)
        => catalog.FirstOrDefault(d => d.Group == group && d.Number == number);

    private DismantleResult? CheckEligibility(DismantleItemContext item)
    {
        if (item.Realm == RealmKind.Arena)
        {
            return Fail("arenaDisabled", "Dismantling is disabled in Arena worlds.", "Không thể phân giải vật phẩm ở chế độ Arena.");
        }

        if (!this.Configuration.Enabled)
        {
            return Fail("disabled", "Equipment dismantling is currently disabled.", "Tính năng phân giải trang bị hiện đang tắt.");
        }

        if (item.AnyBlockingWindowOpen)
        {
            return Fail("windowOpen", "Close trade, merchant, crafting, and personal store windows before dismantling.", "Vui lòng đóng giao dịch, cửa hàng, ép đồ và cửa hàng cá nhân trước khi phân giải.");
        }

        if (item.Slot < StorageLayout.Inventory.SingleSlotCount)
        {
            return Fail("equippedSlot", "Equipped items cannot be dismantled; move the item to a regular bag slot first.", "Không thể phân giải đồ đang mặc; vui lòng cất vào túi thường trước.");
        }

        if (item.IsExpiring || item.IsCharacterBoundQuestItem || item.IsHostGiftItem || item.IsFunModeClone || item.IsBound)
        {
            return Fail("restrictedItem", "This item cannot be dismantled.", "Vật phẩm này không thể phân giải.");
        }

        if (item.HasPersonalStorePrice || item.HasActiveSaleLock)
        {
            return Fail("saleLocked", "Remove personal store pricing or sale locks before dismantling.", "Vui lòng gỡ giá cửa hàng cá nhân hoặc khóa bán trước khi phân giải.");
        }

        var qualifiesAsEquipment = IsEquipmentGroup(item.Group)
            && (item.Level >= 1 || item.IsExcellent || item.IsAncient || item.HasSockets);

        if (!qualifiesAsEquipment && !item.IsWingOrCape)
        {
            return Fail("notEligible", "Only upgraded/special equipment or wings and capes can be dismantled.", "Chỉ trang bị có cường hóa/dòng đặc biệt hoặc cánh/áo choàng mới có thể phân giải.");
        }

        return null;
    }

    private (int Zen, IReadOnlyList<DismantleJewelReward> Jewels, bool JewelsSuppressed, bool MissingJewel) CalculateYield(
        DismantleItemContext item,
        IReadOnlyCollection<ItemDefinition> catalog)
    {
        var zenLong = (long)Math.Max(0, item.Level) * Math.Max(0, this.Configuration.BaseZenPerLevel);
        var requiredJewels = new List<(short Group, short Number)>();

        if (item.IsAncient || item.HasSockets)
        {
            zenLong += Math.Max(0, this.Configuration.AncientOrSocketBonusZen);
            requiredJewels.Add((BlessGroup, BlessNumber));
            requiredJewels.Add((SoulGroup, SoulNumber));
        }
        else if (item.IsExcellent || item.Level >= 9)
        {
            zenLong += Math.Max(0, this.Configuration.ExcellentOrHighLevelBonusZen);
            requiredJewels.Add((SoulGroup, SoulNumber));
        }
        else if (item.Level is >= 6 and <= 8)
        {
            requiredJewels.Add((ChaosGroup, ChaosNumber));
        }

        var cap = Math.Max(0, item.MerchantSellPrice);
        var zen = (int)Math.Min(zenLong, cap);

        var suppressJewels = item.SoldByRegularMerchantAtOrAboveLevel
            || (this._botStoreService is not null && this._botStoreService.IsBotSold(item.ItemSerial));

        if (suppressJewels || requiredJewels.Count == 0)
        {
            return (zen, [], suppressJewels, false);
        }

        var resolved = new List<DismantleJewelReward>(requiredJewels.Count);
        foreach (var (group, number) in requiredJewels)
        {
            var def = FindJewel(catalog, group, number);
            if (def is null)
            {
                return (0, [], false, true);
            }

            resolved.Add(new DismantleJewelReward(group, number, def.Name));
        }

        return (zen, resolved, false, false);
    }

    private sealed record PendingConfirmation(byte Slot, string Fingerprint, DateTime ExpiresAtUtc);
}
