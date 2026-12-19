// <copyright file="VipDailyCoins.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Vip;

using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Threading;
using HNMO.GameLogic.CashShop;
using HNMO.Interfaces;
using HNMO.Persistence;

/// <summary>Records daily bonuses as durable, uniquely referenced positive grants, without overwriting a live account.</summary>
/// <param name="persistence">The account's existing persistence provider.</param>
/// <param name="gameConfiguration">The canonical game configuration.</param>
/// <param name="wallet">The paid entitlement reader.</param>
/// <param name="store">The shared vip section, used only as a day-claim projection.</param>
/// <param name="logger">The operational logger.</param>
/// <param name="coinRewardsAllowed">Whether this season gives free coins: not when its cash shop is off (owner 2026-11-28, classic play).</param>
/// <param name="resolveTimeZone">Optional host timezone resolver; defaults to <see cref="HostSettings.CurrentTimeZone"/>.</param>
/// <param name="realm">Optional explicit realm identifier; defaults to <see cref="SharedCoinRealm.Current"/>.</param>
public sealed class VipDailyCoins(IPersistenceContextProvider persistence, GameConfiguration gameConfiguration, VipWallet wallet, VipStateStore store, ILogger logger, bool coinRewardsAllowed = true, Func<TimeZoneInfo>? resolveTimeZone = null, string? realm = null)
{
    private const string ReceiptKind = "vip-daily-v1";
    private static readonly ConcurrentDictionary<Guid, SemaphoreSlim> Gates = new();
    private readonly Func<TimeZoneInfo> _resolveTimeZone = resolveTimeZone ?? HostSettings.CurrentTimeZone;
    private readonly string _realm = SharedCoinRealm.Resolve(realm);

    /// <summary>Gets the same globally unique credit reference for every character, level and host for one host-zone day.</summary>
    /// <param name="accountId">The persistent account.</param>
    /// <param name="nowUtc">The server's UTC instant.</param>
    /// <param name="timeZone">Optional explicit host time zone.</param>
    /// <returns>The daily reference.</returns>
    public static string ReferenceFor(Guid accountId, DateTime nowUtc, TimeZoneInfo? timeZone = null)
        => $"vipdaily:{accountId:N}:{Day(nowUtc, timeZone ?? HostSettings.CurrentTimeZone())}";

    /// <summary>Reads recognized daily metadata; an ordinary host reason stays ordinary text.</summary>
    /// <param name="reason">The saved reason.</param>
    /// <returns>The daily proof metadata or null.</returns>
    public static VipDailyReceipt? ReadReceipt(string? reason)
    {
        if (reason is null || reason.Length > 4096 || !reason.StartsWith('{'))
        {
            return null;
        }

        try
        {
            var receipt = JsonSerializer.Deserialize<VipDailyReceipt>(reason);
            return receipt is { Kind: ReceiptKind } ? receipt : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Gets the shared helper to resolve the host timezone and canonical host-zone day key.</summary>
    /// <param name="ownedContext">The authenticated account's exclusively owned context.</param>
    /// <param name="account">The authenticated account.</param>
    /// <param name="nowUtc">The server's UTC instant.</param>
    /// <param name="saveLocal">Saves local <paramref name="ownedContext"/> after canonical confirmation.</param>
    /// <param name="settleCanonical">Atomically writes and settles the keyed grant in canonical shared storage.</param>
    /// <param name="cancellationToken">Cancellation before creating the credit.</param>
    /// <returns>The durable reward outcome; <c>DailyPending</c> never claims canonical settlement succeeded.</returns>
    public async ValueTask<VipDailyResult> ClaimSeparateRealmAsync(
        IPlayerContext ownedContext,
        Account account,
        DateTime nowUtc,
        Func<ValueTask<bool>> saveLocal,
        Func<string, CashShopCoinType, int, string?, string?, CancellationToken, ValueTask<SharedDailyOutboxResult?>> settleCanonical,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(saveLocal);
        ArgumentNullException.ThrowIfNull(settleCanonical);
        if (!coinRewardsAllowed || account.GetId() == Guid.Empty || nowUtc.Kind != DateTimeKind.Utc)
        {
            return new("DailyUnavailable");
        }

        var gate = Gates.GetOrAdd(account.GetId(), _ => new(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await this.ClaimSeparateRealmOwnedAsync(ownedContext, account, nowUtc, saveLocal, settleCanonical, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Creates at most one bonus credit; normal coin-grant application performs the later balance update.</summary>
    /// <param name="ownedContext">The authenticated account's exclusively owned context.</param>
    /// <param name="account">The authenticated account.</param>
    /// <param name="nowUtc">The server's UTC instant.</param>
    /// <param name="cancellationToken">Cancellation before creating the credit.</param>
    /// <returns>The durable reward outcome; Pending never means a credit has been confirmed.</returns>
    public async ValueTask<VipDailyResult> ClaimAsync(IPlayerContext ownedContext, Account account, DateTime nowUtc, CancellationToken cancellationToken = default)
    {
        if (!coinRewardsAllowed || account.GetId() == Guid.Empty || nowUtc.Kind != DateTimeKind.Utc)
        {
            return new("DailyUnavailable");
        }

        var gate = Gates.GetOrAdd(account.GetId(), _ => new(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await this.ClaimOwnedAsync(ownedContext, account, nowUtc, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    internal static async ValueTask<CashShopCoinGrant?> FindRecentCrossZoneGrantAsync(
        IPlayerContext context,
        Guid accountId,
        DateTime nowUtc,
        TimeZoneInfo currentZone,
        CancellationToken cancellationToken,
        bool excludeUnapplied = false)
    {
        var recent = await context.GetCashShopCoinHistoryAsync(accountId, 0, 20, cancellationToken).ConfigureAwait(false);
        if (recent is null or { Count: 0 })
        {
            return null;
        }

        foreach (var entry in recent)
        {
            if (entry.AccountId != accountId || entry.Amount <= 0 || !Enum.IsDefined(entry.CoinType))
            {
                continue;
            }

            if (excludeUnapplied && entry.AppliedAt is null)
            {
                continue;
            }

            if (ReadReceipt(entry.Reason) is not { } proof || proof.AccountId != accountId)
            {
                continue;
            }

            var createdUtc = DateTime.SpecifyKind(entry.CreatedAt, DateTimeKind.Utc);
            if (createdUtc <= nowUtc && nowUtc - createdUtc < TimeSpan.FromHours(24)
                && !string.Equals(proof.TimeZoneId ?? HostSettings.ResolveTimeZone(null).Id, currentZone.Id, StringComparison.Ordinal))
            {
                return entry;
            }
        }

        return null;
    }

    private static string Day(DateTime nowUtc, TimeZoneInfo zone) => TimeZoneInfo.ConvertTimeFromUtc(nowUtc, zone).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static bool Matches(CashShopCoinGrant entry, Guid accountId, string day, string reference)
        => entry.AccountId == accountId && entry.Reference == reference && entry.Amount > 0 && Enum.IsDefined(entry.CoinType)
        && ReadReceipt(entry.Reason) is { } proof && proof.AccountId == accountId && proof.SydneyDay == day;

    private async ValueTask<VipDailyResult> ClaimOwnedAsync(IPlayerContext ownedContext, Account account, DateTime nowUtc, CancellationToken cancellationToken)
    {
        var accountId = account.GetId();
        var zone = this._resolveTimeZone();
        var day = Day(nowUtc, zone);
        var reference = ReferenceFor(accountId, nowUtc, zone);
        using (var check = persistence.CreateNewPlayerContext(gameConfiguration))
        {
            if (await check.GetCashShopCoinGrantByReferenceAsync(reference, cancellationToken).ConfigureAwait(false) is { } previous)
            {
                if (!Matches(previous, accountId, day, reference))
                {
                    return new("Conflict");
                }

                this.Remember(account.LoginName, day, nowUtc, zone.Id);
                return new("AlreadyClaimed", previous.Amount);
            }

            if (await FindRecentCrossZoneGrantAsync(check, accountId, nowUtc, zone, cancellationToken).ConfigureAwait(false) is { } crossZone)
            {
                this.Remember(account.LoginName, day, crossZone.CreatedAt, zone.Id);
                return new("AlreadyClaimed", crossZone.Amount);
            }
        }

        lock (store.SyncRoot)
        {
            var loginKey = account.LoginName.Trim().ToUpperInvariant();
            if (store.Data.DailyClaimUtc.TryGetValue(loginKey, out var lastUtc)
                && store.Data.DailyClaimZones.TryGetValue(loginKey, out var lastZone)
                && !string.Equals(lastZone, zone.Id, StringComparison.Ordinal)
                && lastUtc <= nowUtc
                && nowUtc - lastUtc < TimeSpan.FromHours(24))
            {
                return new("AlreadyClaimed");
            }
        }

        if (await wallet.ReadActiveAsync(ownedContext, account, nowUtc, cancellationToken).ConfigureAwait(false) is not { Intent.DailyCoins: > 0 } active
            || !Enum.IsDefined(active.Intent.DailyCoinType))
        {
            return new("DailyUnavailable");
        }

        var bonus = active.Intent.DailyCoins;
        var currency = active.Intent.DailyCoinType;
        long effective = account.GetCashShopCoins(currency);
        var pending = await ownedContext.GetPendingCashShopCoinGrantsAsync(accountId, cancellationToken).ConfigureAwait(false);
        foreach (var entry in pending.Where(value => value.CoinType == currency).OrderBy(value => value.CreatedAt))
        {
            effective = Math.Clamp(effective + entry.Amount, 0, int.MaxValue);
        }

        if (effective + bonus > int.MaxValue)
        {
            return new("BalanceFull");
        }

        try
        {
            using var context = persistence.CreateNewPlayerContext(gameConfiguration);
            if (await context.GetAccountIdByLoginNameAsync(account.LoginName, cancellationToken).ConfigureAwait(false) != accountId)
            {
                return new("DailyUnavailable");
            }

            var credit = context.CreateNew<CashShopCoinGrant>();
            credit.AccountId = accountId;
            credit.Reference = reference;
            credit.CoinType = currency;
            credit.Amount = bonus;
            credit.CreatedAt = nowUtc;
            credit.GrantedBy = "VIP";
            credit.Reason = JsonSerializer.Serialize(new VipDailyReceipt(ReceiptKind, accountId, day, active.Intent.OperationId, active.Intent.NameEn, active.Intent.NameVi, zone.Id, this._realm));
            if (await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false))
            {
                this.Remember(account.LoginName, day, nowUtc, zone.Id);
                return new("DailyApplied", bonus);
            }
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "VIP daily credit {Reference} needs its durable result checked.", reference);
        }

        // Resolve a uniqueness race or an uncertain commit in a different context, never by the failed context's cache.
        using var probe = persistence.CreateNewPlayerContext(gameConfiguration);
        if (await probe.GetCashShopCoinGrantByReferenceAsync(reference, cancellationToken).ConfigureAwait(false) is { } recorded
            && Matches(recorded, accountId, day, reference))
        {
            this.Remember(account.LoginName, day, nowUtc, zone.Id);
            return new("DailyApplied", recorded.Amount);
        }

        return new("DailyPending");
    }

    private async ValueTask<VipDailyResult> ClaimSeparateRealmOwnedAsync(
        IPlayerContext ownedContext,
        Account account,
        DateTime nowUtc,
        Func<ValueTask<bool>> saveLocal,
        Func<string, CashShopCoinType, int, string?, string?, CancellationToken, ValueTask<SharedDailyOutboxResult?>> settleCanonical,
        CancellationToken cancellationToken)
    {
        var accountId = account.GetId();
        var zone = this._resolveTimeZone();
        var day = Day(nowUtc, zone);
        var reference = ReferenceFor(accountId, nowUtc, zone);

        bool wasExistingLocalPending = false;
        CashShopCoinType pendingCurrency;
        int pendingAmount;
        string? pendingReason;

        using (var check = persistence.CreateNewPlayerContext(gameConfiguration))
        {
            if (await check.GetCashShopCoinGrantByReferenceAsync(reference, cancellationToken).ConfigureAwait(false) is { } previous)
            {
                if (!Matches(previous, accountId, day, reference))
                {
                    return new("Conflict");
                }

                if (previous.AppliedAt is not null)
                {
                    this.Remember(account.LoginName, day, DateTime.SpecifyKind(previous.AppliedAt.Value, DateTimeKind.Utc), zone.Id);
                    return new("AlreadyClaimed", previous.Amount);
                }

                wasExistingLocalPending = true;
                pendingCurrency = previous.CoinType;
                pendingAmount = previous.Amount;
                pendingReason = previous.Reason;
            }
            else
            {
                if (await FindRecentCrossZoneGrantAsync(check, accountId, nowUtc, zone, cancellationToken, excludeUnapplied: true).ConfigureAwait(false) is { } crossZone)
                {
                    this.Remember(account.LoginName, day, crossZone.CreatedAt, zone.Id);
                    return new("AlreadyClaimed", crossZone.Amount);
                }

                lock (store.SyncRoot)
                {
                    var loginKey = account.LoginName.Trim().ToUpperInvariant();
                    if (store.Data.DailyClaimUtc.TryGetValue(loginKey, out var lastUtc)
                        && store.Data.DailyClaimZones.TryGetValue(loginKey, out var lastZone)
                        && !string.Equals(lastZone, zone.Id, StringComparison.Ordinal)
                        && lastUtc <= nowUtc
                        && nowUtc - lastUtc < TimeSpan.FromHours(24))
                    {
                        return new("AlreadyClaimed");
                    }
                }

                if (await wallet.ReadActiveAsync(ownedContext, account, nowUtc, cancellationToken).ConfigureAwait(false) is not { Intent.DailyCoins: > 0 } active
                    || !Enum.IsDefined(active.Intent.DailyCoinType))
                {
                    return new("DailyUnavailable");
                }

                var bonus = active.Intent.DailyCoins;
                var currency = active.Intent.DailyCoinType;
                long effective = account.GetCashShopCoins(currency);
                var pending = await ownedContext.GetPendingCashShopCoinGrantsAsync(accountId, cancellationToken).ConfigureAwait(false);
                foreach (var entry in pending.Where(value => value.CoinType == currency).OrderBy(value => value.CreatedAt))
                {
                    effective = Math.Clamp(effective + entry.Amount, 0, int.MaxValue);
                }

                if (effective + bonus > int.MaxValue)
                {
                    return new("BalanceFull");
                }

                var reason = JsonSerializer.Serialize(new VipDailyReceipt(ReceiptKind, accountId, day, active.Intent.OperationId, active.Intent.NameEn, active.Intent.NameVi, zone.Id, this._realm));
                var localCreated = false;
                try
                {
                    using var context = persistence.CreateNewPlayerContext(gameConfiguration);
                    if (await context.GetAccountIdByLoginNameAsync(account.LoginName, cancellationToken).ConfigureAwait(false) != accountId)
                    {
                        return new("DailyUnavailable");
                    }

                    var credit = context.CreateNew<CashShopCoinGrant>();
                    credit.AccountId = accountId;
                    credit.Reference = reference;
                    credit.CoinType = currency;
                    credit.Amount = bonus;
                    credit.CreatedAt = nowUtc;
                    credit.GrantedBy = "VIP";
                    credit.Reason = reason;
                    localCreated = await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (Exception exception)
                {
                    logger.LogWarning(exception, "VIP daily credit {Reference} needs its durable result checked.", reference);
                }

                if (!localCreated)
                {
                    using var probe = persistence.CreateNewPlayerContext(gameConfiguration);
                    if (await probe.GetCashShopCoinGrantByReferenceAsync(reference, cancellationToken).ConfigureAwait(false) is { } recorded
                        && Matches(recorded, accountId, day, reference))
                    {
                        if (recorded.AppliedAt is not null)
                        {
                            this.Remember(account.LoginName, day, DateTime.SpecifyKind(recorded.AppliedAt.Value, DateTimeKind.Utc), zone.Id);
                            return new("AlreadyClaimed", recorded.Amount);
                        }

                        wasExistingLocalPending = true;
                        pendingCurrency = recorded.CoinType;
                        pendingAmount = recorded.Amount;
                        pendingReason = recorded.Reason;
                    }
                    else
                    {
                        return new("DailyPending");
                    }
                }
                else
                {
                    pendingCurrency = currency;
                    pendingAmount = bonus;
                    pendingReason = reason;
                }
            }
        }

        SharedDailyOutboxResult? outbox;
        try
        {
            outbox = await settleCanonical(day, pendingCurrency, pendingAmount, "VIP", pendingReason, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "VIP daily credit {Reference} awaits canonical shared store recovery.", reference);
            return new("DailyPending");
        }

        if (outbox is not { } canonicalResult)
        {
            return new("DailyPending");
        }

        if (!canonicalResult.IsReferenceApplied)
        {
            return canonicalResult.WasBalanceFull ? new("BalanceFull") : new("DailyPending");
        }

        var localRow = await ownedContext.GetCashShopCoinGrantByReferenceAsync(reference, cancellationToken).ConfigureAwait(false);
        if (localRow is not null && localRow.AppliedAt is null)
        {
            localRow.AppliedAt = nowUtc;
        }

        canonicalResult.Balances.ApplyTo(account);
        try
        {
            if (!await saveLocal().ConfigureAwait(false))
            {
                logger.LogWarning("VIP daily credit {Reference} settled canonically but local AppliedAt save will reconcile later.", reference);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(exception, "VIP daily credit {Reference} settled canonically; local AppliedAt save will reconcile later.", reference);
        }

        this.Remember(account.LoginName, day, nowUtc, zone.Id);
        if (!wasExistingLocalPending && !canonicalResult.WasInserted)
        {
            return new("AlreadyClaimed", pendingAmount);
        }

        return new("DailyApplied", pendingAmount);
    }

    private void Remember(string login, string day, DateTime claimedAtUtc, string timeZoneId)
    {
        lock (store.SyncRoot)
        {
            var key = login.Trim().ToUpperInvariant();
            store.Data.DailyClaims[key] = day;
            store.Data.DailyClaimUtc[key] = claimedAtUtc;
            store.Data.DailyClaimZones[key] = timeZoneId;
            try
            {
                store.Save();
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "VIP daily claim projection needs retry; its database credit remains authoritative.");
            }
        }
    }
}
