// <copyright file="VipPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Vip;

using System.Collections.Concurrent;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Seasons;
using HNMO.GameLogic.Views;
using Microsoft.Extensions.Logging;

/// <summary>VIP membership tiers, EXP/Zen bonuses, durable purchase reconciliation, daily coin claims, and admin audit.</summary>
[Guid("B5EE9346-9ED8-4CC0-8CA2-2D0E27CA2081")]
[PlugIn]
[Display(Name = nameof(PlugInResources.VipPlugIn_Name), Description = nameof(PlugInResources.VipPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class VipPlugIn : IFeaturePlugIn, IExperienceCalculationPlugIn, ISupportCustomConfiguration<VipConfiguration>, ISupportDefaultCustomConfiguration
{
    /// <summary>State store section key for VIP data.</summary>
    public const string SectionKey = "vip";

    /// <summary>Pending purchase status recorded immediately before attempting coin debit.</summary>
    public const string PurchaseStatusPaymentPending = "PaymentPending";

    /// <summary>Pending purchase status recorded when coin debit commit outcome is unknown.</summary>
    public const string PurchaseStatusDebitUnknown = "DebitUnknown";

    /// <summary>Pending purchase status recorded after coin debit is durably confirmed but before membership write finishes.</summary>
    public const string PurchaseStatusDebitConfirmed = "DebitConfirmed";

    /// <summary>Daily claim status recorded before crediting the player's wallet.</summary>
    public const string DailyStatusGrantRecorded = "GrantRecorded";

    /// <summary>Daily claim status recorded after the owed grant has been applied to the wallet.</summary>
    public const string DailyStatusApplied = "Applied";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly ConcurrentDictionary<string, SemaphoreSlim> _accountLocks = new(StringComparer.OrdinalIgnoreCase);

    /// <inheritdoc />
    public VipConfiguration? Configuration { get; set; }

    /// <summary>Gets or sets the backing state store.</summary>
    public IHnmoStateStore StateStore { get; set; } = HnmoStateStore.Shared;

    /// <inheritdoc />
    public object CreateDefaultConfig() => new VipConfiguration();

    /// <inheritdoc />
    public ValueTask CalculateExperienceAsync(ExperienceCalculationArgs args)
    {
        var cfg = this.Configuration;
        if (cfg is not { Enabled: true } || args.Player.Account is not { } account)
        {
            return default;
        }

        var level = this.GetActiveLevel(account.LoginName, args.Player.GameContext.Clock.UtcNow);
        if (level is { ExperiencePercent: > 0 })
        {
            args.Experience *= 1.0 + (level.ExperiencePercent / 100.0);
        }

        return default;
    }

    /// <summary>Computes a non-mutating purchase quote (no coins charged, membership unchanged).</summary>
    /// <param name="player">The player.</param>
    /// <param name="levelId">The VIP level ID.</param>
    /// <param name="days">The offer duration in days.</param>
    /// <param name="paymentId">Optional caller-supplied idempotent payment identifier.</param>
    /// <returns>The quote result.</returns>
    public VipOperationResult QuoteOffer(Player player, int levelId, int days, string? paymentId = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        var cfg = this.Configuration ?? new VipConfiguration();
        if (!cfg.Enabled || player.Account is not { } account)
        {
            return new(VipOperationStatus.Disabled, "VIP system is disabled.", "Hệ thống VIP đang tắt.");
        }

        if (cfg.Closing)
        {
            return new(VipOperationStatus.Closing, "VIP purchases are temporarily closed.", "Tạm ngưng mua gói VIP mới.");
        }

        if (!SupportsCashShop(player))
        {
            return new(VipOperationStatus.NoCashShop, "This realm does not support coin VIP purchases.", "Máy chủ này không hỗ trợ mua VIP bằng coin.");
        }

        if (cfg.Validate().Count > 0)
        {
            return new(VipOperationStatus.InvalidOffer, "VIP configuration is invalid.", "Cấu hình VIP không hợp lệ.");
        }

        var level = cfg.Levels.FirstOrDefault(l => l.LevelId == levelId);
        var offer = level?.Offers.FirstOrDefault(o => o.Days == days);
        if (level is null || offer is null || offer.Days <= 0 || offer.Price < 0)
        {
            return new(VipOperationStatus.InvalidOffer, "Invalid VIP offer selection.", "Gói VIP không hợp lệ.");
        }

        var now = player.GameContext.Clock.UtcNow;
        var state = this.StateStore.Read<VipState>(cfg.FileName, SectionKey) ?? new VipState();
        var offerToken = $"{levelId}:{days}";
        if (state.PendingPurchases.TryGetValue(account.LoginName, out var pending))
        {
            return new(
                VipOperationStatus.Pending,
                "A previous VIP purchase is still being verified.",
                "Một giao dịch VIP trước đó đang chờ xác minh.",
                pending.OperationId,
                pending.OfferToken,
                pending.TargetFromUtc,
                pending.TargetUntilUtc);
        }

        state.Memberships.TryGetValue(account.LoginName, out var current);
        if (current is not null && current.UntilUtc > now && current.LevelId != levelId)
        {
            return new(
                VipOperationStatus.DifferentTierActive,
                "You already have a different active VIP tier.",
                "Bạn đang có một gói VIP khác còn hiệu lực.");
        }

        var opId = string.IsNullOrWhiteSpace(paymentId) ? Guid.NewGuid().ToString("N") : paymentId.Trim();
        var fromUtc = current is not null && current.UntilUtc > now ? current.UntilUtc : now;
        var untilUtc = fromUtc.AddDays(days);
        return new(VipOperationStatus.Ok, "Quote ready.", "Đã tính giá gói VIP.", opId, offerToken, fromUtc, untilUtc);
    }

    /// <summary>Purchases a VIP offer for <paramref name="player"/> using idempotent coin debit (backward-compatible boolean wrapper).</summary>
    /// <param name="player">The player.</param>
    /// <param name="levelId">The VIP level ID.</param>
    /// <param name="days">The duration in days.</param>
    /// <returns><c>true</c> if activated/extended; otherwise, <c>false</c>.</returns>
    public async ValueTask<bool> TryPurchaseOfferAsync(Player player, int levelId, int days)
        => (await this.TryPurchaseOfferWithResultAsync(player, levelId, days).ConfigureAwait(false)).Succeeded;

    /// <summary>Purchases or reconciles a VIP offer with durable pending state, idempotent payment IDs, and unknown-commit freeze.</summary>
    /// <param name="player">The player.</param>
    /// <param name="levelId">The VIP level ID.</param>
    /// <param name="days">The duration in days.</param>
    /// <param name="paymentId">Optional idempotent payment identifier.</param>
    /// <returns>The detailed <see cref="VipOperationResult"/>.</returns>
    public async ValueTask<VipOperationResult> TryPurchaseOfferWithResultAsync(Player player, int levelId, int days, string? paymentId = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        var cfg = this.Configuration ?? new VipConfiguration();
        if (!cfg.Enabled || player.Account is not { } account)
        {
            return new(VipOperationStatus.Disabled, "VIP system is disabled.", "Hệ thống VIP đang tắt.");
        }

        if (player.HasOfferedItems)
        {
            return new(VipOperationStatus.Busy, "Finish your trade or crafting window first.", "Hãy đóng giao dịch hoặc máy Chaos trước.");
        }

        var login = account.LoginName;
        var gate = this._accountLocks.GetOrAdd(login, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            return await player.RunPersistenceExclusiveAsync(() => this.PurchaseExclusiveAsync(player, account, cfg, levelId, days, paymentId)).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Reconciles any pending VIP purchase for <paramref name="player"/> strictly from durable receipt proof (never double-extending).</summary>
    /// <param name="player">The player.</param>
    /// <returns>The reconciliation result.</returns>
    public async ValueTask<VipOperationResult> ReconcilePendingPurchaseAsync(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        var cfg = this.Configuration ?? new VipConfiguration();
        if (player.Account is not { } account)
        {
            return new(VipOperationStatus.Disabled, "Account is not loaded.", "Tài khoản chưa được tải.");
        }

        var login = account.LoginName;
        var gate = this._accountLocks.GetOrAdd(login, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            return await player.RunPersistenceExclusiveAsync(() => this.ReconcilePendingExclusiveAsync(player, account, cfg, expectedOperationId: null, expectedOfferToken: null)).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Claims daily VIP coins once per host calendar day (or settles a previously recorded owed daily grant).</summary>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c> when claimed or settled; otherwise, <c>false</c>.</returns>
    public async ValueTask<bool> TryClaimDailyAsync(Player player)
        => (await this.TryClaimDailyWithResultAsync(player).ConfigureAwait(false)).Succeeded;

    /// <summary>Claims daily VIP coins once per host calendar day with durable grant-recorded → applied recovery.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The detailed <see cref="VipOperationResult"/>.</returns>
    public async ValueTask<VipOperationResult> TryClaimDailyWithResultAsync(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        var cfg = this.Configuration ?? new VipConfiguration();
        if (!cfg.Enabled || player.Account is not { } account)
        {
            return new(VipOperationStatus.Disabled, "VIP system is disabled.", "Hệ thống VIP đang tắt.");
        }

        if (!SupportsCashShop(player))
        {
            return new(VipOperationStatus.NoCashShop, "This realm has no coin daily VIP bonus.", "Máy chủ này không có thưởng coin VIP hằng ngày.");
        }

        if (player.HasOfferedItems)
        {
            return new(VipOperationStatus.Busy, "Finish your trade or crafting window first.", "Hãy đóng giao dịch hoặc máy Chaos trước.");
        }

        var login = account.LoginName;
        var gate = this._accountLocks.GetOrAdd(login, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            return await player.RunPersistenceExclusiveAsync(() => this.ClaimDailyExclusiveAsync(player, account, cfg)).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Grants an explicit VIP tier and expiry for <paramref name="login"/> with actor and reason audited.</summary>
    /// <param name="login">Target account login name.</param>
    /// <param name="levelId">VIP tier ID.</param>
    /// <param name="untilUtc">Expiry timestamp (UTC).</param>
    /// <param name="actor">Admin/operator identifier.</param>
    /// <param name="reason">Audit reason.</param>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <returns><c>true</c> if granted; otherwise, <c>false</c>.</returns>
    public bool AdminGrantVip(string login, int levelId, DateTime untilUtc, string actor, string reason, DateTime nowUtc)
    {
        var cfg = this.Configuration ?? new VipConfiguration();
        if (string.IsNullOrWhiteSpace(login) || cfg.Levels.All(l => l.LevelId != levelId) || untilUtc <= nowUtc)
        {
            return false;
        }

        this.StateStore.Update<VipState>(
            cfg.FileName,
            SectionKey,
            existing =>
            {
                var state = existing ?? new VipState();
                state.Memberships.TryGetValue(login, out var current);
                state.Memberships[login] = new VipMembership
                {
                    LevelId = levelId,
                    FromUtc = nowUtc,
                    UntilUtc = untilUtc,
                    LastDailyClaimDate = current?.LastDailyClaimDate ?? string.Empty,
                    LastDailyClaimAtUtc = current?.LastDailyClaimAtUtc,
                    LastDailyTimeZoneId = current?.LastDailyTimeZoneId ?? string.Empty,
                };
                state.AdminAudit.Add(new VipAdminAuditEntry
                {
                    Action = "Grant",
                    AccountLogin = login,
                    Actor = actor ?? string.Empty,
                    Reason = reason ?? string.Empty,
                    LevelId = levelId,
                    UntilUtc = untilUtc,
                    AtUtc = nowUtc,
                });
                return state;
            });

        return true;
    }

    /// <summary>Removes an active VIP membership while preserving payment replay history and same-day daily-claim history.</summary>
    /// <param name="login">Target account login name.</param>
    /// <param name="actor">Admin/operator identifier.</param>
    /// <param name="reason">Audit reason.</param>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <returns><c>true</c> if an active membership was removed; otherwise, <c>false</c>.</returns>
    public bool AdminRemoveVip(string login, string actor, string reason, DateTime nowUtc)
    {
        var cfg = this.Configuration ?? new VipConfiguration();
        if (string.IsNullOrWhiteSpace(login))
        {
            return false;
        }

        var removed = false;
        this.StateStore.Update<VipState>(
            cfg.FileName,
            SectionKey,
            existing =>
            {
                var state = existing ?? new VipState();
                if (!state.Memberships.TryGetValue(login, out var current))
                {
                    return state;
                }

                state.Memberships.Remove(login);
                state.AdminAudit.Add(new VipAdminAuditEntry
                {
                    Action = "Remove",
                    AccountLogin = login,
                    Actor = actor ?? string.Empty,
                    Reason = reason ?? string.Empty,
                    LevelId = current.LevelId,
                    UntilUtc = current.UntilUtc,
                    AtUtc = nowUtc,
                });
                removed = true;
                return state;
            });

        return removed;
    }

    /// <summary>Sends <c>HnmoVipState</c> camelCase JSON via <see cref="IHnmoVipViewPlugIn"/>.</summary>
    /// <param name="player">The player.</param>
    /// <param name="status">Status string.</param>
    /// <param name="rule">Optional rule code.</param>
    /// <param name="requestId">Client request identifier.</param>
    /// <returns>The task.</returns>
    public async ValueTask SendStateAsync(Player player, string status = "ok", string rule = "", uint requestId = 0)
    {
        var cfg = this.Configuration ?? new VipConfiguration();
        var now = player.GameContext.Clock.UtcNow;
        var hasCashShop = SupportsCashShop(player);
        var login = player.Account?.LoginName ?? string.Empty;
        var state = this.StateStore.Read<VipState>(cfg.FileName, SectionKey) ?? new VipState();
        state.Memberships.TryGetValue(login, out var m);
        var activeLevel = m is not null && m.UntilUtc > now ? cfg.Levels.FirstOrDefault(l => l.LevelId == m.LevelId) : null;
        var (hostDayKey, _) = ResolveHostDay(now, cfg);
        state.DailyClaims.TryGetValue(BuildDailyKey(login, hostDayKey), out var todayClaim);
        state.PendingPurchases.TryGetValue(login, out var pending);
        var dailyClaimed = todayClaim?.Status == DailyStatusApplied || m?.LastDailyClaimDate == hostDayKey;
        var dailyPending = todayClaim?.Status == DailyStatusGrantRecorded;

        object offers = !hasCashShop
            ? Array.Empty<object>()
            : cfg.Levels.SelectMany(l => l.Offers.Select(o => new
            {
                levelId = l.LevelId,
                nameEn = l.NameEn,
                nameVi = l.NameVi,
                days = o.Days,
                price = o.Price,
                coinType = o.CoinType.ToString(),
                offerToken = $"{l.LevelId}:{o.Days}",
                experiencePercent = l.ExperiencePercent,
                zenPercent = l.ZenPercent,
                dailyCoins = l.DailyCoins,
                dailyCoinType = l.DailyCoinType.ToString(),
            })).ToArray();

        var payload = new
        {
            enabled = cfg.Enabled,
            closing = cfg.Closing,
            supportsCashShop = hasCashShop,
            realm = player.GameContext.Realm.ToString(),
            accountKey = login,
            active = activeLevel is null ? null : new
            {
                levelId = activeLevel.LevelId,
                nameEn = activeLevel.NameEn,
                nameVi = activeLevel.NameVi,
                untilUtc = m!.UntilUtc.ToUniversalTime().ToString("O"),
                experiencePercent = activeLevel.ExperiencePercent,
                zenPercent = activeLevel.ZenPercent,
                dailyCoins = hasCashShop ? activeLevel.DailyCoins : 0,
                dailyCoinType = activeLevel.DailyCoinType.ToString(),
            },
            legacyLevel = 0,
            offers,
            pending = pending is null ? null : new
            {
                operationId = pending.OperationId,
                offerToken = pending.OfferToken,
                status = pending.Status,
                targetUntilUtc = pending.TargetUntilUtc.ToUniversalTime().ToString("O"),
            },
            daily = new
            {
                available = hasCashShop && ((activeLevel is not null && activeLevel.DailyCoins > 0 && !dailyClaimed) || dailyPending),
                claimed = dailyClaimed,
                pending = dailyPending,
            },
            status,
            rule,
        };

        var json = JsonSerializer.Serialize(payload, JsonOptions);
        await player.ShowAsync<IHnmoVipViewPlugIn>(v => v.ShowVipAsync(requestId, json)).ConfigureAwait(false);
    }

    internal VipLevelDefinition? GetActiveLevel(string login, DateTime nowUtc)
    {
        var cfg = this.Configuration ?? new VipConfiguration();
        var state = this.StateStore.Read<VipState>(cfg.FileName, SectionKey);
        if (state is null || !state.Memberships.TryGetValue(login, out var m) || m.UntilUtc <= nowUtc)
        {
            return null;
        }

        return cfg.Levels.FirstOrDefault(l => l.LevelId == m.LevelId);
    }

    private static async ValueTask<bool> HasDurableCoinGrantReferenceAsync(Player player, Guid accountId, string grantRef)
    {
        if (string.IsNullOrWhiteSpace(grantRef))
        {
            return false;
        }

        using var reader = player.GameContext.PersistenceContextProvider.CreateNewPlayerContext(player.GameContext.Configuration);
        var pending = await reader.GetPendingCashShopCoinGrantsAsync(accountId).ConfigureAwait(false);
        if (pending.Any(g => string.Equals(g.Reference, grantRef, StringComparison.Ordinal)))
        {
            return true;
        }

        const int pageSize = 100;
        var offset = 0;
        while (true)
        {
            var page = await reader.GetCashShopCoinHistoryAsync(accountId, offset, pageSize).ConfigureAwait(false);
            if (page.Any(g => string.Equals(g.Reference, grantRef, StringComparison.Ordinal)))
            {
                return true;
            }

            if (page.Count < pageSize)
            {
                break;
            }

            offset += page.Count;
        }

        return false;
    }

    private static bool SupportsCashShop(Player player)
        => SeasonRegistry.Get(player.GameContext.Realm).SupportsCashShop;

    private static string BuildReceiptReference(string login, string operationId)
        => $"vip:buy:{login}:{operationId}";

    private static string BuildDailyKey(string login, string hostDayKey)
        => $"{login}|{hostDayKey}";

    private static (string HostDayKey, string TimeZoneId) ResolveHostDay(DateTime nowUtc, VipConfiguration cfg)
    {
        var utc = nowUtc.Kind == DateTimeKind.Utc ? nowUtc : DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc);
        var tz = ResolveHostTimeZone(cfg.HostTimeZoneId);
        var local = TimeZoneInfo.ConvertTimeFromUtc(utc, tz);
        return (local.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), tz.Id);
    }

    private static TimeZoneInfo ResolveHostTimeZone(string? configuredId)
    {
        if (!string.IsNullOrWhiteSpace(configuredId))
        {
            if (TryFindTimeZone(configuredId.Trim()) is { } explicitTz)
            {
                return explicitTz;
            }
        }

        return TryFindTimeZone("Australia/Sydney")
            ?? TryFindTimeZone("AUS Eastern Standard Time")
            ?? TimeZoneInfo.Utc;
    }

    private static TimeZoneInfo? TryFindTimeZone(string id)
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(id);
        }
        catch (TimeZoneNotFoundException)
        {
            return null;
        }
        catch (InvalidTimeZoneException)
        {
            return null;
        }
    }

    private async ValueTask<VipOperationResult> PurchaseExclusiveAsync(
        Player player,
        Account account,
        VipConfiguration cfg,
        int levelId,
        int days,
        string? paymentId)
    {
        var login = account.LoginName;
        var offerToken = $"{levelId}:{days}";
        var state = this.StateStore.Read<VipState>(cfg.FileName, SectionKey) ?? new VipState();

        // Check completed replay records first (preserved even after admin removal).
        if (!string.IsNullOrWhiteSpace(paymentId))
        {
            var replayRef = BuildReceiptReference(login, paymentId.Trim());
            if (state.CompletedPurchases.TryGetValue(replayRef, out var completed))
            {
                return string.Equals(completed.OfferToken, offerToken, StringComparison.OrdinalIgnoreCase)
                    ? new(VipOperationStatus.AlreadyCompleted, "VIP purchase already completed.", "Giao dịch VIP này đã hoàn tất trước đó.", completed.OperationId, completed.OfferToken, completed.FromUtc, completed.UntilUtc)
                    : new(VipOperationStatus.PaymentIdMismatch, "Payment ID was already used for a different VIP offer.", "Mã thanh toán đã được dùng cho một gói VIP khác.", completed.OperationId, completed.OfferToken);
            }
        }

        // Reconcile any existing pending purchase before starting a new debit.
        if (state.PendingPurchases.TryGetValue(login, out var existingPending))
        {
            if (!string.IsNullOrWhiteSpace(paymentId)
                && string.Equals(existingPending.OperationId, paymentId.Trim(), StringComparison.Ordinal))
            {
                return await this.ReconcilePendingExclusiveAsync(player, account, cfg, paymentId.Trim(), offerToken).ConfigureAwait(false);
            }

            return new(
                VipOperationStatus.Pending,
                "A previous VIP purchase is still pending verification.",
                "Một giao dịch VIP trước đó đang chờ xác minh.",
                existingPending.OperationId,
                existingPending.OfferToken,
                existingPending.TargetFromUtc,
                existingPending.TargetUntilUtc);
        }

        var quote = this.QuoteOffer(player, levelId, days, paymentId);
        if (!quote.Succeeded)
        {
            return quote;
        }

        var level = cfg.Levels.First(l => l.LevelId == levelId);
        var offer = level.Offers.First(o => o.Days == days);
        if (offer.Price > 0 && account.GetCoins(offer.CoinType) < offer.Price)
        {
            return new(VipOperationStatus.InsufficientCoins, "Not enough coins for this VIP package.", "Không đủ coin để mua gói VIP này.");
        }

        if (player.SavesDisabled)
        {
            return new(VipOperationStatus.Pending, "Saves are temporarily disabled.", "Hệ thống tạm khóa lưu dữ liệu.");
        }

        var now = player.GameContext.Clock.UtcNow;
        var opId = quote.OperationId!;
        var receiptRef = BuildReceiptReference(login, opId);
        var pending = new VipPendingPurchase
        {
            OperationId = opId,
            OfferToken = offerToken,
            LevelId = levelId,
            Days = days,
            Price = offer.Price,
            CoinType = offer.CoinType,
            TargetFromUtc = quote.FromUtc!.Value,
            TargetUntilUtc = quote.UntilUtc!.Value,
            Status = PurchaseStatusPaymentPending,
            ReceiptReference = receiptRef,
            CreatedAtUtc = now,
        };

        // Persist PaymentPending before touching coins or wallet DB state.
        this.StateStore.Update<VipState>(
            cfg.FileName,
            SectionKey,
            existing =>
            {
                var next = existing ?? new VipState();
                next.PendingPurchases[login] = pending;
                return next;
            });

        if (offer.Price > 0)
        {
            if (!account.TryChangeCoins(offer.CoinType, -offer.Price, out var actualChange))
            {
                this.RemovePending(cfg, login, opId);
                return new(VipOperationStatus.InsufficientCoins, "Not enough coins for this VIP package.", "Không đủ coin để mua gói VIP này.");
            }

            var receipt = player.PersistenceContext.CreateNew<CashShopCoinGrant>();
            receipt.AccountId = account.GetAccountId();
            receipt.CoinType = offer.CoinType;
            receipt.Amount = actualChange;
            receipt.Reason = "VipPurchase";
            receipt.GrantedBy = "HNMO";
            receipt.Reference = receiptRef;
            receipt.CreatedAt = now;
            receipt.AppliedAt = now;

            var saved = await player.LeaveIfUnknownAsync(await player.TrySaveProgressAsync().ConfigureAwait(false)).ConfigureAwait(false);
            if (saved is false)
            {
                await CashShopBalanceReceipt.RemoveAsync(player.PersistenceContext, receipt).ConfigureAwait(false);
                player.GiveCoinsBack(offer.CoinType, -actualChange, CashShopBalanceReason.CashShopPurchase);
                this.RemovePending(cfg, login, opId);
                return new(VipOperationStatus.InsufficientCoins, "Could not save coin debit. No charge was made.", "Không thể lưu giao dịch trừ coin. Bạn chưa bị trừ tiền.");
            }

            if (saved is null)
            {
                this.MarkPendingStatus(cfg, login, opId, PurchaseStatusDebitUnknown);
                return new(
                    VipOperationStatus.Pending,
                    "VIP payment confirmation is pending. Do not retry with a new payment ID.",
                    "Thanh toán VIP đang chờ xác nhận. Vui lòng không mua lại.",
                    opId,
                    offerToken,
                    pending.TargetFromUtc,
                    pending.TargetUntilUtc);
            }
        }

        // Debit durably confirmed; mark DebitConfirmed before applying membership.
        this.MarkPendingStatus(cfg, login, opId, PurchaseStatusDebitConfirmed);
        return this.ApplyConfirmedPurchase(cfg, login, pending, now);
    }

    private async ValueTask<VipOperationResult> ReconcilePendingExclusiveAsync(
        Player player,
        Account account,
        VipConfiguration cfg,
        string? expectedOperationId,
        string? expectedOfferToken)
    {
        var login = account.LoginName;
        var state = this.StateStore.Read<VipState>(cfg.FileName, SectionKey) ?? new VipState();
        if (!state.PendingPurchases.TryGetValue(login, out var pending))
        {
            return new(VipOperationStatus.Ok, "No pending VIP purchase.", "Không có giao dịch VIP nào đang chờ.");
        }

        if (!string.IsNullOrWhiteSpace(expectedOperationId)
            && !string.Equals(pending.OperationId, expectedOperationId, StringComparison.Ordinal))
        {
            return new(VipOperationStatus.Pending, "A different VIP purchase is still pending verification.", "Một giao dịch VIP khác đang chờ xác minh.", pending.OperationId, pending.OfferToken);
        }

        if (!string.IsNullOrWhiteSpace(expectedOfferToken)
            && !string.Equals(pending.OfferToken, expectedOfferToken, StringComparison.OrdinalIgnoreCase))
        {
            return new(VipOperationStatus.PaymentIdMismatch, "Payment ID was already used for a different VIP offer.", "Mã thanh toán đã được dùng cho một gói VIP khác.", pending.OperationId, pending.OfferToken);
        }

        if (pending.Price <= 0 || pending.Status == PurchaseStatusDebitConfirmed)
        {
            return this.ApplyConfirmedPurchase(cfg, login, pending, player.GameContext.Clock.UtcNow);
        }

        bool hasReceipt;
        try
        {
            hasReceipt = await HasDurableCoinGrantReferenceAsync(player, account.GetAccountId(), pending.ReceiptReference).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // Unknown receipt state keeps the pending entry frozen until proved.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            player.Logger.LogWarning(ex, "Could not verify VIP receipt {ReceiptRef} for {Account}; keeping pending.", pending.ReceiptReference, login);
            return new(VipOperationStatus.Pending, "VIP payment verification is temporarily unavailable.", "Chưa thể xác minh thanh toán VIP. Vui lòng thử lại sau.", pending.OperationId, pending.OfferToken, pending.TargetFromUtc, pending.TargetUntilUtc);
        }

        if (!hasReceipt)
        {
            return new(
                VipOperationStatus.Pending,
                "VIP payment is still awaiting durable confirmation.",
                "Thanh toán VIP vẫn đang chờ xác nhận.",
                pending.OperationId,
                pending.OfferToken,
                pending.TargetFromUtc,
                pending.TargetUntilUtc);
        }

        this.MarkPendingStatus(cfg, login, pending.OperationId, PurchaseStatusDebitConfirmed);
        return this.ApplyConfirmedPurchase(cfg, login, pending, player.GameContext.Clock.UtcNow);
    }

    private VipOperationResult ApplyConfirmedPurchase(VipConfiguration cfg, string login, VipPendingPurchase pending, DateTime nowUtc)
    {
        this.StateStore.Update<VipState>(
            cfg.FileName,
            SectionKey,
            existing =>
            {
                var next = existing ?? new VipState();
                if (next.CompletedPurchases.ContainsKey(pending.ReceiptReference))
                {
                    next.PendingPurchases.Remove(login);
                    return next;
                }

                next.Memberships.TryGetValue(login, out var current);
                next.Memberships[login] = new VipMembership
                {
                    LevelId = pending.LevelId,
                    FromUtc = pending.TargetFromUtc,
                    UntilUtc = pending.TargetUntilUtc,
                    LastDailyClaimDate = current?.LastDailyClaimDate ?? string.Empty,
                    LastDailyClaimAtUtc = current?.LastDailyClaimAtUtc,
                    LastDailyTimeZoneId = current?.LastDailyTimeZoneId ?? string.Empty,
                };
                next.CompletedPurchases[pending.ReceiptReference] = new VipCompletedPurchase
                {
                    AccountLogin = login,
                    OperationId = pending.OperationId,
                    OfferToken = pending.OfferToken,
                    LevelId = pending.LevelId,
                    Days = pending.Days,
                    Price = pending.Price,
                    CoinType = pending.CoinType,
                    FromUtc = pending.TargetFromUtc,
                    UntilUtc = pending.TargetUntilUtc,
                    CompletedAtUtc = nowUtc,
                    ReceiptReference = pending.ReceiptReference,
                };
                next.PendingPurchases.Remove(login);
                return next;
            });

        return new(VipOperationStatus.Ok, "VIP package activated.", "Đã kích hoạt gói VIP.", pending.OperationId, pending.OfferToken, pending.TargetFromUtc, pending.TargetUntilUtc);
    }

    private void MarkPendingStatus(VipConfiguration cfg, string login, string operationId, string status)
    {
        this.StateStore.Update<VipState>(
            cfg.FileName,
            SectionKey,
            existing =>
            {
                var next = existing ?? new VipState();
                if (next.PendingPurchases.TryGetValue(login, out var p) && string.Equals(p.OperationId, operationId, StringComparison.Ordinal))
                {
                    p.Status = status;
                }

                return next;
            });
    }

    private void RemovePending(VipConfiguration cfg, string login, string operationId)
    {
        this.StateStore.Update<VipState>(
            cfg.FileName,
            SectionKey,
            existing =>
            {
                var next = existing ?? new VipState();
                if (next.PendingPurchases.TryGetValue(login, out var p) && string.Equals(p.OperationId, operationId, StringComparison.Ordinal))
                {
                    next.PendingPurchases.Remove(login);
                }

                return next;
            });
    }

    private async ValueTask<VipOperationResult> ClaimDailyExclusiveAsync(Player player, Account account, VipConfiguration cfg)
    {
        var login = account.LoginName;
        var now = player.GameContext.Clock.UtcNow;
        var (hostDayKey, tzId) = ResolveHostDay(now, cfg);
        var claimKey = BuildDailyKey(login, hostDayKey);
        var state = this.StateStore.Read<VipState>(cfg.FileName, SectionKey) ?? new VipState();

        // Settle any existing GrantRecorded daily claim first (allowed even during Closing mode or after admin removal).
        if (state.DailyClaims.TryGetValue(claimKey, out var existingClaim))
        {
            if (existingClaim.Status == DailyStatusApplied)
            {
                return new(VipOperationStatus.DailyUnavailable, "Daily VIP reward already claimed today.", "Bạn đã nhận thưởng VIP hôm nay rồi.");
            }

            return await this.ApplyRecordedDailyGrantAsync(player, account, cfg, claimKey, existingClaim).ConfigureAwait(false);
        }

        if (cfg.Closing)
        {
            return new(VipOperationStatus.Closing, "Daily VIP claims are temporarily closed.", "Tạm ngưng nhận thưởng VIP hằng ngày.");
        }

        var level = this.GetActiveLevel(login, now);
        if (level is null || level.DailyCoins <= 0)
        {
            return new(VipOperationStatus.DailyUnavailable, "No daily VIP reward available right now.", "Hiện không có thưởng VIP hằng ngày để nhận.");
        }

        state.Memberships.TryGetValue(login, out var membership);
        if (membership is not null
            && string.Equals(membership.LastDailyClaimDate, hostDayKey, StringComparison.Ordinal))
        {
            return new(VipOperationStatus.DailyUnavailable, "Daily VIP reward already claimed today.", "Bạn đã nhận thưởng VIP hôm nay rồi.");
        }

        var minimumCooldown = TimeSpan.FromHours(24);
        if (cfg.CrossTimezoneDailyCooldown is { } configuredCooldown && configuredCooldown > minimumCooldown)
        {
            minimumCooldown = configuredCooldown;
        }

        var lastClaimAt = state.DailyClaims.Values
            .Where(c => string.Equals(c.AccountLogin, login, StringComparison.OrdinalIgnoreCase))
            .Select(c => (DateTime?)c.ClaimedAtUtc)
            .Max();
        if (membership?.LastDailyClaimAtUtc is { } memberLastAt && (lastClaimAt is null || memberLastAt > lastClaimAt))
        {
            lastClaimAt = memberLastAt;
        }

        if (lastClaimAt is { } previousClaimUtc && now - previousClaimUtc < minimumCooldown)
        {
            return new(
                VipOperationStatus.DailyUnavailable,
                "Daily VIP reward requires at least 24 hours since your last claim.",
                "Thưởng VIP hằng ngày cần tối thiểu 24 giờ kể từ lần nhận trước.");
        }

        if (player.SavesDisabled)
        {
            return new(VipOperationStatus.DailyPending, "Saves are temporarily disabled.", "Hệ thống tạm khóa lưu dữ liệu.");
        }

        var grantRef = $"vip:daily:{login}:{hostDayKey}";
        var record = new VipDailyClaimRecord
        {
            AccountLogin = login,
            HostDayKey = hostDayKey,
            HostTimeZoneId = tzId,
            CoinType = level.DailyCoinType,
            Amount = level.DailyCoins,
            GrantReference = grantRef,
            Status = DailyStatusGrantRecorded,
            ClaimedAtUtc = now,
        };

        // Step 1: Durably record GrantRecorded before creating/applying the wallet grant.
        this.StateStore.Update<VipState>(
            cfg.FileName,
            SectionKey,
            existing =>
            {
                var next = existing ?? new VipState();
                next.DailyClaims[claimKey] = record;
                if (next.Memberships.TryGetValue(login, out var m))
                {
                    m.LastDailyClaimDate = hostDayKey;
                    m.LastDailyClaimAtUtc = now;
                    m.LastDailyTimeZoneId = tzId;
                }

                return next;
            });

        // Step 2: Create the pending CashShopCoinGrant with the exact idempotent reference if not already recorded.
        var accountId = account.GetAccountId();
        if (!await HnmoRewardHelper.HasCoinGrantReferenceAsync(player, accountId, grantRef).ConfigureAwait(false))
        {
            var grant = player.PersistenceContext.CreateNew<CashShopCoinGrant>();
            grant.AccountId = accountId;
            grant.CoinType = record.CoinType;
            grant.Amount = record.Amount;
            grant.Reason = "VipDailyCoins";
            grant.GrantedBy = "HNMO";
            grant.Reference = grantRef;
            grant.CreatedAt = now;

            var savedGrant = await player.LeaveIfUnknownAsync(await player.TrySaveProgressAsync().ConfigureAwait(false)).ConfigureAwait(false);
            if (savedGrant is not true)
            {
                return new(VipOperationStatus.DailyPending, "Daily VIP reward is recorded and will be credited shortly.", "Thưởng VIP hằng ngày đã được ghi nhận và sẽ cộng sau.");
            }
        }

        return await this.ApplyRecordedDailyGrantAsync(player, account, cfg, claimKey, record).ConfigureAwait(false);
    }

    private async ValueTask<VipOperationResult> ApplyRecordedDailyGrantAsync(
        Player player,
        Account account,
        VipConfiguration cfg,
        string claimKey,
        VipDailyClaimRecord record)
    {
        var accountId = account.GetAccountId();
        if (!await HnmoRewardHelper.HasCoinGrantReferenceAsync(player, accountId, record.GrantReference).ConfigureAwait(false))
        {
            var grant = player.PersistenceContext.CreateNew<CashShopCoinGrant>();
            grant.AccountId = accountId;
            grant.CoinType = record.CoinType;
            grant.Amount = record.Amount;
            grant.Reason = "VipDailyCoins";
            grant.GrantedBy = "HNMO";
            grant.Reference = record.GrantReference;
            grant.CreatedAt = record.ClaimedAtUtc;

            var savedGrant = await player.LeaveIfUnknownAsync(await player.TrySaveProgressAsync().ConfigureAwait(false)).ConfigureAwait(false);
            if (savedGrant is not true)
            {
                return new(VipOperationStatus.DailyPending, "Daily VIP reward is recorded and awaiting credit.", "Thưởng VIP hằng ngày đang chờ cộng.");
            }
        }

        await player.ApplyCoinGrantsAsync().ConfigureAwait(false);
        var stillPending = (await player.PersistenceContext.GetPendingCashShopCoinGrantsAsync(accountId).ConfigureAwait(false))
            .Any(g => string.Equals(g.Reference, record.GrantReference, StringComparison.Ordinal));
        if (stillPending || player.SavesDisabled)
        {
            return new(VipOperationStatus.DailyPending, "Daily VIP reward is recorded and awaiting wallet update.", "Thưởng VIP hằng ngày đang chờ cập nhật ví.");
        }

        this.StateStore.Update<VipState>(
            cfg.FileName,
            SectionKey,
            existing =>
            {
                var next = existing ?? new VipState();
                if (next.DailyClaims.TryGetValue(claimKey, out var current))
                {
                    current.Status = DailyStatusApplied;
                }

                return next;
            });

        return new(VipOperationStatus.Ok, "Daily VIP reward claimed.", "Đã nhận thưởng VIP hằng ngày.");
    }

    /// <summary>Persistent VIP state container.</summary>
    public sealed class VipState
    {
        /// <summary>Gets or sets active memberships keyed by login name.</summary>
        public Dictionary<string, VipMembership> Memberships { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Gets or sets pending purchases awaiting confirmation or reconciliation, keyed by login name.</summary>
        public Dictionary<string, VipPendingPurchase> PendingPurchases { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Gets or sets completed purchase replay records keyed by receipt reference (retained after admin removal).</summary>
        public Dictionary<string, VipCompletedPurchase> CompletedPurchases { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Gets or sets daily bonus claim records keyed by <c>"{login}|{hostDay}"</c> (retained after admin removal).</summary>
        public Dictionary<string, VipDailyClaimRecord> DailyClaims { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Gets or sets audited admin grant/remove operations.</summary>
        public List<VipAdminAuditEntry> AdminAudit { get; set; } = [];
    }

    /// <summary>An active or expired VIP membership record.</summary>
    public sealed class VipMembership
    {
        /// <summary>Gets or sets the active tier ID.</summary>
        public int LevelId { get; set; }

        /// <summary>Gets or sets the membership start timestamp (UTC).</summary>
        public DateTime FromUtc { get; set; }

        /// <summary>Gets or sets the membership expiry timestamp (UTC).</summary>
        public DateTime UntilUtc { get; set; }

        /// <summary>Gets or sets the last host calendar day key (<c>yyyy-MM-dd</c>) claimed.</summary>
        public string LastDailyClaimDate { get; set; } = string.Empty;

        /// <summary>Gets or sets the timestamp (UTC) of the last daily bonus claim.</summary>
        public DateTime? LastDailyClaimAtUtc { get; set; }

        /// <summary>Gets or sets the host timezone ID used for the last daily bonus claim.</summary>
        public string LastDailyTimeZoneId { get; set; } = string.Empty;
    }

    /// <summary>A pending VIP purchase awaiting debit confirmation or membership application.</summary>
    public sealed class VipPendingPurchase
    {
        /// <summary>Gets or sets the idempotent operation/payment identifier.</summary>
        public string OperationId { get; set; } = string.Empty;

        /// <summary>Gets or sets the quoted offer token (<c>"{levelId}:{days}"</c>).</summary>
        public string OfferToken { get; set; } = string.Empty;

        /// <summary>Gets or sets the quoted VIP level ID.</summary>
        public int LevelId { get; set; }

        /// <summary>Gets or sets the quoted offer duration in days.</summary>
        public int Days { get; set; }

        /// <summary>Gets or sets the quoted coin price.</summary>
        public int Price { get; set; }

        /// <summary>Gets or sets the quoted coin currency.</summary>
        public CashShopCoinType CoinType { get; set; }

        /// <summary>Gets or sets the exact quoted membership start timestamp (UTC).</summary>
        public DateTime TargetFromUtc { get; set; }

        /// <summary>Gets or sets the exact quoted membership expiry timestamp (UTC).</summary>
        public DateTime TargetUntilUtc { get; set; }

        /// <summary>Gets or sets the pending state (<c>PaymentPending</c>, <c>DebitUnknown</c>, or <c>DebitConfirmed</c>).</summary>
        public string Status { get; set; } = PurchaseStatusPaymentPending;

        /// <summary>Gets or sets the durable receipt reference key.</summary>
        public string ReceiptReference { get; set; } = string.Empty;

        /// <summary>Gets or sets when the pending record was created (UTC).</summary>
        public DateTime CreatedAtUtc { get; set; }
    }

    /// <summary>A completed VIP purchase replay record retained permanently across removals.</summary>
    public sealed class VipCompletedPurchase
    {
        /// <summary>Gets or sets the account login name.</summary>
        public string AccountLogin { get; set; } = string.Empty;

        /// <summary>Gets or sets the idempotent operation/payment identifier.</summary>
        public string OperationId { get; set; } = string.Empty;

        /// <summary>Gets or sets the offer token.</summary>
        public string OfferToken { get; set; } = string.Empty;

        /// <summary>Gets or sets the VIP level ID.</summary>
        public int LevelId { get; set; }

        /// <summary>Gets or sets the duration in days.</summary>
        public int Days { get; set; }

        /// <summary>Gets or sets the coin price charged.</summary>
        public int Price { get; set; }

        /// <summary>Gets or sets the coin currency charged.</summary>
        public CashShopCoinType CoinType { get; set; }

        /// <summary>Gets or sets the applied membership start timestamp (UTC).</summary>
        public DateTime FromUtc { get; set; }

        /// <summary>Gets or sets the applied membership expiry timestamp (UTC).</summary>
        public DateTime UntilUtc { get; set; }

        /// <summary>Gets or sets the completion timestamp (UTC).</summary>
        public DateTime CompletedAtUtc { get; set; }

        /// <summary>Gets or sets the durable receipt reference key.</summary>
        public string ReceiptReference { get; set; } = string.Empty;
    }

    /// <summary>A durable daily bonus claim record retained permanently across removals.</summary>
    public sealed class VipDailyClaimRecord
    {
        /// <summary>Gets or sets the account login name.</summary>
        public string AccountLogin { get; set; } = string.Empty;

        /// <summary>Gets or sets the host calendar day key (<c>yyyy-MM-dd</c>).</summary>
        public string HostDayKey { get; set; } = string.Empty;

        /// <summary>Gets or sets the host timezone ID used when claiming.</summary>
        public string HostTimeZoneId { get; set; } = string.Empty;

        /// <summary>Gets or sets the coin currency.</summary>
        public CashShopCoinType CoinType { get; set; }

        /// <summary>Gets or sets the bonus coin amount.</summary>
        public int Amount { get; set; }

        /// <summary>Gets or sets the idempotent grant reference.</summary>
        public string GrantReference { get; set; } = string.Empty;

        /// <summary>Gets or sets the claim state (<c>GrantRecorded</c> or <c>Applied</c>).</summary>
        public string Status { get; set; } = DailyStatusGrantRecorded;

        /// <summary>Gets or sets when the claim was recorded (UTC).</summary>
        public DateTime ClaimedAtUtc { get; set; }
    }

    /// <summary>An audited admin grant or removal entry.</summary>
    public sealed class VipAdminAuditEntry
    {
        /// <summary>Gets or sets the action (<c>Grant</c> or <c>Remove</c>).</summary>
        public string Action { get; set; } = string.Empty;

        /// <summary>Gets or sets the target account login name.</summary>
        public string AccountLogin { get; set; } = string.Empty;

        /// <summary>Gets or sets the acting admin/operator identifier.</summary>
        public string Actor { get; set; } = string.Empty;

        /// <summary>Gets or sets the audit reason.</summary>
        public string Reason { get; set; } = string.Empty;

        /// <summary>Gets or sets the affected VIP level ID.</summary>
        public int LevelId { get; set; }

        /// <summary>Gets or sets the affected expiry timestamp (UTC).</summary>
        public DateTime UntilUtc { get; set; }

        /// <summary>Gets or sets when the admin action occurred (UTC).</summary>
        public DateTime AtUtc { get; set; }
    }
}
