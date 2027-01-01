// <copyright file="OfflineTradePlugIn.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.OfflineTrade;

using System.Runtime.InteropServices;
using HNMO.GameLogic.Engagement;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.PlayerStore;
using HNMO.GameLogic.PlugIns.ActivityLog;
using HNMO.PlugIns;
using HNMO.Security.Core;

/// <summary>
/// Configurable offline personal shop plug-in (<c>/offtrade</c>, OFF by default).
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.OfflineTradePlugIn_Name), Description = nameof(PlugInResources.OfflineTradePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("6C9D4A10-8F3B-4B7E-A2D5-91E40C8A7F12")]
public sealed class OfflineTradePlugIn :
    IFeaturePlugIn,
    ISupportCustomConfiguration<OfflineTradeConfiguration>,
    ISupportDefaultCustomConfiguration,
    IDisabledByDefault
{
    /// <inheritdoc />
    public OfflineTradeConfiguration? Configuration { get; set; }

    /// <summary>
    /// Gets the active <see cref="OfflineTradePlugIn"/> from <paramref name="gameContext"/>, or <c>null</c> when disabled.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns>The active plug-in, or <c>null</c>.</returns>
    public static OfflineTradePlugIn? Get(IGameContext gameContext) =>
        gameContext.FeaturePlugIns.GetPlugIn<OfflineTradePlugIn>();

    /// <summary>
    /// Computes the seller's net proceeds after deducting <paramref name="feePercent"/> (0..50),
    /// rounded down so the seller never receives more than <paramref name="priceAmount"/>.
    /// </summary>
    /// <param name="priceAmount">The buyer's gross payment amount.</param>
    /// <param name="feePercent">The configured fee percentage (clamped to 0..50).</param>
    /// <returns>The net amount credited to the seller.</returns>
    public static int ComputeSellerProceeds(int priceAmount, int feePercent)
    {
        if (priceAmount <= 0)
        {
            return priceAmount;
        }

        var clampedFee = Math.Clamp(feePercent, 0, 50);
        if (clampedFee == 0)
        {
            return priceAmount;
        }

        return (int)(((long)priceAmount * (100 - clampedFee)) / 100L);
    }

    /// <summary>
    /// Optional test override for the Hub <c>engagement:off-store</c> switch; defaults to <see cref="HubFeatureGate.Default"/>.
    /// </summary>
    internal static Func<bool>? IsOffStoreHubEnabledOverride { get; set; }

    /// <summary>
    /// Evaluates the Hub <c>engagement:off-store</c> switch using the same fail-closed rule as the Admin Panel page.
    /// </summary>
    internal static bool IsOffStoreHubEnabled(EngagementHubPolicyState? policy = null, DateTimeOffset? nowUtc = null)
    {
        if (IsOffStoreHubEnabledOverride is { } overrideFn)
        {
            return overrideFn();
        }

        if (policy is null)
        {
            var state = HubFeatureGate.Default.CurrentPolicy;
            policy = new EngagementHubPolicyState(
                state.Status,
                state.IsVerified,
                state.ExpiresAt,
                state.EnabledFeatures,
                state.DisabledFeatures,
                state.GlobalDisable);
        }

        return EngagementPolicyHelper.IsHubFeatureEnabled(
            policy,
            OffStoreContractNames.FeatureId,
            nowUtc ?? DateTimeOffset.UtcNow,
            out _);
    }

    /// <summary>
    /// Returns the net seller proceeds for a personal store purchase, applying <see cref="OfflineTradeConfiguration.SaleFeePercent"/>
    /// when the seller is in an active <c>/offtrade</c> session and the Hub <c>engagement:off-store</c> switch is enabled.
    /// </summary>
    /// <param name="seller">The seller player.</param>
    /// <param name="priceAmount">The gross item price.</param>
    /// <returns>The net amount to credit to <paramref name="seller"/>.</returns>
    public static int GetSellerProceeds(Player seller, int priceAmount)
    {
        if (seller is not OfflinePlayer { IsOffTrade: true } || !IsOffStoreHubEnabled())
        {
            return priceAmount;
        }

        var plugIn = Get(seller.GameContext);
        if (plugIn is null)
        {
            return priceAmount;
        }

        var feePercent = plugIn.Configuration?.SaleFeePercent ?? 0;
        return ComputeSellerProceeds(priceAmount, feePercent);
    }

    /// <summary>
    /// Attempts to validate, charge the optional Zen fee, and transition <paramref name="player"/> into an offline shop session.
    /// </summary>
    /// <param name="player">The player executing <c>/offtrade</c>.</param>
    /// <returns><c>true</c> if transitioned cleanly; otherwise <c>false</c> after sending an EN/VI notice.</returns>
    public static async ValueTask<bool> TryStartAsync(Player player)
    {
        var isVi = player.Culture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase);
        var plugIn = Get(player.GameContext);
        if (plugIn is null)
        {
            await player.ShowBlueMessageAsync(isVi
                ? "Tính năng treo cửa hàng offline (/offtrade) hiện chưa được bật."
                : "Offline trade (/offtrade) is currently disabled by the administrator.").ConfigureAwait(false);
            return false;
        }

        var cfg = plugIn.Configuration ?? new OfflineTradeConfiguration();
        var character = player.SelectedCharacter;
        var loginName = player.Account?.LoginName;
        var hasCharacter = character is not null && player.CurrentMap is not null && !string.IsNullOrEmpty(loginName);
        var manager = player.GameContext.OfflinePlayerManager;
        var items = player.ShopStorage?.Items.ToArray() ?? [];
        var usesNonZen = items.Any(i => i.GetStorePrice() is { Kind: not ShopPriceKind.Zen });
        var isSafeZone = player.CurrentMap?.Terrain.SafezoneMap[player.Position.X, player.Position.Y] ?? false;

        var decision = OfflineTradeEngine.EvaluateStart(
            cfg,
            true,
            hasCharacter,
            player.IsAlive,
            player.CurrentMiniGame is not null,
            !string.IsNullOrEmpty(loginName) && manager.IsActive(loginName),
            player.ShopStorage?.StoreOpen ?? false,
            items.Length,
            isSafeZone,
            player.CurrentMap?.Definition.Number ?? 0,
            player.Level,
            player.Money,
            usesNonZen,
            hasStoreName: !string.IsNullOrWhiteSpace(character?.StoreName));

        if (!decision.Allowed)
        {
            await player.ShowBlueMessageAsync(FormatDenial(decision.Reason, cfg, decision.ZenFee, isVi)).ConfigureAwait(false);
            return false;
        }

        if (decision.ZenFee > 0 && !player.TryRemoveMoney(decision.ZenFee))
        {
            await player.ShowBlueMessageAsync(FormatDenial(OfflineTradeDenialReason.NotEnoughZen, cfg, decision.ZenFee, isVi)).ConfigureAwait(false);
            return false;
        }

        var feePercent = IsOffStoreHubEnabled() ? Math.Clamp(cfg.SaleFeePercent, 0, 50) : 0;
        var feeNoticeEn = feePercent > 0 ? $" Sale fee: {feePercent}% on each sale." : string.Empty;
        var feeNoticeVi = feePercent > 0 ? $" Phí mỗi giao dịch bán: {feePercent}%." : string.Empty;
        await player.ShowBlueMessageAsync(isVi
            ? $"Đang bật treo cửa hàng offline (/offtrade).{feeNoticeVi} Cửa hàng sẽ tiếp tục mở sau khi bạn thoát game."
            : $"Starting offline trade (/offtrade).{feeNoticeEn} Your personal shop will stay open while you disconnect.").ConfigureAwait(false);

        var characterName = character!.Name;
        var mapNumber = player.CurrentMap?.Definition.Number;
        if (!await player.SaveProgressAsync().ConfigureAwait(false)
            || !await manager.StartOffTradeAsync(player, loginName!, decision.MaxDurationHours, decision.StopWhenSoldOut).ConfigureAwait(false))
        {
            if (decision.ZenFee > 0)
            {
                player.TryAddMoney(decision.ZenFee);
            }

            await player.ShowBlueMessageAsync(isVi
                ? "Không thể khởi tạo cửa hàng offline. Vui lòng thử lại."
                : "Could not start offline trade session. Please try again.").ConfigureAwait(false);
            return false;
        }

        var activityCfg = ActivityLogPlugIn.Get(player.GameContext)?.Configuration;
        ActivityLogPlugIn.RecordExternal(
            new ActivityLogEntry
            {
                Id = $"offtrade-{Guid.NewGuid():N}",
                TimestampUtc = DateTime.UtcNow,
                Kind = ActivityKind.PersonalStore,
                Account = loginName!,
                Character = characterName,
                MapNumber = mapNumber,
                ItemSummary = "OffTradeOpen",
                ZenDelta = -decision.ZenFee,
                Details = $"Action=OffTradeOpen;ZenFee={decision.ZenFee};MaxDurationHours={decision.MaxDurationHours};StopWhenSoldOut={decision.StopWhenSoldOut}",
            },
            activityCfg?.FileName,
            activityCfg?.RetentionDays ?? 30);

        return true;
    }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new OfflineTradeConfiguration();

    private static string FormatDenial(OfflineTradeDenialReason reason, OfflineTradeConfiguration cfg, int fee, bool isVi) =>
        reason switch
        {
            OfflineTradeDenialReason.NoCharacterSelected => isVi ? "Chưa chọn nhân vật." : "No character selected.",
            OfflineTradeDenialReason.NotAlive => isVi ? "Nhân vật phải còn sống để dùng /offtrade." : "You must be alive to start offline trade.",
            OfflineTradeDenialReason.InMiniGame => isVi ? "Không thể dùng /offtrade trong phụ bản/sự kiện." : "Cannot start offline trade inside an event or mini-game.",
            OfflineTradeDenialReason.AlreadyOffline => isVi ? "Tài khoản này đang có phiên offline hoạt động." : "An offline session is already active for this account.",
            OfflineTradeDenialReason.StoreNotOpen => isVi ? "Hãy mở Cửa Hàng Cá Nhân và đặt giá vật phẩm trước khi gõ /offtrade." : "Open your Personal Store with priced items before typing /offtrade.",
            OfflineTradeDenialReason.StoreEmpty => isVi ? "Cửa hàng cá nhân của bạn chưa có vật phẩm nào." : "Your personal store has no items listed.",
            OfflineTradeDenialReason.NotInSafeZone => isVi ? "Bạn cần đứng trong vùng an toàn (trong thành) để bật /offtrade." : "You must stand inside a town safe zone to start /offtrade.",
            OfflineTradeDenialReason.MapNotAllowed => isVi ? "Bản đồ này không cho phép treo cửa hàng offline." : "Offline trade is not allowed on this map.",
            OfflineTradeDenialReason.LevelTooLow => isVi ? $"Cần tối thiểu cấp {Math.Max(1, cfg.MinimumLevel)} để dùng /offtrade." : $"You need at least level {Math.Max(1, cfg.MinimumLevel)} to use /offtrade.",
            OfflineTradeDenialReason.CoinCurrenciesNotAllowed => isVi ? "Server chỉ cho phép /offtrade bán bằng Zen." : "Server settings allow Zen-only shops in offline trade.",
            OfflineTradeDenialReason.NotEnoughZen => isVi ? $"Cần {fee:N0} Zen phí mở cửa hàng offline." : $"You need {fee:N0} Zen to start offline trade.",
            OfflineTradeDenialReason.StoreNameRequired => isVi ? "Vui lòng đặt tên Cửa Hàng Cá Nhân trước khi gõ /offtrade." : "Please enter a name for your Personal Store before typing /offtrade.",
            _ => isVi ? "Không thể bật /offtrade." : "Cannot start offline trade.",
        };
}
