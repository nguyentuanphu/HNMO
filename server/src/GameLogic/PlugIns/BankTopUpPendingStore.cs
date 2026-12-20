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
        var store = HnmoStateStore.Open(filePath ?? HnmoStateStore.StateFileName)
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
    /// <returns>The top-up, or why not.</returns>
    public (BankTopUpPending? TopUp, CreateRefusal Refusal) Create(string login, long amountVnd, int coins, BankTopUpAccount account, string prefix, string ticket, DateTime nowUtc, bool unverified = false)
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
                && p.AmountVnd == amountVnd && p.Bin == account.Bin && p.Number == account.Number.Trim());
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

    /// <summary>The top-up of a transfer code.</summary>
    /// <param name="code">The code.</param>
    /// <returns>The top-up, or null.</returns>
    public BankTopUpPending? FindByCode(string code)
    {
        var trimmed = code.Trim();
        lock (this._store.SyncRoot)
        {
            var items = this._store.ReadSection<List<BankTopUpPending>>(SectionKey, JsonOptions) ?? [];
            if (items.FirstOrDefault(p => p.Code.Equals(trimmed, StringComparison.OrdinalIgnoreCase)) is { } found)
            {
                return found;
            }

            var unverified = this._store.ReadSection<List<BankTopUpPending>>(UnverifiedSectionKey, JsonOptions) ?? [];
            return unverified.FirstOrDefault(p => p.Code.Equals(trimmed, StringComparison.OrdinalIgnoreCase));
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

            // A transfer that arrives for a rejected top-up still credits it (the money is there).
            if (before == BankTopUpPendingStatus.Credited || (before == BankTopUpPendingStatus.Rejected && status == BankTopUpPendingStatus.Rejected))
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
            var items = this._store.ReadSection<List<BankTopUpPending>>(SectionKey, JsonOptions) ?? [];
            var item = items.FirstOrDefault(p => p.Id == pendingId);
            if (item is null)
            {
                return;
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
                this._store.WriteSection(SectionKey, items, JsonOptions);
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
            var receipts = this._store.ReadSection<List<BankTopUpTransferReceipt>>(ReceiptsSectionKey, JsonOptions) ?? [];
            if (receipts.FirstOrDefault(r =>
                    candidates.Contains(r.GrantReference) || r.References.Any(candidates.Contains)) is { } found)
            {
                return found;
            }

            var items = this._store.ReadSection<List<BankTopUpPending>>(SectionKey, JsonOptions) ?? [];
            var creditedPending = items.FirstOrDefault(p =>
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
            var receipts = this._store.ReadSection<List<BankTopUpTransferReceipt>>(ReceiptsSectionKey, JsonOptions) ?? [];
            return receipts.FirstOrDefault(r =>
                !string.IsNullOrWhiteSpace(r.Provider)
                && !string.Equals(r.Provider, provider, StringComparison.OrdinalIgnoreCase)
                && r.AmountVnd == amountVnd
                && (!r.HasBankReference || !incomingHasBankReference)
                && nowUtc - r.CreditedUtc <= CrossProviderWindow
                && (string.IsNullOrEmpty(recipientAccount) || string.IsNullOrEmpty(r.RecipientAccount) || string.Equals(r.RecipientAccount, recipientAccount, StringComparison.OrdinalIgnoreCase))
                && string.Equals(r.NormalizedMessage, normalizedMessage, StringComparison.Ordinal));
        }
    }

    /// <summary>Durably parks a non-credited transfer for administrator review, deduplicating by non-empty transaction reference.</summary>
    /// <param name="entry">The transfer to park.</param>
    /// <returns>The stored parked record (new or existing).</returns>
    public BankTopUpParkedTransfer ParkTransfer(BankTopUpParkedTransfer entry)
    {
        lock (this._store.SyncRoot)
        {
            var parked = this._store.ReadSection<List<BankTopUpParkedTransfer>>(ParkedSectionKey, JsonOptions) ?? [];
            if (!string.IsNullOrWhiteSpace(entry.TransactionReference)
                && parked.FirstOrDefault(p => string.Equals(p.TransactionReference, entry.TransactionReference, StringComparison.Ordinal)) is { } existing)
            {
                return existing;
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
