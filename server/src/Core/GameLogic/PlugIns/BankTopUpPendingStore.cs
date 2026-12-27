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
/// Manages persistent <see cref="BankTopUpPending"/> intents, receipts, and parked transfers in <c>hnmo-state.json</c>.
/// </summary>
public sealed class BankTopUpPendingStore
{
    /// <summary>The JSON section key inside <c>hnmo-state.json</c>.</summary>
    public const string SectionKey = "bankTopUps";

    /// <summary>The JSON section key for transfer receipts.</summary>
    public const string ReceiptsSectionKey = "bankTopUpReceipts";

    /// <summary>The JSON section key for parked transfers.</summary>
    public const string ParkedSectionKey = "bankTopUpParked";

    /// <summary>Maximum open pending intents per account.</summary>
    public const int OpenPerAccount = 3;

    /// <summary>Maximum open pending intents across all accounts.</summary>
    public const int OpenInAll = 1000;

    /// <summary>Maximum finished/historical intents retained in state.</summary>
    public const int KeptDone = 2000;

    /// <summary>Maximum SHA-256 browser ticket hashes kept per pending intent.</summary>
    public const int MaxTicketHashes = 5;

    /// <summary>Maximum lifetime of an open pending intent.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);

    /// <summary>Window for matching cross-provider duplicate transfer receipts.</summary>
    public static readonly TimeSpan CrossProviderWindow = TimeSpan.FromMinutes(15);

    private const string CodeAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    private const int CodeSuffixLength = 6;

    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(100);

    private readonly IHnmoStateStore _stateStore;
    private readonly string _fileName;

    /// <summary>Initializes a new instance of the <see cref="BankTopUpPendingStore"/> class.</summary>
    /// <param name="stateStore">Optional state store adapter; defaults to <see cref="HnmoStateStore.Shared"/>.</param>
    /// <param name="fileName">Optional backing state file path; defaults to <see cref="HnmoSaveFolder.DefaultStateFileName"/>.</param>
    public BankTopUpPendingStore(IHnmoStateStore? stateStore = null, string? fileName = null)
    {
        this._stateStore = stateStore ?? HnmoStateStore.Shared;
        this._fileName = string.IsNullOrWhiteSpace(fileName) ? HnmoSaveFolder.DefaultStateFileName : fileName.Trim();
    }

    /// <summary>Reason why <see cref="Create"/> refused to open a new pending intent.</summary>
    public enum CreateRefusal
    {
        /// <summary>Creation succeeded.</summary>
        None = 0,

        /// <summary>The account already has <see cref="OpenPerAccount"/> open intents.</summary>
        TooManyForAccount = 1,

        /// <summary>The server already has <see cref="OpenInAll"/> open intents.</summary>
        TooManyInAll = 2,
    }

    /// <summary>Gets the backing state file key for this store.</summary>
    public string StoreKey => this._fileName;

    /// <summary>Opens a <see cref="BankTopUpPendingStore"/> backed by <paramref name="filePath"/>.</summary>
    /// <param name="filePath">Optional state file path.</param>
    /// <returns>The store instance.</returns>
    public static BankTopUpPendingStore Open(string? filePath = null) => new(HnmoStateStore.Shared, filePath);

    /// <summary>Computes the SHA-256 lowercase hexadecimal digest of a browser tracking ticket.</summary>
    /// <param name="ticket">The raw browser ticket.</param>
    /// <returns>Lowercase hex SHA-256 digest.</returns>
    public static string HashTicket(string ticket)
    {
        ArgumentNullException.ThrowIfNull(ticket);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(ticket));
        return Convert.ToHexStringLower(hash);
    }

    /// <summary>Normalizes a bank transfer description message for matching and display.</summary>
    /// <param name="message">The raw bank transfer message.</param>
    /// <returns>The normalized single-spaced trimmed message.</returns>
    public static string NormalizeMessage(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return string.Empty;
        }

        return string.Join(' ', message.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>Extracts matching transfer codes for <paramref name="prefix"/> from a bank webhook message using a 100 ms ReDoS-bounded regex.</summary>
    /// <param name="message">The bank transfer description text.</param>
    /// <param name="prefix">The configured transfer prefix (defaults to <c>"HNMO"</c> when blank).</param>
    /// <returns>Distinct normalized uppercase codes found in order of appearance.</returns>
    public static IEnumerable<string> CodesIn(string? message, string prefix)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return [];
        }

        var normalizedPrefix = NormalizePrefix(prefix);
        var pattern = $@"(?<![A-Za-z0-9]){Regex.Escape(normalizedPrefix)}[\s.\-_:]*([A-Za-z0-9]{{{CodeSuffixLength}}})(?![A-Za-z0-9])";

        try
        {
            var regex = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeout);
            var matches = regex.Matches(message);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var result = new List<string>(matches.Count);
            foreach (Match match in matches)
            {
                if (!match.Success)
                {
                    continue;
                }

                var code = normalizedPrefix + match.Groups[1].Value.ToUpperInvariant();
                if (seen.Add(code))
                {
                    result.Add(code);
                }
            }

            return result;
        }
        catch (RegexMatchTimeoutException)
        {
            return [];
        }
    }

    /// <summary>Imports legacy pending entries from secondary season state files into <paramref name="filePath"/>.</summary>
    /// <param name="filePath">Target state file path.</param>
    /// <returns>The number of imported entries.</returns>
    public static int TakeOverFromSeasons(string? filePath = null)
    {
        var store = Open(filePath);
        var total = 0;
        foreach (var season in new[] { "s9", "arena", "classic" })
        {
            var seasonPath = HnmoSaveFolder.ResolveStatePath(HnmoSaveFolder.DefaultStateFileName, season);
            if (!File.Exists(seasonPath))
            {
                continue;
            }

            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(seasonPath));
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var dict = doc.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone(), StringComparer.OrdinalIgnoreCase);
                total += store.TakeOver(dict, season);
            }
            catch (Exception ex) when (ex is IOException or JsonException)
            {
                // Skip unreadable or malformed secondary season files.
            }
        }

        return total;
    }

    /// <summary>Removes entries previously taken over for <paramref name="season"/>.</summary>
    /// <param name="season">The season identifier.</param>
    /// <param name="filePath">Target state file path.</param>
    /// <returns>The number of removed entries.</returns>
    public static int ForgetTakenOver(string season, string? filePath = null)
    {
        if (string.IsNullOrWhiteSpace(season))
        {
            return 0;
        }

        var store = Open(filePath);
        var removed = 0;
        store._stateStore.Update<List<BankTopUpPending>>(
            store._fileName,
            SectionKey,
            existing =>
            {
                var list = existing ?? [];
                removed = list.RemoveAll(e => string.Equals(e.Season, season.Trim(), StringComparison.OrdinalIgnoreCase));
                return list;
            });

        return removed;
    }

    /// <summary>Creates or deduplicates an open <see cref="BankTopUpPending"/> entry.</summary>
    public (BankTopUpPending? TopUp, CreateRefusal Refusal) Create(
        string login,
        long amountVnd,
        int coins,
        BankTopUpAccount account,
        string prefix,
        string ticket,
        DateTime nowUtc,
        bool unverified = false,
        string? season = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(login);
        ArgumentNullException.ThrowIfNull(account);
        ArgumentException.ThrowIfNullOrWhiteSpace(account.Bin);
        ArgumentException.ThrowIfNullOrWhiteSpace(account.Number);

        var trimmedLogin = login.Trim();
        var trimmedBin = account.Bin.Trim();
        var trimmedNumber = account.Number.Trim();
        var normalizedPrefix = NormalizePrefix(prefix);
        var utcNow = nowUtc.ToUniversalTime();
        var ticketHash = string.IsNullOrWhiteSpace(ticket) ? null : HashTicket(ticket);
        var normalizedSeason = season?.Trim() ?? string.Empty;

        BankTopUpPending? result = null;
        var refusal = CreateRefusal.None;

        this._stateStore.Update<List<BankTopUpPending>>(
            this._fileName,
            SectionKey,
            existing =>
            {
                var list = existing ?? [];

                var dedup = list.FirstOrDefault(e =>
                    e.IsOpen(utcNow)
                    && string.Equals(e.Login, trimmedLogin, StringComparison.OrdinalIgnoreCase)
                    && e.AmountVnd == amountVnd
                    && string.Equals(e.Bin, trimmedBin, StringComparison.Ordinal)
                    && string.Equals(e.Number.Trim(), trimmedNumber, StringComparison.Ordinal));

                if (dedup is not null)
                {
                    AttachTicketHash(dedup, ticketHash);
                    result = dedup;
                    refusal = CreateRefusal.None;
                    return list;
                }

                var openAccountCount = list.Count(e =>
                    e.IsOpen(utcNow)
                    && string.Equals(e.Login, trimmedLogin, StringComparison.OrdinalIgnoreCase));
                if (openAccountCount >= OpenPerAccount)
                {
                    result = null;
                    refusal = CreateRefusal.TooManyForAccount;
                    return list;
                }

                var openAllCount = list.Count(e => e.IsOpen(utcNow));
                if (openAllCount >= OpenInAll)
                {
                    result = null;
                    refusal = CreateRefusal.TooManyInAll;
                    return list;
                }

                var existingCodes = list.Select(e => e.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var code = GenerateUniqueCode(normalizedPrefix, existingCodes);

                var entry = new BankTopUpPending
                {
                    Id = Guid.NewGuid().ToString("N"),
                    Code = code,
                    Login = trimmedLogin,
                    AmountVnd = amountVnd,
                    Coins = coins,
                    Bin = trimmedBin,
                    Number = trimmedNumber,
                    CreatedUtc = utcNow,
                    ExpiresUtc = utcNow + Lifetime,
                    Status = BankTopUpPendingStatus.Pending,
                    Unverified = unverified,
                    TicketHashes = [],
                    Season = normalizedSeason,
                };

                AttachTicketHash(entry, ticketHash);
                list.Add(entry);
                PruneFinished(list, utcNow);
                result = entry;
                refusal = CreateRefusal.None;
                return list;
            });

        return (result, refusal);
    }

    /// <summary>Reads all persisted pending and completed entries.</summary>
    public List<BankTopUpPending> All()
        => this._stateStore.Read<List<BankTopUpPending>>(this._fileName, SectionKey) ?? [];

    /// <summary>Finds a pending entry by <paramref name="id"/>.</summary>
    public BankTopUpPending? Find(string id)
        => string.IsNullOrWhiteSpace(id)
            ? null
            : this.All().FirstOrDefault(e => string.Equals(e.Id, id.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Finds all entries matching <paramref name="code"/> (case-insensitive).</summary>
    public List<BankTopUpPending> FindByCode(string code)
        => string.IsNullOrWhiteSpace(code)
            ? []
            : this.All().Where(e => string.Equals(e.Code, code.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();

    /// <summary>Updates the season tag on an entry.</summary>
    public void SetSeason(string id, string season)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return;
        }

        this._stateStore.Update<List<BankTopUpPending>>(
            this._fileName,
            SectionKey,
            existing =>
            {
                var list = existing ?? [];
                var entry = list.FirstOrDefault(e => string.Equals(e.Id, id.Trim(), StringComparison.OrdinalIgnoreCase));
                if (entry is not null)
                {
                    entry.Season = season?.Trim() ?? string.Empty;
                }

                return list;
            });
    }

    /// <summary>Finds all entries associated with any of the raw browser <paramref name="tickets"/>.</summary>
    public List<BankTopUpPending> ForTickets(IEnumerable<string> tickets)
    {
        ArgumentNullException.ThrowIfNull(tickets);
        var hashes = tickets
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(HashTicket)
            .ToHashSet(StringComparer.Ordinal);

        if (hashes.Count == 0)
        {
            return [];
        }

        return this.All()
            .Where(e => e.TicketHashes.Any(h => hashes.Contains(h)))
            .ToList();
    }

    /// <summary>Transitions a pending or rejected entry to <paramref name="status"/>.</summary>
    public BankTopUpPendingStatus? Finish(
        string id,
        BankTopUpPendingStatus status,
        string by,
        long? receivedVnd,
        DateTime nowUtc,
        string? transactionReference = null)
    {
        if (status == BankTopUpPendingStatus.Pending)
        {
            throw new ArgumentOutOfRangeException(nameof(status), "Finish target status cannot be Pending.");
        }

        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        BankTopUpPendingStatus? result = null;
        this._stateStore.Update<List<BankTopUpPending>>(
            this._fileName,
            SectionKey,
            existing =>
            {
                var list = existing ?? [];
                var entry = list.FirstOrDefault(e => string.Equals(e.Id, id.Trim(), StringComparison.OrdinalIgnoreCase));
                if (entry is null)
                {
                    result = null;
                    return list;
                }

                if (entry.Status == BankTopUpPendingStatus.Credited)
                {
                    result = null;
                    return list;
                }

                if (entry.Status == BankTopUpPendingStatus.Rejected && status != BankTopUpPendingStatus.Credited)
                {
                    result = null;
                    return list;
                }

                entry.Status = status;
                entry.DoneUtc = nowUtc.ToUniversalTime();
                entry.DoneBy = by?.Trim() ?? string.Empty;
                entry.ReceivedVnd = receivedVnd;
                if (!string.IsNullOrWhiteSpace(transactionReference))
                {
                    entry.TransactionReference = transactionReference.Trim();
                }

                result = entry.Status;
                return list;
            });

        return result;
    }

    /// <summary>Appends an additional gateway transaction reference to an existing entry.</summary>
    public void AddPendingTransactionReference(string pendingId, string? transactionReference)
    {
        if (string.IsNullOrWhiteSpace(pendingId) || string.IsNullOrWhiteSpace(transactionReference))
        {
            return;
        }

        var trimmedRef = transactionReference.Trim();
        this._stateStore.Update<List<BankTopUpPending>>(
            this._fileName,
            SectionKey,
            existing =>
            {
                var list = existing ?? [];
                var entry = list.FirstOrDefault(e => string.Equals(e.Id, pendingId.Trim(), StringComparison.OrdinalIgnoreCase));
                if (entry is not null
                    && !string.Equals(entry.TransactionReference, trimmedRef, StringComparison.Ordinal)
                    && !entry.AdditionalTransactionReferences.Contains(trimmedRef, StringComparer.Ordinal))
                {
                    entry.AdditionalTransactionReferences.Add(trimmedRef);
                }

                return list;
            });
    }

    /// <summary>Records a webhook transfer receipt.</summary>
    public void RecordReceipt(BankTopUpTransferReceipt receipt)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        if (string.IsNullOrWhiteSpace(receipt.Reference))
        {
            return;
        }

        this._stateStore.Update<List<BankTopUpTransferReceipt>>(
            this._fileName,
            ReceiptsSectionKey,
            existing =>
            {
                var list = existing ?? [];
                if (!list.Any(r => string.Equals(r.Reference, receipt.Reference, StringComparison.OrdinalIgnoreCase)))
                {
                    list.Add(receipt);
                    if (list.Count > KeptDone)
                    {
                        list.RemoveRange(0, list.Count - KeptDone);
                    }
                }

                return list;
            });
    }

    /// <summary>Finds a recorded receipt matching any of <paramref name="references"/>.</summary>
    public BankTopUpTransferReceipt? FindReceipt(params string?[] references)
    {
        var nonEmpty = references.Where(r => !string.IsNullOrWhiteSpace(r)).Select(r => r!.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (nonEmpty.Count == 0)
        {
            return null;
        }

        var list = this._stateStore.Read<List<BankTopUpTransferReceipt>>(this._fileName, ReceiptsSectionKey) ?? [];
        return list.FirstOrDefault(r => nonEmpty.Contains(r.Reference));
    }

    /// <summary>Finds a recent receipt from another provider within <see cref="CrossProviderWindow"/>.</summary>
    public BankTopUpTransferReceipt? FindRecentCrossProviderMatch(string provider, long amountVnd, DateTime nowUtc, string? code = null)
    {
        var utcNow = nowUtc.ToUniversalTime();
        var cutoff = utcNow - CrossProviderWindow;
        var list = this._stateStore.Read<List<BankTopUpTransferReceipt>>(this._fileName, ReceiptsSectionKey) ?? [];
        return list.FirstOrDefault(r =>
            !string.Equals(r.Provider, provider, StringComparison.OrdinalIgnoreCase)
            && r.AmountVnd == amountVnd
            && r.ReceivedUtc >= cutoff
            && r.ReceivedUtc <= utcNow
            && (string.IsNullOrWhiteSpace(code) || string.Equals(r.Code, code.Trim(), StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>Parks an unmatched transfer for manual review.</summary>
    public BankTopUpParkedTransfer ParkTransfer(BankTopUpParkedTransfer entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        this._stateStore.Update<List<BankTopUpParkedTransfer>>(
            this._fileName,
            ParkedSectionKey,
            existing =>
            {
                var list = existing ?? [];
                list.Add(entry);
                if (list.Count > KeptDone)
                {
                    list.RemoveRange(0, list.Count - KeptDone);
                }

                return list;
            });

        return entry;
    }

    /// <summary>Reads all parked transfers.</summary>
    public List<BankTopUpParkedTransfer> Parked()
        => this._stateStore.Read<List<BankTopUpParkedTransfer>>(this._fileName, ParkedSectionKey) ?? [];

    /// <summary>Finds a parked transfer by <paramref name="id"/>.</summary>
    public BankTopUpParkedTransfer? FindParked(string id)
        => string.IsNullOrWhiteSpace(id)
            ? null
            : this.Parked().FirstOrDefault(p => string.Equals(p.Id, id.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Marks a parked transfer as resolved.</summary>
    public bool ResolveParked(string id, string resolvedBy, string resolvedLogin, int resolvedCoins, DateTime nowUtc)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return false;
        }

        var updated = false;
        this._stateStore.Update<List<BankTopUpParkedTransfer>>(
            this._fileName,
            ParkedSectionKey,
            existing =>
            {
                var list = existing ?? [];
                var item = list.FirstOrDefault(p => string.Equals(p.Id, id.Trim(), StringComparison.OrdinalIgnoreCase));
                if (item is null || item.Dismissed || item.ResolvedUtc.HasValue)
                {
                    return list;
                }

                item.ResolvedBy = resolvedBy;
                item.ResolvedLogin = resolvedLogin;
                item.ResolvedCoins = resolvedCoins;
                item.ResolvedUtc = nowUtc.ToUniversalTime();
                updated = true;
                return list;
            });

        return updated;
    }

    /// <summary>Marks a parked transfer as dismissed.</summary>
    public bool DismissParked(string id, string dismissedBy, DateTime nowUtc)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return false;
        }

        var updated = false;
        this._stateStore.Update<List<BankTopUpParkedTransfer>>(
            this._fileName,
            ParkedSectionKey,
            existing =>
            {
                var list = existing ?? [];
                var item = list.FirstOrDefault(p => string.Equals(p.Id, id.Trim(), StringComparison.OrdinalIgnoreCase));
                if (item is null || item.Dismissed || item.ResolvedUtc.HasValue)
                {
                    return list;
                }

                item.Dismissed = true;
                item.ResolvedBy = dismissedBy;
                item.ResolvedUtc = nowUtc.ToUniversalTime();
                updated = true;
                return list;
            });

        return updated;
    }

    /// <summary>Imports <c>bankTopUps</c> entries from parsed JSON <paramref name="sections"/> tagged with <paramref name="season"/>.</summary>
    public int TakeOver(IReadOnlyDictionary<string, JsonElement> sections, string season)
    {
        ArgumentNullException.ThrowIfNull(sections);
        if (!sections.TryGetValue(SectionKey, out var section) || section.ValueKind != JsonValueKind.Array)
        {
            return 0;
        }

        List<BankTopUpPending>? incoming;
        try
        {
            incoming = section.Deserialize<List<BankTopUpPending>>(new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch (JsonException)
        {
            return 0;
        }

        if (incoming is null || incoming.Count == 0)
        {
            return 0;
        }

        var added = 0;
        var normalizedSeason = season?.Trim() ?? string.Empty;
        this._stateStore.Update<List<BankTopUpPending>>(
            this._fileName,
            SectionKey,
            existing =>
            {
                var list = existing ?? [];
                var existingIds = list.Select(e => e.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (var entry in incoming)
                {
                    if (string.IsNullOrWhiteSpace(entry.Id) || !existingIds.Add(entry.Id))
                    {
                        continue;
                    }

                    if (string.IsNullOrWhiteSpace(entry.Season))
                    {
                        entry.Season = normalizedSeason;
                    }

                    list.Add(entry);
                    added++;
                }

                return list;
            });

        return added;
    }

    private static void PruneFinished(List<BankTopUpPending> list, DateTime utcNow)
    {
        var doneEntries = list
            .Where(e => !e.IsOpen(utcNow))
            .OrderBy(e => e.DoneUtc ?? e.ExpiresUtc)
            .ThenBy(e => e.CreatedUtc)
            .ToList();

        var excess = doneEntries.Count - KeptDone;
        if (excess <= 0)
        {
            return;
        }

        var toRemove = doneEntries.Take(excess).Select(e => e.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        list.RemoveAll(e => toRemove.Contains(e.Id));
    }

    private static void AttachTicketHash(BankTopUpPending entry, string? ticketHash)
    {
        if (string.IsNullOrEmpty(ticketHash))
        {
            return;
        }

        if (entry.TicketHashes.Contains(ticketHash, StringComparer.Ordinal))
        {
            return;
        }

        if (entry.TicketHashes.Count >= MaxTicketHashes)
        {
            return;
        }

        entry.TicketHashes.Add(ticketHash);
    }

    private static string GenerateUniqueCode(string normalizedPrefix, HashSet<string> existingCodes)
    {
        for (var attempt = 0; attempt < 64; attempt++)
        {
            var code = normalizedPrefix + RandomNumberGenerator.GetString(CodeAlphabet, CodeSuffixLength);
            if (!existingCodes.Contains(code))
            {
                return code;
            }
        }

        throw new InvalidOperationException("Failed to generate a unique bank top-up code after 64 attempts.");
    }

    private static string NormalizePrefix(string? prefix)
    {
        var trimmed = string.IsNullOrWhiteSpace(prefix) ? "HNMO" : prefix.Trim().ToUpperInvariant();
        var filtered = new string(trimmed.Where(char.IsAsciiLetterOrDigit).ToArray());
        return filtered.Length is >= 2 and <= 10 ? filtered : "HNMO";
    }
}
