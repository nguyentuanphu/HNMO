// <copyright file="BankTopUpService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ActivityLog;
using HNMO.GameLogic.PlugIns.TopUpMilestones;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging;

/// <summary>
/// The outcome of a reported transfer.
/// </summary>
public enum BankTopUpResult
{
    /// <summary>The coins were added.</summary>
    Credited,

    /// <summary>This transaction was already turned into coins (a repeated report, or reported by both services).</summary>
    AlreadyCredited,

    /// <summary>The message has no account name after the transfer word.</summary>
    NoAccountInMessage,

    /// <summary>The account named in the message doesn't exist.</summary>
    AccountNotFound,

    /// <summary>The amount is below the minimum.</summary>
    BelowMinimum,

    /// <summary>The transfer names a waiting top-up but brings less than it asked for; the host decides by hand.</summary>
    BelowRequested,

    /// <summary>There's no top-up of this id.</summary>
    NotFound,

    /// <summary>The top-up was rejected (manual confirmation refused; a later transfer still credits it).</summary>
    Rejected,

    /// <summary>The transfer had neither a bank reference nor a provider id; parked for manual review.</summary>
    MissingTransferId,

    /// <summary>The transfer's receiving account or currency did not match the configured bank accounts.</summary>
    WrongRecipientOrCurrency,

    /// <summary>The grant reference already belongs to a different account or conflicting amount/coin type.</summary>
    ReferenceConflict,

    /// <summary>Season 6.3 is off and nothing says which season the payment is for; the host picks it.</summary>
    SeasonRequired,

    /// <summary>Two seasons gave out the same transfer code; the host decides whose payment it is.</summary>
    CodeUsedTwice,
}

/// <summary>Why a waiting top-up couldn't be created for the top-up page.</summary>
public enum BankTopUpCreateResult
{
    /// <summary>Created, or the same waiting one given again.</summary>
    Created,

    /// <summary>Bank top-ups are off or have no account.</summary>
    Off,

    /// <summary>The account doesn't exist.</summary>
    AccountNotFound,

    /// <summary>The amount is below the minimum or above 100,000,000 VND (or yields less than 1 coin).</summary>
    BadAmount,

    /// <summary>The chosen bank account isn't one of the host's.</summary>
    UnknownBankAccount,

    /// <summary>The account or the server has too many waiting top-ups.</summary>
    TooMany,
}

/// <summary>
/// Turns transfers reported by Casso or SePay into cash shop coins for the account named in the transfer
/// message ("HNMO test2"), at the rate of the <see cref="BankTopUpPlugIn"/>. Every bank transaction counts
/// once across pending, direct, and dual-provider reports.
/// </summary>
public class BankTopUpService
{
    /// <summary>The largest amount one top-up may ask for, in VND.</summary>
    public const long MaximumVnd = 100_000_000;

    /// <summary>For so long after a top-up ran out, a slow bank transfer still gives the coins which were shown.</summary>
    private static readonly TimeSpan SlowTransferTime = TimeSpan.FromHours(24);

    /// <summary>Serializes all credit/confirm/resolve operations per state file so pending-vs-direct and dual-provider races cannot double-credit.</summary>
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> StoreGates = new(StringComparer.OrdinalIgnoreCase);

    private readonly CashShopCoinService _coins;
    private readonly ILogger<BankTopUpService> _logger;
    private BankTopUpPendingStore? _pendingStore;
    private readonly IPersistenceContextProvider? _persistence;
    private readonly ISharedPlugInSettingsStore? _sharedPlugInSettings;
    private readonly Func<HostSettings?> _hostSettings;

    /// <summary>
    /// Initializes a new instance of the <see cref="BankTopUpService"/> class.
    /// </summary>
    /// <param name="coins">The cash shop coin service.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="pending">The waiting top-ups; null for the server's state file.</param>
    /// <param name="persistence">Optional persistence provider used to read customized <see cref="TopUpMilestonesConfiguration.FileName"/>.</param>
    /// <param name="sharedPlugInSettings">Optional shared plug-in settings store consulted first for <see cref="TopUpMilestonesPlugIn"/>.</param>
    /// <param name="hostSettings">Reads which seasons are on; null for the host's settings file.</param>
    public BankTopUpService(
        CashShopCoinService coins,
        ILogger<BankTopUpService> logger,
        BankTopUpPendingStore? pending = null,
        IPersistenceContextProvider? persistence = null,
        ISharedPlugInSettingsStore? sharedPlugInSettings = null,
        Func<HostSettings?>? hostSettings = null)
    {
        this._coins = coins;
        this._logger = logger;
        this._pendingStore = pending;
        this._persistence = persistence;
        this._sharedPlugInSettings = sharedPlugInSettings;
        this._hostSettings = hostSettings ?? (static () => HostSettingsStore.TryLoad(HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory), skipGrandfatherCheck: true));
    }

    /// <summary>
    /// Gets a value indicating whether a payment without a season counts for Season 6.3. On the Shared Host only while
    /// that season is on; otherwise the host picks the season when he confirms.
    /// </summary>
    public bool HasDefaultSeason
        => !HnmoSeasonInstance.IsStandaloneSharedHostEnabled() || HnmoSeasonInstance.IsEnabled(this._hostSettings(), HnmoSeasonInstance.SeasonSix);

    /// <summary>
    /// Gets the only season which is on, for a payment without a season; <c>null</c> while Season 6.3 is on (it counts
    /// then) or several others are.
    /// </summary>
    public string? OnlySeason
    {
        get
        {
            if (this.HasDefaultSeason)
            {
                return null;
            }

            var settings = this._hostSettings();
            var on = HnmoSeasonInstance.SecondarySeasons.Select(static s => s.Key).Where(s => HnmoSeasonInstance.IsEnabled(settings, s)).ToList();
            return on.Count == 1 ? on[0] : null;
        }
    }

    /// <summary>Gets the waiting top-ups.</summary>
    public BankTopUpPendingStore Pending => this._pendingStore ??= BankTopUpPendingStore.Open();

    /// <summary>
    /// Finds the account name after the transfer word in a transfer message. Banks often add their own
    /// text, change the case or replace spaces with dots, e.g. "MBVCB.123456.HNMO.test2.CT tu ...".
    /// </summary>
    /// <param name="message">The transfer message.</param>
    /// <param name="prefix">The transfer word, e.g. "HNMO".</param>
    /// <returns>The account name as written, or <c>null</c>.</returns>
    public static string? FindAccountName(string? message, string prefix)
    {
        if (string.IsNullOrWhiteSpace(message) || string.IsNullOrWhiteSpace(prefix))
        {
            return null;
        }

        var match = Regex.Match(
            message,
            $@"(?<![A-Za-z0-9]){Regex.Escape(prefix.Trim())}[\s.\-_:]*([A-Za-z0-9]{{3,10}})(?![A-Za-z0-9])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(5));
        return match.Success ? match.Groups[1].Value : null;
    }

    /// <summary>
    /// The coins an amount buys: whole coins only, the rest is dropped.
    /// </summary>
    /// <param name="amountVnd">The amount in VND.</param>
    /// <param name="vndPerCoin">The VND per coin.</param>
    /// <returns>The coins.</returns>
    public static int CoinsFor(long amountVnd, int vndPerCoin)
    {
        if (amountVnd <= 0 || vndPerCoin <= 0)
        {
            return 0;
        }

        return (int)Math.Min(int.MaxValue, amountVnd / vndPerCoin);
    }

    /// <summary>
    /// The grant reference of a transfer: the bank's reference when known, so that the same transaction
    /// reported by both services counts once; otherwise the service's own id.
    /// </summary>
    /// <param name="transfer">The transfer.</param>
    /// <returns>The reference.</returns>
    public static string ReferenceOf(BankTransfer transfer)
    {
        if (!string.IsNullOrWhiteSpace(transfer.BankReference))
        {
            return $"topup:bank:{transfer.BankReference.Trim().ToUpperInvariant()}";
        }

        if (!string.IsNullOrWhiteSpace(transfer.ProviderId))
        {
            return $"topup:{transfer.Provider.Trim().ToLowerInvariant()}:{transfer.ProviderId.Trim()}";
        }

        // Neither provider id nor bank reference: never invent a random GUID (retries would double-credit).
        return string.Empty;
    }

    /// <summary>
    /// Adds the coins of a reported transfer, or parks uncreditable transfers durably for administrator review.
    /// </summary>
    /// <param name="transfer">The transfer.</param>
    /// <param name="configuration">The top-up configuration.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>What happened.</returns>
    public async ValueTask<BankTopUpResult> CreditAsync(BankTransfer transfer, BankTopUpConfiguration configuration, CancellationToken cancellationToken = default)
    {
        var gate = StoreGates.GetOrAdd(this.Pending.StoreKey, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await this.CreditLockedAsync(transfer, configuration, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// Creates a waiting top-up for the top-up page: the player transfers the amount with its code in the message.
    /// Returns the same <see cref="BankTopUpCreateResult.Created"/> shape for existing and non-existing accounts
    /// so public callers cannot enumerate accounts.
    /// </summary>
    /// <param name="login">The account's login name as the player wrote it.</param>
    /// <param name="amountVnd">The amount.</param>
    /// <param name="bin">The bank id of the chosen host account.</param>
    /// <param name="number">The chosen host account number.</param>
    /// <param name="configuration">The top-up configuration (null when off).</param>
    /// <param name="ticket">The browser's ticket for following it.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <param name="season">The season the player looked at; <c>null</c> for Season 6.3.</param>
    /// <returns>What happened, and the top-up.</returns>
    public async ValueTask<(BankTopUpCreateResult Result, BankTopUpPending? TopUp)> CreatePendingAsync(string login, long amountVnd, string bin, string number, BankTopUpConfiguration? configuration, string ticket, CancellationToken cancellationToken = default, string? season = null)
    {
        if (configuration is null || configuration.UsableAccounts() is not { Count: > 0 } accounts)
        {
            return (BankTopUpCreateResult.Off, null);
        }

        var coins = CoinsFor(amountVnd, configuration.VndPerCoin);
        if (configuration.VndPerCoin < 1 || amountVnd < configuration.MinimumVnd || amountVnd > MaximumVnd || coins < 1)
        {
            return (BankTopUpCreateResult.BadAmount, null);
        }

        if (accounts.FirstOrDefault(a => a.Bin == bin.Trim() && a.Number.Trim() == number.Trim()) is not { } account)
        {
            return (BankTopUpCreateResult.UnknownBankAccount, null);
        }

        var written = login.Trim();
        string? found = null;
        foreach (var candidate in new[] { written, written.ToLowerInvariant(), written.ToUpperInvariant() }.Distinct())
        {
            if (candidate.Length is >= 3 and <= 10 && await this._coins.GetSummaryAsync(candidate, cancellationToken).ConfigureAwait(false) is { } summary)
            {
                found = summary.LoginName;
                break;
            }
        }

        var unverified = found is null;
        var effectiveLogin = found ?? (written.Length > 0 ? written : "unknown");
        season = this.SeasonForNew(season);
        var (topUp, _) = this.Pending.Create(effectiveLogin, amountVnd, coins, account, configuration.TransferPrefix, ticket, DateTime.UtcNow, unverified, season);
        return topUp is null ? (BankTopUpCreateResult.TooMany, null) : (BankTopUpCreateResult.Created, topUp);
    }

    /// <summary>The host saw the transfer: adds the coins of a waiting top-up, once whoever confirms first.</summary>
    /// <param name="id">The top-up's id.</param>
    /// <param name="configuration">The top-up configuration.</param>
    /// <param name="confirmedBy">The admin's name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <param name="season">The season the host picked, when the top-up has none.</param>
    /// <returns>What happened.</returns>
    public async ValueTask<BankTopUpResult> ConfirmPendingAsync(string id, BankTopUpConfiguration configuration, string confirmedBy, CancellationToken cancellationToken = default, string? season = null)
    {
        var gate = StoreGates.GetOrAdd(this.Pending.StoreKey, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (this.Pending.Find(id) is not { } pending)
            {
                return BankTopUpResult.NotFound;
            }

            if (pending.Status == BankTopUpPendingStatus.Credited)
            {
                return BankTopUpResult.AlreadyCredited;
            }

            if (pending.Season == BankTopUpOutbox.UnknownSeason)
            {
                if (string.IsNullOrWhiteSpace(season))
                {
                    return BankTopUpResult.SeasonRequired;
                }

                this.Pending.SetSeason(pending.Id, HnmoSeasonInstance.Parse(season));
            }

            return await this.GrantPendingLockedAsync(
                pending,
                pending.Coins,
                pending.AmountVnd,
                configuration,
                confirmedBy,
                $"Bank transfer {pending.AmountVnd:N0} VND (confirmed by {confirmedBy}, {pending.Code})",
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>The host saw no (or a wrong) transfer: rejects a waiting top-up. A credited one stays credited.</summary>
    /// <param name="id">The top-up's id.</param>
    /// <param name="rejectedBy">The admin's name.</param>
    /// <returns>What happened.</returns>
    public BankTopUpResult RejectPending(string id, string rejectedBy) =>
        this.Pending.Finish(id, BankTopUpPendingStatus.Rejected, rejectedBy, null, DateTime.UtcNow) switch
        {
            null => BankTopUpResult.NotFound,
            BankTopUpPendingStatus.Credited => BankTopUpResult.AlreadyCredited,
            _ => BankTopUpResult.Rejected,
        };

    /// <summary>Resolves a parked transfer by manually crediting the specified account once.</summary>
    /// <param name="parkedId">The parked transfer id.</param>
    /// <param name="targetLogin">The target account login name.</param>
    /// <param name="configuration">The top-up configuration.</param>
    /// <param name="resolvedBy">The administrator's name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <param name="season">The season the host picked; <c>null</c> for the one of its top-up, or Season 6.3 while that is on.</param>
    /// <returns>The resolution outcome.</returns>
    public async ValueTask<BankTopUpResult> ResolveParkedAsync(string parkedId, string targetLogin, BankTopUpConfiguration configuration, string resolvedBy, CancellationToken cancellationToken = default, string? season = null)
    {
        var gate = StoreGates.GetOrAdd(this.Pending.StoreKey, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (this.Pending.FindParked(parkedId) is not { } parked)
            {
                return BankTopUpResult.NotFound;
            }

            if (parked.Status != BankTopUpParkedStatus.NeedsReview)
            {
                return parked.Status == BankTopUpParkedStatus.Resolved ? BankTopUpResult.AlreadyCredited : BankTopUpResult.Rejected;
            }

            if (!string.Equals((parked.Currency ?? string.Empty).Trim(), "VND", StringComparison.OrdinalIgnoreCase))
            {
                this._logger.LogWarning("Top-up parked {ParkedId}: refused automatic VndPerCoin resolution for non-VND currency {Currency}.", parked.Id, parked.Currency);
                return BankTopUpResult.WrongRecipientOrCurrency;
            }

            var written = (targetLogin ?? string.Empty).Trim();
            var requested = string.IsNullOrWhiteSpace(parked.PendingId) ? null : this.Pending.Find(parked.PendingId);
            var isForRequester = string.Equals(requested?.Login, written, StringComparison.OrdinalIgnoreCase);
            var coins = CoinsOf(isForRequester ? requested : null, parked.AmountVnd, configuration, parked.CreatedUtc);
            if (coins < 1)
            {
                return BankTopUpResult.BelowMinimum;
            }

            if (written.Length is < 3 or > 10)
            {
                return BankTopUpResult.AccountNotFound;
            }

            var chosen = string.IsNullOrWhiteSpace(season) && string.IsNullOrEmpty(parked.PendingId) ? this.OnlySeason : null;
            season = chosen ?? (string.IsNullOrWhiteSpace(season) ? this.SeasonOfPending(parked.PendingId) : HnmoSeasonInstance.Parse(season));
            if (season is null or BankTopUpOutbox.UnknownSeason && !this.HasDefaultSeason)
            {
                return BankTopUpResult.SeasonRequired;
            }

            season = season == BankTopUpOutbox.UnknownSeason ? null : season;
            var grantReference = !string.IsNullOrWhiteSpace(parked.TransactionReference)
                ? parked.TransactionReference
                : $"topup:parked:{parked.Id}";
            var providerReference = !string.IsNullOrWhiteSpace(parked.ProviderId)
                ? $"topup:{parked.Provider.Trim().ToLowerInvariant()}:{parked.ProviderId.Trim()}"
                : string.Empty;
            var reason = $"Bank transfer {parked.AmountVnd:N0} VND (manual review by {resolvedBy}, {parked.Provider})";

            foreach (var login in new[] { written, written.ToLowerInvariant(), written.ToUpperInvariant() }.Distinct())
            {
                if (this.Pending.FindReceipt(grantReference, providerReference) is { } priorReceipt)
                {
                    if (!string.Equals(priorReceipt.Login, login, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    this.Pending.ResolveParked(parked.Id, resolvedBy, priorReceipt.Login, coins, DateTime.UtcNow);
                    return BankTopUpResult.AlreadyCredited;
                }

                var (status, _) = await this._coins.GrantAsync(login, configuration.CoinType, coins, reason, grantReference, resolvedBy, cancellationToken).ConfigureAwait(false);
                switch (status)
                {
                    case CashShopCoinGrantStatus.Created:
                        this.Pending.ResolveParked(parked.Id, resolvedBy, login, coins, DateTime.UtcNow);
                        if (this.TopUpOfParked(parked, login, season) is { Status: not BankTopUpPendingStatus.Credited } linked
                            && string.Equals(linked.Login, login, StringComparison.OrdinalIgnoreCase))
                        {
                            this.Pending.Finish(linked.Id, BankTopUpPendingStatus.Credited, resolvedBy, parked.AmountVnd, DateTime.UtcNow, grantReference);
                        }

                        this.Pending.RecordReceipt(new BankTopUpTransferReceipt
                        {
                            GrantReference = grantReference,
                            References = [grantReference, providerReference],
                            Provider = parked.Provider,
                            HasBankReference = !string.IsNullOrWhiteSpace(parked.BankReference),
                            Login = login.ToLowerInvariant(),
                            AmountVnd = parked.AmountVnd,
                            RecipientAccount = (parked.RecipientAccount ?? string.Empty).Trim(),
                            NormalizedMessage = BankTopUpPendingStore.NormalizeMessage(parked.Message),
                            PendingId = parked.PendingId,
                            CreditedUtc = DateTime.UtcNow,
                        });
                        await this.RecordMilestoneAsync(login, parked.AmountVnd, grantReference, $"{resolvedBy} {parked.Provider}", cancellationToken, season).ConfigureAwait(false);
                        RecordTopUpActivity(login, parked.AmountVnd, coins, configuration.CoinType, grantReference, resolvedBy, chosen);
                        return BankTopUpResult.Credited;
                    case CashShopCoinGrantStatus.AlreadyGranted:
                        this.Pending.ResolveParked(parked.Id, resolvedBy, login, coins, DateTime.UtcNow);
                        return BankTopUpResult.AlreadyCredited;
                    case CashShopCoinGrantStatus.ReferenceUsedByOtherAccount:
                    case CashShopCoinGrantStatus.ReferenceConflict:
                        return BankTopUpResult.ReferenceConflict;
                    case CashShopCoinGrantStatus.AccountNotFound:
                        continue;
                }
            }

            if (this.Pending.FindReceipt(grantReference, providerReference) is not null)
            {
                return BankTopUpResult.ReferenceConflict;
            }

            return BankTopUpResult.AccountNotFound;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Dismisses a parked transfer without crediting coins.</summary>
    /// <param name="parkedId">The parked transfer id.</param>
    /// <param name="dismissedBy">The administrator's name.</param>
    /// <returns><see cref="BankTopUpResult.Rejected"/> if dismissed, <see cref="BankTopUpResult.NotFound"/> if missing, or <see cref="BankTopUpResult.AlreadyCredited"/> if already resolved.</returns>
    public BankTopUpResult DismissParked(string parkedId, string dismissedBy)
    {
        var gate = StoreGates.GetOrAdd(this.Pending.StoreKey, static _ => new SemaphoreSlim(1, 1));
        gate.Wait();
        try
        {
            if (this.Pending.FindParked(parkedId) is not { } parked)
            {
                return BankTopUpResult.NotFound;
            }

            if (parked.Status == BankTopUpParkedStatus.Resolved)
            {
                return BankTopUpResult.AlreadyCredited;
            }

            if (this.Pending.DismissParked(parkedId, dismissedBy, DateTime.UtcNow))
            {
                return BankTopUpResult.Rejected;
            }

            return this.Pending.FindParked(parkedId) switch
            {
                null => BankTopUpResult.NotFound,
                { Status: BankTopUpParkedStatus.Resolved } => BankTopUpResult.AlreadyCredited,
                _ => BankTopUpResult.Rejected,
            };
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// The coins of a transfer: the number the player was shown, when the transfer pays a waiting top-up with exactly its
    /// amount, whatever the rate is by now. It holds until <see cref="SlowTransferTime"/> after the top-up ran out. Any other
    /// transfer, also a second one with the code of a credited top-up, is counted with today's rate.
    /// </summary>
    private static int CoinsOf(BankTopUpPending? requested, long amountVnd, BankTopUpConfiguration configuration, DateTime arrivedUtc)
        => requested is not null && requested.Status != BankTopUpPendingStatus.Credited && requested.AmountVnd == amountVnd
            && arrivedUtc < requested.ExpiresUtc + SlowTransferTime
            ? requested.Coins
            : CoinsFor(amountVnd, configuration.VndPerCoin);

    private static string ProviderReferenceOf(BankTransfer transfer) =>
        !string.IsNullOrWhiteSpace(transfer.ProviderId)
            ? $"topup:{transfer.Provider.Trim().ToLowerInvariant()}:{transfer.ProviderId.Trim()}"
            : string.Empty;

    private static void RecordTopUpActivity(string login, long amountVnd, int coins, CashShopCoinType coinType, string reference, string source, string? chosenSeason = null)
    {
        ActivityLogPlugIn.RecordExternal(new ActivityLogEntry
        {
            Id = $"btu-{Guid.NewGuid():N}",
            TimestampUtc = DateTime.UtcNow,
            Kind = ActivityKind.Administration,
            Account = login,
            ItemSummary = $"{coins:N0} {coinType} ({amountVnd:N0} VND)",
            Details = $"Bank top-up confirmed via {source}: {amountVnd:N0} VND -> {coins:N0} {coinType} (ref {reference}).{(chosenSeason is null ? null : $" It names no season: HNMO chose {chosenSeason} by itself, the only one which is on.")}",
        });
    }

    /// <summary>The top-up whose code is in the message of a transfer; none when two seasons gave the same code, then the host chooses.</summary>
    private BankTopUpPending? FindRequested(BankTransfer transfer, BankTopUpConfiguration configuration)
        => BankTopUpPendingStore.CodesIn(transfer.Message, configuration.TransferPrefix)
            .Select(this.Pending.FindByCode)
            .FirstOrDefault(p => p.Count > 0) is [var only] ? only : null;

    private async ValueTask<BankTopUpResult> CreditLockedAsync(BankTransfer transfer, BankTopUpConfiguration configuration, CancellationToken cancellationToken)
    {
        var reference = ReferenceOf(transfer);
        var providerReference = ProviderReferenceOf(transfer);

        if (!string.IsNullOrWhiteSpace(transfer.Currency)
            && !string.Equals(transfer.Currency.Trim(), "VND", StringComparison.OrdinalIgnoreCase))
        {
            this._logger.LogWarning("Top-up {Provider} {Id}: unsupported currency {Currency}; parked for review.", transfer.Provider, transfer.ProviderId, transfer.Currency);
            this.ParkTransfer(transfer, reference, BankTopUpResult.WrongRecipientOrCurrency, null, FindAccountName(transfer.Message, configuration.TransferPrefix));
            return BankTopUpResult.WrongRecipientOrCurrency;
        }

        var configuredAccounts = configuration.UsableAccounts();
        if (!string.IsNullOrWhiteSpace(transfer.RecipientAccount) && configuredAccounts.Count > 0)
        {
            var recipient = transfer.RecipientAccount.Trim();
            if (!configuredAccounts.Any(a => string.Equals(a.Number.Trim(), recipient, StringComparison.OrdinalIgnoreCase)))
            {
                this._logger.LogWarning("Top-up {Provider} {Id}: recipient account {Recipient} does not match any configured bank account; parked for review.", transfer.Provider, transfer.ProviderId, recipient);
                this.ParkTransfer(transfer, reference, BankTopUpResult.WrongRecipientOrCurrency, null, FindAccountName(transfer.Message, configuration.TransferPrefix));
                return BankTopUpResult.WrongRecipientOrCurrency;
            }
        }

        if (transfer.AmountVnd < configuration.MinimumVnd)
        {
            if (this.Pending.FindReceipt(reference, providerReference) is not null)
            {
                // Reported again after the host raised the minimum: it has its coins.
                return BankTopUpResult.AlreadyCredited;
            }

            this._logger.LogWarning("Top-up {Provider} {Id}: {Amount} VND is below the minimum of {Minimum} VND; parked for review.", transfer.Provider, transfer.ProviderId, transfer.AmountVnd, configuration.MinimumVnd);
            var requested = this.FindRequested(transfer, configuration);
            this.ParkTransfer(transfer, reference, BankTopUpResult.BelowMinimum, requested, requested?.Login ?? FindAccountName(transfer.Message, configuration.TransferPrefix));
            return BankTopUpResult.BelowMinimum;
        }

        var coins = CoinsOf(this.FindRequested(transfer, configuration), transfer.AmountVnd, configuration, DateTime.UtcNow);
        if (coins < 1)
        {
            this._logger.LogWarning("Top-up {Provider} {Id}: {Amount} VND yields {Coins} coins at rate {Rate}; parked for review.", transfer.Provider, transfer.ProviderId, transfer.AmountVnd, coins, configuration.VndPerCoin);
            this.ParkTransfer(transfer, reference, BankTopUpResult.BelowMinimum, null, FindAccountName(transfer.Message, configuration.TransferPrefix));
            return BankTopUpResult.BelowMinimum;
        }

        if (string.IsNullOrEmpty(reference))
        {
            this._logger.LogWarning("Top-up {Provider}: {Amount} VND has neither bank reference nor provider id; parked for manual review.", transfer.Provider, transfer.AmountVnd);
            this.ParkTransfer(transfer, string.Empty, BankTopUpResult.MissingTransferId, null, FindAccountName(transfer.Message, configuration.TransferPrefix));
            return BankTopUpResult.MissingTransferId;
        }

        foreach (var code in BankTopUpPendingStore.CodesIn(transfer.Message, configuration.TransferPrefix))
        {
            var sameCode = this.Pending.FindByCode(code);
            var pending = sameCode.Count < 2 ? sameCode.FirstOrDefault() : sameCode.FirstOrDefault(p => IsPaidBy(p, reference, providerReference));
            if (pending is null)
            {
                if (sameCode.Count == 0)
                {
                    continue;
                }

                this._logger.LogWarning("Top-up {Provider} {Id}: {Count} top-ups of different seasons use the code {Code}; parked for review.", transfer.Provider, transfer.ProviderId, sameCode.Count, code);
                this.ParkTransfer(transfer, reference, BankTopUpResult.CodeUsedTwice, null, null, code);
                return BankTopUpResult.CodeUsedTwice;
            }

            if (pending.Season == BankTopUpOutbox.UnknownSeason && pending.Status != BankTopUpPendingStatus.Credited)
            {
                this.ParkTransfer(transfer, reference, BankTopUpResult.SeasonRequired, pending, pending.Login);
                return BankTopUpResult.SeasonRequired;
            }

            if (!string.IsNullOrWhiteSpace(transfer.RecipientAccount)
                && !string.IsNullOrWhiteSpace(pending.Number)
                && !string.Equals(transfer.RecipientAccount.Trim(), pending.Number.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                this._logger.LogWarning("Top-up {Provider} {Id}: recipient account {Recipient} does not match pending {Code} account {Expected}; parked for review.", transfer.Provider, transfer.ProviderId, transfer.RecipientAccount, pending.Code, pending.Number);
                this.ParkTransfer(transfer, reference, BankTopUpResult.WrongRecipientOrCurrency, pending, pending.Login);
                return BankTopUpResult.WrongRecipientOrCurrency;
            }

            if (transfer.AmountVnd < pending.AmountVnd)
            {
                this._logger.LogWarning("Top-up {Provider} {Id}: {Amount} VND for {Code}, which asked for {Requested} VND; parked for review on the Bank top-ups page.", transfer.Provider, transfer.ProviderId, transfer.AmountVnd, pending.Code, pending.AmountVnd);
                this.ParkTransfer(transfer, reference, BankTopUpResult.BelowRequested, pending, pending.Login);
                return BankTopUpResult.BelowRequested;
            }

            return await this.GrantPendingLockedAsync(
                pending,
                coins,
                transfer.AmountVnd,
                configuration,
                transfer.Provider,
                $"Bank transfer {transfer.AmountVnd:N0} VND ({transfer.Provider}, {pending.Code})",
                cancellationToken,
                reference,
                providerReference,
                transfer).ConfigureAwait(false);
        }

        // Without a code nothing says which season it is for. There is no question when only one is on.
        var onlySeason = this.OnlySeason;
        var written = FindAccountName(transfer.Message, configuration.TransferPrefix);
        if (this.Pending.FindReceipt(reference, providerReference) is { } existingReceipt)
        {
            if (written is not null
                && !string.Equals(existingReceipt.Login, written, StringComparison.OrdinalIgnoreCase)
                && await this._coins.GetAccountIdAsync(written, cancellationToken).ConfigureAwait(false) is not null)
            {
                this._logger.LogWarning("Top-up {Provider} {Id}: reference {Reference} already credited to {Owner}, conflicts with {Target}; parked for review.", transfer.Provider, transfer.ProviderId, reference, existingReceipt.Login, written);
                this.ParkTransfer(transfer, reference, BankTopUpResult.ReferenceConflict, null, written);
                return BankTopUpResult.ReferenceConflict;
            }

            this.RecordTransferReceipt(existingReceipt.GrantReference, reference, providerReference, transfer, existingReceipt.Login, existingReceipt.PendingId);
            await this.RecordMilestoneAsync(existingReceipt.Login, transfer.AmountVnd, existingReceipt.GrantReference, $"{transfer.Provider} {transfer.ProviderId}", cancellationToken, this.SeasonOfPending(existingReceipt.PendingId) ?? onlySeason).ConfigureAwait(false);
            return BankTopUpResult.AlreadyCredited;
        }

        if (written is null)
        {
            this._logger.LogWarning("Top-up {Provider} {Id}: {Amount} VND without an account name in the message \"{Message}\"; parked for review.", transfer.Provider, transfer.ProviderId, transfer.AmountVnd, transfer.Message);
            this.ParkTransfer(transfer, reference, BankTopUpResult.NoAccountInMessage, null, null);
            return BankTopUpResult.NoAccountInMessage;
        }

        var normalizedMessage = BankTopUpPendingStore.NormalizeMessage(transfer.Message);
        if (this.Pending.FindRecentCrossProviderMatch(
                transfer.Provider,
                transfer.AmountVnd,
                (transfer.RecipientAccount ?? string.Empty).Trim(),
                normalizedMessage,
                !string.IsNullOrWhiteSpace(transfer.BankReference),
                DateTime.UtcNow) is { } crossReceipt)
        {
            this.RecordTransferReceipt(crossReceipt.GrantReference, reference, providerReference, transfer, crossReceipt.Login, crossReceipt.PendingId);
            await this.RecordMilestoneAsync(crossReceipt.Login, transfer.AmountVnd, crossReceipt.GrantReference, $"{transfer.Provider} {transfer.ProviderId}", cancellationToken, this.SeasonOfPending(crossReceipt.PendingId) ?? onlySeason).ConfigureAwait(false);
            return BankTopUpResult.AlreadyCredited;
        }

        if (onlySeason is null && !this.HasDefaultSeason)
        {
            this._logger.LogInformation("Top-up {Provider} {Id}: {Amount} VND without a code while Season 6.3 is off; parked, the host picks the season.", transfer.Provider, transfer.ProviderId, transfer.AmountVnd);
            this.ParkTransfer(transfer, reference, BankTopUpResult.SeasonRequired, null, written);
            return BankTopUpResult.SeasonRequired;
        }

        var reason = $"Bank transfer {transfer.AmountVnd:N0} VND ({transfer.Provider})";

        // Banks often change the case of the message: try it as written, then lower and upper case.
        foreach (var login in new[] { written, written.ToLowerInvariant(), written.ToUpperInvariant() }.Distinct())
        {
            var (status, _) = await this._coins.GrantAsync(login, configuration.CoinType, coins, reason, reference, transfer.Provider, cancellationToken).ConfigureAwait(false);
            switch (status)
            {
                case CashShopCoinGrantStatus.Created:
                    this.RecordTransferReceipt(reference, reference, providerReference, transfer, login, null);
                    await this.RecordMilestoneAsync(login, transfer.AmountVnd, reference, $"{transfer.Provider} {transfer.ProviderId}", cancellationToken, onlySeason).ConfigureAwait(false);
                    RecordTopUpActivity(login, transfer.AmountVnd, coins, configuration.CoinType, reference, transfer.Provider, onlySeason);
                    this._logger.LogInformation("Top-up {Provider} {Id}: {Amount} VND -> {Coins} {CoinType} for {Login}.", transfer.Provider, transfer.ProviderId, transfer.AmountVnd, coins, configuration.CoinType, login);
                    return BankTopUpResult.Credited;
                case CashShopCoinGrantStatus.AlreadyGranted:
                    this.RecordTransferReceipt(reference, reference, providerReference, transfer, login, null);
                    await this.RecordMilestoneAsync(login, transfer.AmountVnd, reference, $"{transfer.Provider} {transfer.ProviderId}", cancellationToken, onlySeason).ConfigureAwait(false);
                    return BankTopUpResult.AlreadyCredited;
                case CashShopCoinGrantStatus.ReferenceUsedByOtherAccount:
                case CashShopCoinGrantStatus.ReferenceConflict:
                    this._logger.LogWarning("Top-up {Provider} {Id}: reference {Reference} conflicts with an existing grant; parked for review.", transfer.Provider, transfer.ProviderId, reference);
                    this.ParkTransfer(transfer, reference, BankTopUpResult.ReferenceConflict, null, login);
                    return BankTopUpResult.ReferenceConflict;
                case CashShopCoinGrantStatus.AccountNotFound:
                    continue;
            }
        }

        this._logger.LogWarning("Top-up {Provider} {Id}: {Amount} VND for account \"{Login}\", which doesn't exist; parked for review.", transfer.Provider, transfer.ProviderId, transfer.AmountVnd, written);
        this.ParkTransfer(transfer, reference, BankTopUpResult.AccountNotFound, null, written);
        return BankTopUpResult.AccountNotFound;
    }

    private void ParkTransfer(BankTransfer transfer, string transactionReference, BankTopUpResult reason, BankTopUpPending? pending, string? suggestedLogin, string? code = null)
    {
        this.Pending.ParkTransfer(new BankTopUpParkedTransfer
        {
            Provider = transfer.Provider,
            ProviderId = transfer.ProviderId,
            BankReference = transfer.BankReference,
            TransactionReference = transactionReference,
            AmountVnd = transfer.AmountVnd,
            Currency = string.IsNullOrWhiteSpace(transfer.Currency) ? "VND" : transfer.Currency.Trim().ToUpperInvariant(),
            RecipientAccount = (transfer.RecipientAccount ?? string.Empty).Trim(),
            Message = transfer.Message,
            Reason = reason.ToString(),
            PendingId = pending?.Id,
            PendingCode = pending?.Code ?? code,
            SuggestedLogin = suggestedLogin,
            Status = BankTopUpParkedStatus.NeedsReview,
            CreatedUtc = DateTime.UtcNow,
        });
    }

    private void RecordTransferReceipt(string grantReference, string? transactionReference, string? providerReference, BankTransfer? transfer, string login, string? pendingId)
    {
        var refs = new[] { grantReference, transactionReference, providerReference }
            .Where(r => !string.IsNullOrWhiteSpace(r))
            .Select(r => r!)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        this.Pending.RecordReceipt(new BankTopUpTransferReceipt
        {
            GrantReference = grantReference,
            References = refs,
            Provider = transfer?.Provider ?? string.Empty,
            HasBankReference = !string.IsNullOrWhiteSpace(transfer?.BankReference),
            Login = login.Trim().ToLowerInvariant(),
            AmountVnd = transfer?.AmountVnd ?? 0,
            RecipientAccount = (transfer?.RecipientAccount ?? string.Empty).Trim(),
            NormalizedMessage = BankTopUpPendingStore.NormalizeMessage(transfer?.Message),
            PendingId = pendingId,
            CreditedUtc = DateTime.UtcNow,
        });
    }

    private static bool IsPaidBy(BankTopUpPending topUp, params string?[] references)
        => references.Any(r => !string.IsNullOrWhiteSpace(r) && (topUp.TransactionReference == r || topUp.AdditionalTransactionReferences.Contains(r)));

    /// <summary>
    /// The season of a new top-up: what the page says, else Season 6.3 while it is on, else the only one which is on.
    /// </summary>
    private string? SeasonForNew(string? asked)
    {
        return asked is not null || this.HasDefaultSeason ? asked : this.OnlySeason ?? BankTopUpOutbox.UnknownSeason;
    }

    /// <summary>The waiting top-up a parked transfer pays, so that it can't be confirmed once more by hand.</summary>
    private BankTopUpPending? TopUpOfParked(BankTopUpParkedTransfer parked, string login, string? season)
    {
        if (!string.IsNullOrWhiteSpace(parked.PendingId))
        {
            return this.Pending.Find(parked.PendingId);
        }

        return string.IsNullOrWhiteSpace(parked.PendingCode)
            ? null
            : this.Pending.FindByCode(parked.PendingCode)
                .Where(p => string.Equals(p.Login, login, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(p => BankTopUpOutbox.SeasonOf(p.Season) == BankTopUpOutbox.SeasonOf(season))
                .ThenByDescending(p => p.AmountVnd == parked.AmountVnd)
                .FirstOrDefault();
    }

    private string? SeasonOfPending(string? id) => string.IsNullOrEmpty(id) ? null : this.Pending.Find(id)?.Season;

    private async ValueTask RecordMilestoneAsync(string login, long amountVnd, string reference, string source, CancellationToken cancellationToken, string? season = null)
    {
        var milestoneCfg = new TopUpMilestonesConfiguration();
        var rawConfig = default(string);
        var handledByShared = false;
        var sharedStore = this._sharedPlugInSettings ?? SharedPlugInSettingsRegistry.Current;
        if (sharedStore is not null)
        {
            var sharedRow = await sharedStore.GetAsync(typeof(TopUpMilestonesPlugIn).GUID, cancellationToken).ConfigureAwait(false);
            if (sharedRow is not null)
            {
                if (!sharedRow.IsActive)
                {
                    return;
                }

                rawConfig = sharedRow.CustomConfiguration;
                handledByShared = true;
            }
        }

        if (!handledByShared && rawConfig is null && this._persistence is not null)
        {
            using var context = this._persistence.CreateNewTypedContext(typeof(PlugInConfiguration), false);
            var configs = await context.GetAsync<PlugInConfiguration>(cancellationToken).ConfigureAwait(false);
            var matchingConfigs = configs.Where(c => c.TypeId == typeof(TopUpMilestonesPlugIn).GUID).ToList();
            if (matchingConfigs.Count > 1)
            {
                this._logger.LogWarning("Found {Count} PlugInConfiguration entries for TopUpMilestonesPlugIn; using the first one.", matchingConfigs.Count);
            }

            rawConfig = matchingConfigs.FirstOrDefault()?.CustomConfiguration;
        }

        if (!string.IsNullOrWhiteSpace(rawConfig))
        {
            try
            {
                var wrapper = new PlugInConfiguration { CustomConfiguration = rawConfig };
                if (wrapper.GetConfiguration<TopUpMilestonesConfiguration>(null) is { } parsed)
                {
                    milestoneCfg = parsed;
                }
            }
            catch
            {
                try
                {
                    if (JsonNode.Parse(rawConfig) is JsonObject obj
                        && (obj["FileName"]?.GetValue<string>() ?? obj["fileName"]?.GetValue<string>()) is { Length: > 0 } customFile)
                    {
                        milestoneCfg.FileName = customFile;
                    }
                }
                catch (Exception parseEx) when (parseEx is JsonException or InvalidOperationException or FormatException)
                {
                    this._logger.LogWarning(parseEx, "Ignoring malformed TopUpMilestonesPlugIn configuration; using default milestone store.");
                }
            }
        }

        if (HnmoSeasonInstance.IsStandaloneSharedHostEnabled()
            || (!string.IsNullOrEmpty(season) && !string.Equals(season, HnmoSeasonInstance.Current, StringComparison.OrdinalIgnoreCase)))
        {
            // The milestones belong to the season, which counts it when it is on.
            BankTopUpOutbox.Add(HnmoStateOwnership.PaidTopUpsSection, new BankPaidEntry
            {
                Reference = reference,
                Season = BankTopUpOutbox.SeasonOf(season),
                Login = login,
                AmountVnd = amountVnd,
                Note = source,
                PaidUtc = DateTime.UtcNow,
            }, this.Pending.StoreKey);
            return;
        }

        var fileName = string.IsNullOrWhiteSpace(milestoneCfg.FileName) ? TopUpMilestonesConfiguration.DefaultFileName : milestoneCfg.FileName;
        var milestoneStore = TopUpMilestoneStore.Open(fileName);
        var milestoneEngine = new TopUpMilestoneEngine(milestoneCfg, milestoneStore, enabled: true);
        milestoneEngine.RecordTopUp(login, amountVnd, reference, source, DateTime.UtcNow);
        lock (milestoneStore.Lock)
        {
            milestoneStore.SaveIfChanged();
        }
    }

    private async ValueTask<BankTopUpResult> GrantPendingLockedAsync(
        BankTopUpPending pending,
        int coins,
        long amountVnd,
        BankTopUpConfiguration configuration,
        string by,
        string reason,
        CancellationToken cancellationToken,
        string? transactionReference = null,
        string? providerReference = null,
        BankTransfer? transfer = null)
    {
        var current = this.Pending.Find(pending.Id) ?? pending;
        if (coins < 1)
        {
            if (transfer is not null && !string.IsNullOrWhiteSpace(transactionReference))
            {
                this.ParkTransfer(transfer, transactionReference, BankTopUpResult.BelowMinimum, current, current.Login);
            }

            return BankTopUpResult.BelowMinimum;
        }

        // Check global transfer dedupe across BankTopUpPendingStore receipts and CashShopCoinGrant before deciding.
        if (this.Pending.FindReceipt(transactionReference, providerReference) is { } priorReceipt)
        {
            if (!string.Equals(priorReceipt.Login, current.Login, StringComparison.OrdinalIgnoreCase))
            {
                this._logger.LogWarning("Top-up {Code}: transfer reference {Reference} already credited to {Owner}; parked as conflict.", current.Code, transactionReference, priorReceipt.Login);
                if (transfer is not null && !string.IsNullOrWhiteSpace(transactionReference))
                {
                    this.ParkTransfer(transfer, transactionReference, BankTopUpResult.ReferenceConflict, current, current.Login);
                }

                return BankTopUpResult.ReferenceConflict;
            }

            if (current.Status != BankTopUpPendingStatus.Credited)
            {
                this.Pending.Finish(current.Id, BankTopUpPendingStatus.Credited, by, amountVnd, DateTime.UtcNow, transactionReference);
            }

            this.Pending.AddPendingTransactionReference(current.Id, transactionReference);
            this.RecordTransferReceipt(priorReceipt.GrantReference, transactionReference, providerReference, transfer, current.Login, current.Id);
            await this.RecordMilestoneAsync(current.Login, amountVnd, priorReceipt.GrantReference, $"{by} {current.Code}", cancellationToken, current.Season).ConfigureAwait(false);
            return BankTopUpResult.AlreadyCredited;
        }

        foreach (var checkRef in new[] { transactionReference, providerReference }.Where(r => !string.IsNullOrWhiteSpace(r)))
        {
            if (await this._coins.FindGrantByReferenceAsync(checkRef!, cancellationToken).ConfigureAwait(false) is { } dbGrant)
            {
                var accountId = await this._coins.GetAccountIdAsync(current.Login, cancellationToken).ConfigureAwait(false);
                if (accountId is null || dbGrant.AccountId != accountId.Value)
                {
                    this._logger.LogWarning("Top-up {Code}: transfer reference {Reference} already used by another account in database; parked as conflict.", current.Code, checkRef);
                    if (transfer is not null)
                    {
                        this.ParkTransfer(transfer, transactionReference ?? checkRef!, BankTopUpResult.ReferenceConflict, current, current.Login);
                    }

                    return BankTopUpResult.ReferenceConflict;
                }

                if (current.Status != BankTopUpPendingStatus.Credited)
                {
                    this.Pending.Finish(current.Id, BankTopUpPendingStatus.Credited, by, amountVnd, DateTime.UtcNow, transactionReference);
                }

                this.Pending.AddPendingTransactionReference(current.Id, transactionReference);
                this.RecordTransferReceipt(checkRef!, transactionReference, providerReference, transfer, current.Login, current.Id);
                await this.RecordMilestoneAsync(current.Login, amountVnd, checkRef!, $"{by} {current.Code}", cancellationToken, current.Season).ConfigureAwait(false);
                return BankTopUpResult.AlreadyCredited;
            }
        }

        string reference;
        var markPendingCredited = true;

        if (current.Status == BankTopUpPendingStatus.Credited)
        {
            if (string.IsNullOrWhiteSpace(transactionReference)
                || string.IsNullOrWhiteSpace(current.TransactionReference)
                || string.Equals(current.TransactionReference, transactionReference, StringComparison.Ordinal)
                || current.AdditionalTransactionReferences.Contains(transactionReference, StringComparer.Ordinal)
                || (!string.IsNullOrWhiteSpace(providerReference)
                    && (string.Equals(current.TransactionReference, providerReference, StringComparison.Ordinal)
                        || current.AdditionalTransactionReferences.Contains(providerReference, StringComparer.Ordinal))))
            {
                this.Pending.AddPendingTransactionReference(current.Id, transactionReference);
                this.RecordTransferReceipt(current.Reference, transactionReference, providerReference, transfer, current.Login, current.Id);
                return BankTopUpResult.AlreadyCredited;
            }

            var currentIsBankRef = current.TransactionReference.StartsWith("topup:bank:", StringComparison.Ordinal);
            var incomingIsBankRef = transactionReference.StartsWith("topup:bank:", StringComparison.Ordinal);

            // When at least one report for an already-credited pending top-up lacks a bank reference
            // and the amount matches (dual-provider report or same-provider retry with a new provider id),
            // treat the second report as AlreadyCredited so we never double-credit.
            if ((!currentIsBankRef || !incomingIsBankRef)
                && amountVnd == (current.ReceivedVnd ?? current.AmountVnd))
            {
                this.Pending.AddPendingTransactionReference(current.Id, transactionReference);
                this.Pending.AddPendingTransactionReference(current.Id, providerReference);
                this.RecordTransferReceipt(current.Reference, transactionReference, providerReference, transfer, current.Login, current.Id);
                return BankTopUpResult.AlreadyCredited;
            }

            // A second, distinct bank transaction reused the same transfer code: credit it under its own transaction reference.
            reference = transactionReference;
            markPendingCredited = false;
        }
        else
        {
            reference = current.Reference;
        }

        var (status, _) = await this._coins.GrantAsync(current.Login, configuration.CoinType, coins, reason, reference, by, cancellationToken).ConfigureAwait(false);
        switch (status)
        {
            case CashShopCoinGrantStatus.Created:
                if (markPendingCredited)
                {
                    this.Pending.Finish(current.Id, BankTopUpPendingStatus.Credited, by, amountVnd, DateTime.UtcNow, transactionReference);
                }

                this.RecordTransferReceipt(reference, transactionReference, providerReference, transfer, current.Login, current.Id);
                await this.RecordMilestoneAsync(current.Login, amountVnd, reference, $"{by} {current.Code}", cancellationToken, current.Season).ConfigureAwait(false);
                RecordTopUpActivity(current.Login, amountVnd, coins, configuration.CoinType, reference, by);
                this._logger.LogInformation("Top-up {Code}: {Amount} VND -> {Coins} {CoinType} for {Login} ({By}).", current.Code, amountVnd, coins, configuration.CoinType, current.Login, by);
                return BankTopUpResult.Credited;
            case CashShopCoinGrantStatus.AlreadyGranted:
                if (markPendingCredited)
                {
                    this.Pending.Finish(current.Id, BankTopUpPendingStatus.Credited, by, amountVnd, DateTime.UtcNow, transactionReference);
                }

                this.RecordTransferReceipt(reference, transactionReference, providerReference, transfer, current.Login, current.Id);
                await this.RecordMilestoneAsync(current.Login, amountVnd, reference, $"{by} {current.Code}", cancellationToken, current.Season).ConfigureAwait(false);
                return BankTopUpResult.AlreadyCredited;
            case CashShopCoinGrantStatus.ReferenceUsedByOtherAccount:
            case CashShopCoinGrantStatus.ReferenceConflict:
                this._logger.LogWarning("Top-up {Code}: grant reference {Reference} conflicts with an existing grant; leaving top-up uncredited.", current.Code, reference);
                if (transfer is not null)
                {
                    this.ParkTransfer(transfer, transactionReference ?? reference, BankTopUpResult.ReferenceConflict, current, current.Login);
                }

                return BankTopUpResult.ReferenceConflict;
            default:
                this._logger.LogWarning("Top-up {Code}: the account {Login} no longer exists; not credited.", current.Code, current.Login);
                if (transfer is not null)
                {
                    this.ParkTransfer(transfer, transactionReference ?? reference, BankTopUpResult.AccountNotFound, current, current.Login);
                }

                return BankTopUpResult.AccountNotFound;
        }
    }
}
