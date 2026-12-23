// <copyright file="BankTopUpPendingStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

/// <summary>
/// The top-ups players asked for (<see cref="BankTopUpPending"/>), parked transfers needing review
/// (<see cref="BankTopUpParkedTransfer"/>), and provider-independent dedupe receipts
/// (<see cref="BankTopUpTransferReceipt"/>), in the state file, changed under its lock.
/// </summary>
public sealed class BankTopUpPendingStore
{
    /// <summary>How long a code shows as waiting.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);

    /// <summary>How long two reports from different providers without matching bank references are treated as the same transfer.</summary>
    public static readonly TimeSpan CrossProviderWindow = TimeSpan.FromMinutes(15);

    /// <summary>Waiting top-ups an account may have at once.</summary>
    public const int OpenPerAccount = 3;

    /// <summary>Waiting top-ups of all accounts at once.</summary>
    public const int OpenInAll = 1000;

    private const string SectionKey = "bankTopUps";
    private const string UnverifiedSectionKey = "bankTopUpUnverified";
    private const string ParkedSectionKey = "bankTopUpParked";
    private const string ReceiptsSectionKey = "bankTopUpReceipts";
    private const string TakenSectionKey = HNMO.Interfaces.HnmoStateOwnership.TakenTopUpsSection;
    private const string CodeAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    private const int KeptDone = 2000;
    private const int MaxUnverified = 200;
    private const int MaxReceipts = 5000;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    private readonly HnmoStateStore _store;

    private BankTopUpPendingStore(HnmoStateStore store)
    {
        this._store = store;
    }

    /// <summary>Gets the resolved state file path key used for cross-service locking.</summary>
    public string StoreKey => this._store.FilePath;

    /// <summary>Why a top-up couldn't be created.</summary>
    public enum CreateRefusal
    {
        /// <summary>Created (or the same waiting one given again).</summary>
        None,

        /// <summary>The account has <see cref="OpenPerAccount"/> waiting top-ups.</summary>
        TooManyForAccount,

        /// <summary>The server has <see cref="OpenInAll"/> waiting top-ups.</summary>
        TooManyInAll,
    }

    /// <summary>Opens the store of the server's state file.</summary>
    /// <param name="filePath">The state file; null for the default.</param>
    /// <returns>The store.</returns>
    public static BankTopUpPendingStore Open(string? filePath = null)
    {
        var store = HnmoStateStore.OpenHostOwned(filePath ?? HnmoStateStore.StateFileName)
            ?? new HnmoStateStore(Path.Combine(Path.GetTempPath(), $"hnmo-topups-{Guid.NewGuid():N}.json"));
        return new BankTopUpPendingStore(store);
    }

    /// <summary>The hash under which a browser's ticket is kept (the ticket itself never is).</summary>
    /// <param name="ticket">The ticket.</param>
    /// <returns>The lower-case hex SHA-256.</returns>
    public static string HashTicket(string ticket) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(ticket)));

    /// <summary>Normalizes a transfer message for cross-provider dedupe when a bank reference is omitted.</summary>
    /// <param name="message">The raw transfer message.</param>
    /// <returns>The normalized lower-case collapsed message.</returns>
    public static string NormalizeMessage(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return string.Empty;
        }

        return Regex.Replace(message.Trim(), @"\s+", " ", RegexOptions.CultureInvariant).ToLowerInvariant();
    }

    /// <summary>
    /// Finds a transfer code (prefix + 6 letters/digits) in a transfer message, however the bank wrote it
    /// ("HNMO7K3QX2", "hnmo 7k3qx2", "MBVCB.123.HNMO.7K3QX2.CT tu ...").
    /// </summary>
    /// <param name="message">The transfer message.</param>
    /// <param name="prefix">The transfer word.</param>
    /// <returns>The candidate codes in upper case, in order.</returns>
    public static IEnumerable<string> CodesIn(string? message, string prefix)
    {
        if (string.IsNullOrWhiteSpace(message) || string.IsNullOrWhiteSpace(prefix))
        {
            yield break;
        }

        var word = prefix.Trim().ToUpperInvariant();
        foreach (Match match in Regex.Matches(
                     message,
                     $@"(?<![A-Za-z0-9]){Regex.Escape(prefix.Trim())}[\s.\-_:]*([A-Za-z0-9]{{6}})(?![A-Za-z0-9])",
                     RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
                     TimeSpan.FromMilliseconds(100)))
        {
            yield return word + match.Groups[1].Value.ToUpperInvariant();
        }
    }

    /// <summary>
    /// Creates a waiting top-up, or gives the same waiting one again when the account asks for the same amount
    /// at the same bank account.
    /// </summary>
    /// <param name="login">The account's login name (checked by the caller).</param>
    /// <param name="amountVnd">The amount.</param>
    /// <param name="coins">The coins it buys.</param>
    /// <param name="account">The host's bank account.</param>
    /// <param name="prefix">The transfer word.</param>
    /// <param name="ticket">The browser's ticket for following it.</param>
    /// <param name="nowUtc">The time.</param>
    /// <param name="unverified">Whether the account login was not found (isolated from verified <see cref="OpenInAll"/> quota to prevent DoS and enumeration).</param>
    /// <param name="season">The season the player looked at; <c>null</c> for Season 6.3.</param>
    /// <returns>The top-up, or why not.</returns>
    public (BankTopUpPending? TopUp, CreateRefusal Refusal) Create(string login, long amountVnd, int coins, BankTopUpAccount account, string prefix, string ticket, DateTime nowUtc, bool unverified = false, string? season = null)
    {
        var ticketHash = HashTicket(ticket);
        var key = login.Trim().ToLowerInvariant();
        lock (this._store.SyncRoot)
        {
            var items = this._store.ReadSection<List<BankTopUpPending>>(SectionKey, JsonOptions) ?? [];
            var unverifiedItems = this._store.ReadSection<List<BankTopUpPending>>(UnverifiedSectionKey, JsonOptions) ?? [];
            var targetList = unverified ? unverifiedItems : items;
            var open = targetList.Where(p => p.IsOpen(nowUtc)).ToList();
            var same = open.FirstOrDefault(p => p.Login.Equals(key, StringComparison.OrdinalIgnoreCase)
                && p.AmountVnd == amountVnd && p.Bin == account.Bin && p.Number == account.Number.Trim() && p.Season == (season ?? string.Empty));
            if (same is not null)
            {
                if (!same.TicketHashes.Contains(ticketHash) && same.TicketHashes.Count < 5)
                {
                    same.TicketHashes.Add(ticketHash);
                }

                this._store.WriteSection(unverified ? UnverifiedSectionKey : SectionKey, targetList, JsonOptions);
                return (same, CreateRefusal.None);
            }

            if (open.Count(p => p.Login.Equals(key, StringComparison.OrdinalIgnoreCase)) >= OpenPerAccount)
            {
                return (null, CreateRefusal.TooManyForAccount);
            }

            if (!unverified && open.Count >= OpenInAll)
            {
                return (null, CreateRefusal.TooManyInAll);
            }

            var word = prefix.Trim().ToUpperInvariant();
            string code;
            do
            {
                code = word + RandomNumberGenerator.GetString(CodeAlphabet, 6);
            }
            while (items.Any(p => p.Code == code) || unverifiedItems.Any(p => p.Code == code));

            var created = new BankTopUpPending
            {
                Id = Guid.NewGuid().ToString("N"),
                Code = code,
                Login = key,
                AmountVnd = amountVnd,
                Coins = coins,
                Bin = account.Bin,
                Number = account.Number.Trim(),
                CreatedUtc = nowUtc,
                ExpiresUtc = nowUtc + Lifetime,
                TicketHashes = [ticketHash],
                Unverified = unverified,
                Season = season ?? string.Empty,
            };
            targetList.Add(created);
            if (unverified)
            {
                while (targetList.Count > MaxUnverified)
                {
                    targetList.RemoveAt(0);
                }
            }
            else
            {
                Trim(targetList);
            }

            this._store.WriteSection(unverified ? UnverifiedSectionKey : SectionKey, targetList, JsonOptions);
            return (created, CreateRefusal.None);
        }
    }

    /// <summary>All verified top-ups, newest first.</summary>
    /// <returns>The top-ups.</returns>
    public List<BankTopUpPending> All() => this.Read(items => items.OrderByDescending(p => p.CreatedUtc).ToList());

    /// <summary>The top-up of an id.</summary>
    /// <param name="id">The id.</param>
    /// <returns>The top-up, or null.</returns>
    public BankTopUpPending? Find(string id)
    {
        lock (this._store.SyncRoot)
        {
            var items = this._store.ReadSection<List<BankTopUpPending>>(SectionKey, JsonOptions) ?? [];
            if (items.FirstOrDefault(p => p.Id == id) is { } found)
            {
                return found;
            }

            var unverified = this._store.ReadSection<List<BankTopUpPending>>(UnverifiedSectionKey, JsonOptions) ?? [];
            return unverified.FirstOrDefault(p => p.Id == id);
        }
    }

    /// <summary>
    /// The top-ups of a transfer code. New codes are unique; two only share one when seasons made them before the Shared
    /// Host kept all top-ups.
    /// </summary>
    /// <param name="code">The code.</param>
    /// <returns>The top-ups.</returns>
    public List<BankTopUpPending> FindByCode(string code)
    {
        var trimmed = code.Trim();
        lock (this._store.SyncRoot)
        {
            var items = this._store.ReadSection<List<BankTopUpPending>>(SectionKey, JsonOptions) ?? [];
            var unverified = this._store.ReadSection<List<BankTopUpPending>>(UnverifiedSectionKey, JsonOptions) ?? [];
            return items.Concat(unverified).Where(p => p.Code.Equals(trimmed, StringComparison.OrdinalIgnoreCase)).ToList();
        }
    }

    /// <summary>Sets the season which counts a top-up, when the player's page didn't say it.</summary>
    /// <param name="id">The id.</param>
    /// <param name="season">The season the host picked.</param>
    public void SetSeason(string id, string season)
    {
        lock (this._store.SyncRoot)
        {
            foreach (var section in new[] { SectionKey, UnverifiedSectionKey })
            {
                var items = this._store.ReadSection<List<BankTopUpPending>>(section, JsonOptions) ?? [];
                if (items.FirstOrDefault(p => p.Id == id) is { Status: not BankTopUpPendingStatus.Credited } item)
                {
                    item.Season = season;
                    this._store.WriteSection(section, items, JsonOptions);
                    return;
                }
            }
        }
    }

    /// <summary>The top-ups a browser follows.</summary>
    /// <param name="tickets">The browser's tickets (at most 10 are looked at).</param>
    /// <returns>The top-ups, newest first.</returns>
    public List<BankTopUpPending> ForTickets(IEnumerable<string> tickets)
    {
        var hashes = tickets.Where(t => t.Length is >= 16 and <= 100).Take(10).Select(HashTicket).ToHashSet();
        lock (this._store.SyncRoot)
        {
            var items = this._store.ReadSection<List<BankTopUpPending>>(SectionKey, JsonOptions) ?? [];
            var unverified = this._store.ReadSection<List<BankTopUpPending>>(UnverifiedSectionKey, JsonOptions) ?? [];
            return items.Concat(unverified)
                .Concat(this.TakenOver())
                .Where(p => p.TicketHashes.Any(hashes.Contains))
                .OrderByDescending(p => p.CreatedUtc)
                .ToList();
        }
    }

    /// <summary>Marks a top-up credited or rejected once: a top-up already done keeps its first outcome.</summary>
    /// <param name="id">The id.</param>
    /// <param name="status">Credited or rejected.</param>
    /// <param name="by">Who.</param>
    /// <param name="receivedVnd">The amount a service reported, if any.</param>
    /// <param name="nowUtc">The time.</param>
    /// <param name="transactionReference">The bank/provider reference of the transfer, if any.</param>
    /// <returns>The status before, or null when there's no such top-up.</returns>
    public BankTopUpPendingStatus? Finish(string id, BankTopUpPendingStatus status, string by, long? receivedVnd, DateTime nowUtc, string? transactionReference = null)
    {
        lock (this._store.SyncRoot)
        {
            var section = SectionKey;
            var items = this._store.ReadSection<List<BankTopUpPending>>(section, JsonOptions) ?? [];
            var item = items.FirstOrDefault(p => p.Id == id);
            if (item is null)
            {
                section = UnverifiedSectionKey;
                items = this._store.ReadSection<List<BankTopUpPending>>(section, JsonOptions) ?? [];
                item = items.FirstOrDefault(p => p.Id == id);
                if (item is null)
                {
                    return null;
                }
            }

            var before = item.Status;

            // A transfer that arrives for a rejected top-up still credits it (the money is there),
            // but Credited is terminal and Rejected never transitions back to Pending or Rejected.
            if (before == BankTopUpPendingStatus.Credited
                || (before == BankTopUpPendingStatus.Rejected && status != BankTopUpPendingStatus.Credited))
            {
                return before;
            }

            item.Status = status;
            item.DoneUtc = nowUtc;
            item.DoneBy = by;
            item.ReceivedVnd = receivedVnd ?? item.ReceivedVnd;
            if (!string.IsNullOrWhiteSpace(transactionReference))
            {
                item.TransactionReference ??= transactionReference;
                if (!item.AdditionalTransactionReferences.Contains(transactionReference, StringComparer.Ordinal))
                {
                    item.AdditionalTransactionReferences.Add(transactionReference);
                }
            }

            this._store.WriteSection(section, items, JsonOptions);
            return before;
        }
    }

    /// <summary>Records an additional transaction reference alias on an already-credited pending top-up.</summary>
    /// <param name="pendingId">The pending top-up id.</param>
    /// <param name="transactionReference">The transaction reference to associate.</param>
    public void AddPendingTransactionReference(string pendingId, string? transactionReference)
    {
        if (string.IsNullOrWhiteSpace(transactionReference))
        {
            return;
        }

        lock (this._store.SyncRoot)
        {
            var section = SectionKey;
            var items = this._store.ReadSection<List<BankTopUpPending>>(section, JsonOptions) ?? [];
            var item = items.FirstOrDefault(p => p.Id == pendingId);
            if (item is null)
            {
                section = UnverifiedSectionKey;
                items = this._store.ReadSection<List<BankTopUpPending>>(section, JsonOptions) ?? [];
                item = items.FirstOrDefault(p => p.Id == pendingId);
                if (item is null)
                {
                    return;
                }
            }

            var changed = false;
            if (string.IsNullOrWhiteSpace(item.TransactionReference))
            {
                item.TransactionReference = transactionReference;
                changed = true;
            }

            if (!item.AdditionalTransactionReferences.Contains(transactionReference, StringComparer.Ordinal))
            {
                item.AdditionalTransactionReferences.Add(transactionReference);
                changed = true;
            }

            if (changed)
            {
                this._store.WriteSection(section, items, JsonOptions);
            }
        }
    }

    /// <summary>Records a provider-independent dedupe receipt for a credited bank transfer.</summary>
    /// <param name="receipt">The receipt.</param>
    public void RecordReceipt(BankTopUpTransferReceipt receipt)
    {
        lock (this._store.SyncRoot)
        {
            var receipts = this._store.ReadSection<List<BankTopUpTransferReceipt>>(ReceiptsSectionKey, JsonOptions) ?? [];
            var refs = receipt.References.Where(r => !string.IsNullOrWhiteSpace(r)).Distinct(StringComparer.Ordinal).ToList();
            if (!string.IsNullOrWhiteSpace(receipt.GrantReference) && !refs.Contains(receipt.GrantReference, StringComparer.Ordinal))
            {
                refs.Add(receipt.GrantReference);
            }

            var existing = receipts.FirstOrDefault(r =>
                (!string.IsNullOrWhiteSpace(receipt.GrantReference) && string.Equals(r.GrantReference, receipt.GrantReference, StringComparison.Ordinal))
                || r.References.Any(x => refs.Contains(x, StringComparer.Ordinal)));
            if (existing is not null)
            {
                foreach (var r in refs)
                {
                    if (!existing.References.Contains(r, StringComparer.Ordinal))
                    {
                        existing.References.Add(r);
                    }
                }

                if (receipt.HasBankReference)
                {
                    existing.HasBankReference = true;
                }
            }
            else
            {
                receipt.References = refs;
                receipts.Add(receipt);
                while (receipts.Count > MaxReceipts)
                {
                    receipts.RemoveAt(0);
                }
            }

            this._store.WriteSection(ReceiptsSectionKey, receipts, JsonOptions);
        }
    }

    /// <summary>Finds an existing transfer receipt matching any of the supplied references.</summary>
    /// <param name="references">Candidate references (bank, provider, or pending grant reference).</param>
    /// <returns>The matching receipt, or <c>null</c>.</returns>
    public BankTopUpTransferReceipt? FindReceipt(params string?[] references)
    {
        var candidates = references.Where(r => !string.IsNullOrWhiteSpace(r)).Select(r => r!).ToHashSet(StringComparer.Ordinal);
        if (candidates.Count == 0)
        {
            return null;
        }

        lock (this._store.SyncRoot)
        {
            return this.FindReceiptUnlocked(candidates);
        }
    }

    /// <summary>
    /// Checks whether another provider recently credited the same bank transfer without matching bank reference.
    /// </summary>
    /// <param name="provider">Incoming provider name.</param>
    /// <param name="amountVnd">Incoming amount in VND.</param>
    /// <param name="recipientAccount">Normalized recipient account (may be empty).</param>
    /// <param name="normalizedMessage">Normalized message from <see cref="NormalizeMessage"/>.</param>
    /// <param name="incomingHasBankReference">Whether incoming transfer carried a bank reference.</param>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <returns>The matching prior receipt, or <c>null</c>.</returns>
    public BankTopUpTransferReceipt? FindRecentCrossProviderMatch(
        string provider,
        long amountVnd,
        string recipientAccount,
        string normalizedMessage,
        bool incomingHasBankReference,
        DateTime nowUtc)
    {
        if (string.IsNullOrWhiteSpace(normalizedMessage))
        {
            return null;
        }

        lock (this._store.SyncRoot)
        {
            return this.FindRecentCrossProviderMatchUnlocked(provider, amountVnd, recipientAccount, normalizedMessage, incomingHasBankReference, nowUtc);
        }
    }

    /// <summary>Durably parks a non-credited transfer for administrator review, deduplicating by transaction reference, bank reference, provider id, cross-provider match, or existing credit receipt.</summary>
    /// <param name="entry">The transfer to park.</param>
    /// <returns>The stored parked record (new or existing), or a resolved projection if a matching non-conflict credit receipt already exists.</returns>
    public BankTopUpParkedTransfer ParkTransfer(BankTopUpParkedTransfer entry)
    {
        var normalizedBankRef = !string.IsNullOrWhiteSpace(entry.BankReference) ? entry.BankReference.Trim() : string.Empty;
        var bankTxRef = normalizedBankRef.Length > 0 ? $"topup:bank:{normalizedBankRef.ToUpperInvariant()}" : string.Empty;
        var providerTrimmed = (entry.Provider ?? string.Empty).Trim();
        var providerIdTrimmed = (entry.ProviderId ?? string.Empty).Trim();
        var providerRef = providerTrimmed.Length > 0 && providerIdTrimmed.Length > 0
            ? $"topup:{providerTrimmed.ToLowerInvariant()}:{providerIdTrimmed}"
            : string.Empty;
        var incomingCurrency = NormalizeCurrency(entry.Currency);
        var incomingRecipient = (entry.RecipientAccount ?? string.Empty).Trim();
        var normalizedMessage = NormalizeMessage(entry.Message);
        var entryTime = entry.CreatedUtc == default ? DateTime.UtcNow : entry.CreatedUtc;

        lock (this._store.SyncRoot)
        {
            var parked = this._store.ReadSection<List<BankTopUpParkedTransfer>>(ParkedSectionKey, JsonOptions) ?? [];
            var existing = parked.FirstOrDefault(p =>
            {
                if (!string.IsNullOrWhiteSpace(entry.TransactionReference)
                    && string.Equals(p.TransactionReference, entry.TransactionReference, StringComparison.Ordinal))
                {
                    return true;
                }

                var pBankRef = !string.IsNullOrWhiteSpace(p.BankReference) ? p.BankReference.Trim() : string.Empty;
                var pBankTxRef = pBankRef.Length > 0 ? $"topup:bank:{pBankRef.ToUpperInvariant()}" : string.Empty;
                if ((normalizedBankRef.Length > 0
                        && ((pBankRef.Length > 0 && string.Equals(pBankRef, normalizedBankRef, StringComparison.OrdinalIgnoreCase))
                            || string.Equals(p.TransactionReference, bankTxRef, StringComparison.Ordinal)))
                    || (pBankTxRef.Length > 0 && string.Equals(entry.TransactionReference, pBankTxRef, StringComparison.Ordinal)))
                {
                    return true;
                }

                var pProvider = (p.Provider ?? string.Empty).Trim();
                var pProviderId = (p.ProviderId ?? string.Empty).Trim();
                if (providerTrimmed.Length > 0
                    && providerIdTrimmed.Length > 0
                    && string.Equals(pProvider, providerTrimmed, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(pProviderId, providerIdTrimmed, StringComparison.Ordinal))
                {
                    return true;
                }

                if (normalizedMessage.Length > 0
                    && providerTrimmed.Length > 0
                    && pProvider.Length > 0
                    && !string.Equals(pProvider, providerTrimmed, StringComparison.OrdinalIgnoreCase)
                    && p.AmountVnd == entry.AmountVnd
                    && string.Equals(NormalizeCurrency(p.Currency), incomingCurrency, StringComparison.OrdinalIgnoreCase)
                    && (pBankRef.Length == 0 || normalizedBankRef.Length == 0)
                    && (entryTime - p.CreatedUtc) >= -CrossProviderWindow
                    && (entryTime - p.CreatedUtc) <= CrossProviderWindow
                    && RecipientsCompatible(incomingRecipient, (p.RecipientAccount ?? string.Empty).Trim())
                    && string.Equals(NormalizeMessage(p.Message), normalizedMessage, StringComparison.Ordinal))
                {
                    return true;
                }

                return false;
            });
            if (existing is not null)
            {
                if (string.IsNullOrWhiteSpace(existing.BankReference) && normalizedBankRef.Length > 0)
                {
                    existing.BankReference = normalizedBankRef;
                    this._store.WriteSection(ParkedSectionKey, parked, JsonOptions);
                }

                return existing;
            }

            if (!string.Equals(entry.Reason, "ReferenceConflict", StringComparison.OrdinalIgnoreCase))
            {
                var candidates = new[] { entry.TransactionReference, bankTxRef, providerRef }
                    .Where(r => !string.IsNullOrWhiteSpace(r))
                    .Select(r => r!)
                    .ToHashSet(StringComparer.Ordinal);
                var matchedReceipt = (candidates.Count > 0 ? this.FindReceiptUnlocked(candidates) : null)
                    ?? (normalizedMessage.Length > 0
                        ? this.FindRecentCrossProviderMatchUnlocked(providerTrimmed, entry.AmountVnd, incomingRecipient, normalizedMessage, normalizedBankRef.Length > 0, entryTime)
                        : null);
                if (matchedReceipt is not null
                    && string.Equals(incomingCurrency, "VND", StringComparison.OrdinalIgnoreCase)
                    && (matchedReceipt.AmountVnd <= 0 || matchedReceipt.AmountVnd == entry.AmountVnd)
                    && RecipientsCompatible(incomingRecipient, (matchedReceipt.RecipientAccount ?? string.Empty).Trim()))
                {
                    return new BankTopUpParkedTransfer
                    {
                        Provider = providerTrimmed,
                        ProviderId = providerIdTrimmed,
                        BankReference = entry.BankReference,
                        TransactionReference = entry.TransactionReference,
                        AmountVnd = entry.AmountVnd,
                        Currency = incomingCurrency,
                        RecipientAccount = incomingRecipient,
                        Message = entry.Message,
                        Reason = entry.Reason,
                        PendingId = matchedReceipt.PendingId ?? entry.PendingId,
                        PendingCode = entry.PendingCode,
                        SuggestedLogin = matchedReceipt.Login,
                        Status = BankTopUpParkedStatus.Resolved,
                        CreatedUtc = entryTime,
                        ResolvedUtc = matchedReceipt.CreditedUtc,
                        ResolvedBy = matchedReceipt.Provider,
                        ResolvedLogin = matchedReceipt.Login,
                    };
                }
            }

            if (string.IsNullOrWhiteSpace(entry.Id))
            {
                entry.Id = Guid.NewGuid().ToString("N");
            }

            parked.Add(entry);
            var done = parked.Where(p => p.Status != BankTopUpParkedStatus.NeedsReview).OrderBy(p => p.CreatedUtc).ToList();
            foreach (var old in done.Take(Math.Max(0, done.Count - KeptDone)))
            {
                parked.Remove(old);
            }

            this._store.WriteSection(ParkedSectionKey, parked, JsonOptions);
            return entry;
        }
    }

    /// <summary>Gets all parked transfers, open review items first, newest first.</summary>
    /// <returns>The parked transfers.</returns>
    public List<BankTopUpParkedTransfer> Parked()
    {
        lock (this._store.SyncRoot)
        {
            var parked = this._store.ReadSection<List<BankTopUpParkedTransfer>>(ParkedSectionKey, JsonOptions) ?? [];
            return parked.OrderBy(p => p.Status != BankTopUpParkedStatus.NeedsReview).ThenByDescending(p => p.CreatedUtc).ToList();
        }
    }

    /// <summary>Finds a parked transfer by id.</summary>
    /// <param name="id">The parked transfer id.</param>
    /// <returns>The parked transfer, or <c>null</c>.</returns>
    public BankTopUpParkedTransfer? FindParked(string id)
    {
        lock (this._store.SyncRoot)
        {
            var parked = this._store.ReadSection<List<BankTopUpParkedTransfer>>(ParkedSectionKey, JsonOptions) ?? [];
            return parked.FirstOrDefault(p => p.Id == id);
        }
    }

    /// <summary>Marks a parked transfer as manually resolved.</summary>
    /// <param name="id">The parked transfer id.</param>
    /// <param name="resolvedBy">The admin's name.</param>
    /// <param name="resolvedLogin">The account login credited.</param>
    /// <param name="resolvedCoins">The coins credited.</param>
    /// <param name="nowUtc">UTC timestamp.</param>
    /// <returns><c>true</c> if transitioned from <see cref="BankTopUpParkedStatus.NeedsReview"/>.</returns>
    public bool ResolveParked(string id, string resolvedBy, string resolvedLogin, int resolvedCoins, DateTime nowUtc)
    {
        lock (this._store.SyncRoot)
        {
            var parked = this._store.ReadSection<List<BankTopUpParkedTransfer>>(ParkedSectionKey, JsonOptions) ?? [];
            var entry = parked.FirstOrDefault(p => p.Id == id);
            if (entry is null || entry.Status != BankTopUpParkedStatus.NeedsReview)
            {
                return false;
            }

            entry.Status = BankTopUpParkedStatus.Resolved;
            entry.ResolvedBy = resolvedBy;
            entry.ResolvedLogin = resolvedLogin;
            entry.ResolvedCoins = resolvedCoins;
            entry.ResolvedUtc = nowUtc;
            this._store.WriteSection(ParkedSectionKey, parked, JsonOptions);
            return true;
        }
    }

    /// <summary>Marks a parked transfer as dismissed without crediting coins.</summary>
    /// <param name="id">The parked transfer id.</param>
    /// <param name="dismissedBy">The admin's name.</param>
    /// <param name="nowUtc">UTC timestamp.</param>
    /// <returns><c>true</c> if transitioned from <see cref="BankTopUpParkedStatus.NeedsReview"/>.</returns>
    public bool DismissParked(string id, string dismissedBy, DateTime nowUtc)
    {
        lock (this._store.SyncRoot)
        {
            var parked = this._store.ReadSection<List<BankTopUpParkedTransfer>>(ParkedSectionKey, JsonOptions) ?? [];
            var entry = parked.FirstOrDefault(p => p.Id == id);
            if (entry is null || entry.Status != BankTopUpParkedStatus.NeedsReview)
            {
                return false;
            }

            entry.Status = BankTopUpParkedStatus.Dismissed;
            entry.ResolvedBy = dismissedBy;
            entry.ResolvedUtc = nowUtc;
            this._store.WriteSection(ParkedSectionKey, parked, JsonOptions);
            return true;
        }
    }

    /// <summary>Takes over the top-ups from the files of all seasons but Season 6.3, whose file the Shared Host goes on with.</summary>
    /// <param name="filePath">The state file; <c>null</c> for the default.</param>
    /// <returns>The number of entries taken over.</returns>
    public static int TakeOverFromSeasons(string? filePath = null)
    {
        var added = 0;
        var store = new Lazy<BankTopUpPendingStore>(() => Open(filePath));
        foreach (var season in HNMO.Interfaces.HnmoSeasonInstance.SecondarySeasons.Select(static s => s.Key))
        {
            var path = HnmoStateStore.ResolveRealmStateFilePath(filePath ?? HnmoStateStore.StateFileName, season);
            if (path is not null && File.Exists(path) && HnmoStateStore.TryReadSections(path) is { } sections)
            {
                added += store.Value.TakeOver(sections, season);
            }
        }

        return added;
    }

    /// <summary>
    /// Takes over what a season kept in its own file before the Shared Host kept the top-ups of all seasons. What was
    /// taken over once is remembered, so it can run again. Two seasons can have used the same id: both top-ups are
    /// kept, and the one which isn't paid yet gets a new id, so that the other's payment never counts for it.
    /// </summary>
    /// <param name="sections">The sections of the season's state file.</param>
    /// <param name="season">The season.</param>
    /// <returns>The number of entries taken over.</returns>
    public int TakeOver(IReadOnlyDictionary<string, JsonElement> sections, string season)
    {
        lock (this._store.SyncRoot)
        {
            var taken = this._store.ReadSection<Dictionary<string, string>>(TakenSectionKey, JsonOptions) ?? [];
            var items = this._store.ReadSection<List<BankTopUpPending>>(SectionKey, JsonOptions) ?? [];
            var unverified = this._store.ReadSection<List<BankTopUpPending>>(UnverifiedSectionKey, JsonOptions) ?? [];
            var parked = this._store.ReadSection<List<BankTopUpParkedTransfer>>(ParkedSectionKey, JsonOptions) ?? [];
            var receipts = this._store.ReadSection<List<BankTopUpTransferReceipt>>(ReceiptsSectionKey, JsonOptions) ?? [];
            var added = 0;

            foreach (var (section, target) in new[] { (SectionKey, items), (UnverifiedSectionKey, unverified) })
            {
                // The lists are cut at their beginning, so what came later stays behind.
                target.InsertRange(0, Theirs<BankTopUpPending>(section).Where(TakePending).ToList());
            }

            parked.InsertRange(0, Theirs<BankTopUpParkedTransfer>(ParkedSectionKey).Where(TakeParked).ToList());
            var known = receipts.Select(KeyOfReceipt).ToHashSet(StringComparer.Ordinal);
            var newReceipts = Theirs<BankTopUpTransferReceipt>(ReceiptsSectionKey).Where(r => known.Add(KeyOfReceipt(r))).ToList();
            newReceipts.ForEach(r => r.PendingId = NewIdOf(r.PendingId));
            receipts.InsertRange(0, newReceipts);
            added += newReceipts.Count;
            if (added == 0)
            {
                return 0;
            }

            // All at once: a stop in between must not leave a top-up behind which isn't remembered as taken over.
            this._store.AddMissingSections(
                new Dictionary<string, JsonElement>(StringComparer.Ordinal)
                {
                    [SectionKey] = JsonSerializer.SerializeToElement(items, JsonOptions),
                    [UnverifiedSectionKey] = JsonSerializer.SerializeToElement(unverified, JsonOptions),
                    [ParkedSectionKey] = JsonSerializer.SerializeToElement(parked, JsonOptions),
                    [ReceiptsSectionKey] = JsonSerializer.SerializeToElement(receipts, JsonOptions),
                    [TakenSectionKey] = JsonSerializer.SerializeToElement(taken, JsonOptions),
                },
                overwriteExisting: true);
            return added;

            List<T> Theirs<T>(string section)
                => sections.TryGetValue(section, out var element) ? element.Deserialize<List<T>>(JsonOptions) ?? [] : [];

            static string KeyOfReceipt(BankTopUpTransferReceipt receipt) => $"{receipt.GrantReference}|{receipt.Login}";

            string? NewIdOf(string? id) => id is not null && taken.TryGetValue(TakenKey(season, id), out var newId) ? newId : id;

            bool TakePending(BankTopUpPending topUp)
            {
                var id = topUp.Id;
                if (!taken.TryAdd(TakenKey(season, id), id))
                {
                    return false;
                }

                topUp.Season = topUp.Season.Length > 0 ? topUp.Season : season;
                if (items.Concat(unverified).FirstOrDefault(p => p.Id == id) is { } other)
                {
                    if (topUp.Status == BankTopUpPendingStatus.Credited && other.Status != BankTopUpPendingStatus.Credited)
                    {
                        this.GiveNewId(other, parked, receipts, taken);
                    }
                    else
                    {
                        topUp.Id = FreeId(id, topUp.Season);
                        taken[TakenKey(season, id)] = topUp.Id;
                    }
                }

                added++;
                return true;
            }

            bool TakeParked(BankTopUpParkedTransfer transfer)
            {
                var key = TakenKey(season, $"parked:{transfer.Id}");
                if (!taken.TryAdd(key, transfer.Id))
                {
                    return false;
                }

                if (parked.Any(p => p.Id == transfer.Id))
                {
                    transfer.Id = FreeId(transfer.Id, season);
                    taken[key] = transfer.Id;
                }

                transfer.PendingId = NewIdOf(transfer.PendingId);
                added++;
                return true;
            }
        }
    }

    /// <summary>
    /// Drops from a season's own file what the Shared Host took over: after the way back Season 6.3 keeps those top-ups,
    /// and an old copy here must not be confirmed once more.
    /// </summary>
    /// <param name="season">The season of this program.</param>
    /// <param name="filePath">The state file; <c>null</c> for the default.</param>
    /// <returns>The number of dropped entries.</returns>
    public static int ForgetTakenOver(string season, string? filePath = null)
    {
        var path = filePath ?? HnmoStateStore.StateFileName;
        if (HnmoStateStore.OpenShared(path)?.ReadSection<Dictionary<string, string>>(TakenSectionKey, JsonOptions) is not { Count: > 0 } taken
            || HnmoStateStore.OpenForRealm(path, season) is not { } own)
        {
            return 0;
        }

        lock (own.SyncRoot)
        {
            return Drop<BankTopUpPending>(SectionKey, static t => t.Id)
                + Drop<BankTopUpPending>(UnverifiedSectionKey, static t => t.Id)
                + Drop<BankTopUpParkedTransfer>(ParkedSectionKey, static t => $"parked:{t.Id}");
        }

        int Drop<T>(string section, Func<T, string> idOf)
        {
            var items = own.ReadSection<List<T>>(section, JsonOptions) ?? [];
            var dropped = items.RemoveAll(t => taken.ContainsKey(TakenKey(season, idOf(t))));
            if (dropped > 0)
            {
                own.WriteSection(section, items, JsonOptions);
            }

            return dropped;
        }
    }

    /// <summary>This season's top-ups in Season 6.3's list, which keeps them after the way back from a Shared Host.</summary>
    private IEnumerable<BankTopUpPending> TakenOver()
    {
        var season = HNMO.Interfaces.HnmoSeasonInstance.Current;
        if (season == HNMO.Interfaces.HnmoSeasonInstance.SeasonSix
            || HnmoStateStore.OpenShared(HnmoStateStore.StateFileName) is not { } shared
            || string.Equals(shared.FilePath, this._store.FilePath, StringComparison.OrdinalIgnoreCase))
        {
            return [];
        }

        return new[] { SectionKey, UnverifiedSectionKey }
            .SelectMany(section => shared.ReadSection<List<BankTopUpPending>>(section, JsonOptions) ?? [])
            .Where(p => p.Season == season);
    }

    private static string TakenKey(string season, string id) => $"{season}:{id}";

    private static string FreeId(string id, string season) => $"{id}-{BankTopUpOutbox.SeasonOf(season)}";

    private void GiveNewId(BankTopUpPending topUp, List<BankTopUpParkedTransfer> parked, List<BankTopUpTransferReceipt> receipts, Dictionary<string, string> taken)
    {
        var old = topUp.Id;
        topUp.Id = FreeId(old, topUp.Season);
        var key = TakenKey(BankTopUpOutbox.SeasonOf(topUp.Season), old);
        if (taken.ContainsKey(key))
        {
            taken[key] = topUp.Id;
        }

        foreach (var transfer in parked.Where(p => p.PendingId == old))
        {
            transfer.PendingId = topUp.Id;
        }

        foreach (var receipt in receipts.Where(r => r.PendingId == old))
        {
            receipt.PendingId = topUp.Id;
        }
    }

    private static string NormalizeCurrency(string? currency) =>
        string.IsNullOrWhiteSpace(currency) ? "VND" : currency.Trim().ToUpperInvariant();

    private static bool RecipientsCompatible(string first, string second) =>
        string.IsNullOrEmpty(first) || string.IsNullOrEmpty(second) || string.Equals(first, second, StringComparison.OrdinalIgnoreCase);

    private BankTopUpTransferReceipt? FindReceiptUnlocked(HashSet<string> candidates)
    {
        var receipts = this._store.ReadSection<List<BankTopUpTransferReceipt>>(ReceiptsSectionKey, JsonOptions) ?? [];
        if (receipts.FirstOrDefault(r =>
                candidates.Contains(r.GrantReference) || r.References.Any(candidates.Contains)) is { } found)
        {
            return found;
        }

        var items = this._store.ReadSection<List<BankTopUpPending>>(SectionKey, JsonOptions) ?? [];
        var unverified = this._store.ReadSection<List<BankTopUpPending>>(UnverifiedSectionKey, JsonOptions) ?? [];
        var creditedPending = items.Concat(unverified).FirstOrDefault(p =>
            p.Status == BankTopUpPendingStatus.Credited
            && (candidates.Contains(p.Reference)
                || (!string.IsNullOrWhiteSpace(p.TransactionReference) && candidates.Contains(p.TransactionReference))
                || p.AdditionalTransactionReferences.Any(candidates.Contains)));
        if (creditedPending is not null)
        {
            return new BankTopUpTransferReceipt
            {
                GrantReference = creditedPending.Reference,
                References = [.. new[] { creditedPending.Reference, creditedPending.TransactionReference }.Where(r => !string.IsNullOrWhiteSpace(r)).Select(r => r!).Concat(creditedPending.AdditionalTransactionReferences).Distinct(StringComparer.Ordinal)],
                Provider = creditedPending.DoneBy,
                HasBankReference = creditedPending.TransactionReference?.StartsWith("topup:bank:", StringComparison.Ordinal) == true,
                Login = creditedPending.Login,
                AmountVnd = creditedPending.ReceivedVnd ?? creditedPending.AmountVnd,
                RecipientAccount = creditedPending.Number,
                PendingId = creditedPending.Id,
                CreditedUtc = creditedPending.DoneUtc ?? creditedPending.CreatedUtc,
            };
        }

        return null;
    }

    private BankTopUpTransferReceipt? FindRecentCrossProviderMatchUnlocked(
        string provider,
        long amountVnd,
        string recipientAccount,
        string normalizedMessage,
        bool incomingHasBankReference,
        DateTime nowUtc)
    {
        var receipts = this._store.ReadSection<List<BankTopUpTransferReceipt>>(ReceiptsSectionKey, JsonOptions) ?? [];
        return receipts.FirstOrDefault(r =>
            !string.IsNullOrWhiteSpace(r.Provider)
            && !string.Equals(r.Provider, provider, StringComparison.OrdinalIgnoreCase)
            && r.AmountVnd == amountVnd
            && (!r.HasBankReference || !incomingHasBankReference)
            && (nowUtc - r.CreditedUtc) >= TimeSpan.Zero
            && (nowUtc - r.CreditedUtc) <= CrossProviderWindow
            && RecipientsCompatible(recipientAccount, r.RecipientAccount)
            && string.Equals(r.NormalizedMessage, normalizedMessage, StringComparison.Ordinal));
    }

    private static void Trim(List<BankTopUpPending> items)
    {
        var done = items.Where(p => p.Status != BankTopUpPendingStatus.Pending).OrderBy(p => p.CreatedUtc).ToList();
        foreach (var old in done.Take(Math.Max(0, done.Count - KeptDone)))
        {
            items.Remove(old);
        }
    }

    private TResult Read<TResult>(Func<List<BankTopUpPending>, TResult> reader)
    {
        lock (this._store.SyncRoot)
        {
            return reader(this._store.ReadSection<List<BankTopUpPending>>(SectionKey, JsonOptions) ?? []);
        }
    }
}
