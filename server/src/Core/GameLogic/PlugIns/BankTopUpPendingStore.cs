// <copyright file="BankTopUpPendingStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using HNMO.DataModel.Configuration;

/// <summary>
/// Manages persistent <see cref="BankTopUpPending"/> intents in section <c>"bankTopUps"</c> of <c>hnmo-state.json</c>.
/// </summary>
public class BankTopUpPendingStore
{
    /// <summary>The JSON section key inside <c>hnmo-state.json</c>.</summary>
    public const string SectionKey = "bankTopUps";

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

    private const string CodeAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    private const int CodeSuffixLength = 6;

    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(100);

    private readonly IHnmoStateStore _stateStore;

    /// <summary>Initializes a new instance of the <see cref="BankTopUpPendingStore"/> class.</summary>
    /// <param name="stateStore">Optional state store adapter; defaults to <see cref="HnmoStateStore.Shared"/>.</param>
    public BankTopUpPendingStore(IHnmoStateStore? stateStore = null)
    {
        this._stateStore = stateStore ?? HnmoStateStore.Shared;
    }

    /// <summary>Computes the deterministic CashShop grant idempotency reference for <paramref name="pendingId"/>.</summary>
    /// <param name="pendingId">The pending request identifier.</param>
    /// <returns>The reference string <c>topup:pending:&lt;id&gt;</c>.</returns>
    public static string GrantReference(Guid pendingId) => $"topup:pending:{pendingId}";

    /// <summary>Computes the SHA-256 lowercase hexadecimal digest of a browser tracking ticket.</summary>
    /// <param name="rawTicket">The raw browser ticket.</param>
    /// <returns>Lowercase hex SHA-256 digest.</returns>
    public static string HashTicket(string rawTicket)
    {
        ArgumentNullException.ThrowIfNull(rawTicket);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(rawTicket));
        return Convert.ToHexStringLower(hash);
    }

    /// <summary>Extracts matching transfer codes for <paramref name="prefix"/> from a bank webhook message using a 100 ms ReDoS-bounded regex.</summary>
    /// <param name="message">The bank transfer description text.</param>
    /// <param name="prefix">The configured transfer prefix (defaults to <c>"HNMO"</c> when blank).</param>
    /// <returns>Distinct normalized uppercase codes found in order of appearance.</returns>
    public static IReadOnlyList<string> CodesIn(string? message, string? prefix)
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

    /// <summary>Reads all persisted entries from the backing state file.</summary>
    /// <param name="fileName">The state file path or name.</param>
    /// <returns>All persisted pending and completed entries.</returns>
    public IReadOnlyList<BankTopUpPending> ListAll(string? fileName = HnmoSaveFolder.DefaultStateFileName)
        => this._stateStore.Read<List<BankTopUpPending>>(fileName, SectionKey) ?? [];

    /// <summary>
    /// Creates or deduplicates an open <see cref="BankTopUpPending"/> entry and prunes finished rows beyond <see cref="KeptDone"/>.
    /// Returns <c>null</c> when <see cref="OpenPerAccount"/> or <see cref="OpenInAll"/> limits would be exceeded.
    /// </summary>
    /// <param name="fileName">The state file path or name.</param>
    /// <param name="login">The account login name.</param>
    /// <param name="bin">The 6-digit beneficiary bank BIN.</param>
    /// <param name="number">The beneficiary bank account number.</param>
    /// <param name="amountVnd">The requested VND transfer amount.</param>
    /// <param name="coinType">The coin currency.</param>
    /// <param name="prefix">The transfer code prefix.</param>
    /// <param name="nowUtc">The current UTC time.</param>
    /// <param name="rawTicket">Optional browser tracking token (stored strictly as a SHA-256 hash).</param>
    /// <returns>The existing deduplicated or newly created entry, or <c>null</c> if open limits are full.</returns>
    public BankTopUpPending? Create(
        string? fileName,
        string login,
        string bin,
        string number,
        long amountVnd,
        CashShopCoinType coinType,
        string? prefix,
        DateTime nowUtc,
        string? rawTicket = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(login);
        ArgumentException.ThrowIfNullOrWhiteSpace(bin);
        ArgumentException.ThrowIfNullOrWhiteSpace(number);

        var trimmedLogin = login.Trim();
        var trimmedBin = bin.Trim();
        var trimmedNumber = number.Trim();
        var normalizedPrefix = NormalizePrefix(prefix);
        var utcNow = nowUtc.ToUniversalTime();
        var ticketHash = string.IsNullOrWhiteSpace(rawTicket) ? null : HashTicket(rawTicket);

        BankTopUpPending? createdOrMatched = null;
        this._stateStore.Update<List<BankTopUpPending>>(
            fileName,
            SectionKey,
            existing =>
            {
                var list = existing ?? [];
                ExpireStale(list, utcNow);

                var dedup = list.FirstOrDefault(e =>
                    IsOpen(e, utcNow)
                    && string.Equals(e.Login, trimmedLogin, StringComparison.OrdinalIgnoreCase)
                    && e.AmountVnd == amountVnd
                    && string.Equals(e.Bin, trimmedBin, StringComparison.Ordinal)
                    && string.Equals(e.Number.Trim(), trimmedNumber, StringComparison.Ordinal));

                if (dedup is not null)
                {
                    AttachTicketHash(dedup, ticketHash);
                    createdOrMatched = dedup;
                    return list;
                }

                var openAllCount = list.Count(e => IsOpen(e, utcNow));
                var openAccountCount = list.Count(e =>
                    IsOpen(e, utcNow)
                    && string.Equals(e.Login, trimmedLogin, StringComparison.OrdinalIgnoreCase));

                if (openAccountCount >= OpenPerAccount || openAllCount >= OpenInAll)
                {
                    createdOrMatched = null;
                    return list;
                }

                var existingCodes = list.Select(e => e.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var code = GenerateUniqueCode(normalizedPrefix, existingCodes);

                var entry = new BankTopUpPending
                {
                    Id = Guid.NewGuid(),
                    Login = trimmedLogin,
                    Code = code,
                    Bin = trimmedBin,
                    Number = trimmedNumber,
                    AmountVnd = amountVnd,
                    CoinType = coinType,
                    Status = BankTopUpPendingStatus.Pending,
                    CreatedUtc = utcNow,
                    ExpiresUtc = utcNow + Lifetime,
                    TicketHashes = [],
                };

                AttachTicketHash(entry, ticketHash);
                list.Add(entry);
                PruneFinished(list);
                createdOrMatched = entry;
                return list;
            });

        return createdOrMatched;
    }

    /// <summary>Transitions a pending or rejected entry to <paramref name="newStatus"/>.</summary>
    /// <remarks>
    /// <see cref="BankTopUpPendingStatus.Credited"/> is terminal and cannot be reverted or re-credited.
    /// A <see cref="BankTopUpPendingStatus.Rejected"/> entry can still transition to <see cref="BankTopUpPendingStatus.Credited"/>
    /// if a delayed bank webhook arrives later.
    /// </remarks>
    /// <param name="fileName">The state file path or name.</param>
    /// <param name="id">The pending entry ID.</param>
    /// <param name="newStatus">The target status (<see cref="BankTopUpPendingStatus.Credited"/>, <see cref="BankTopUpPendingStatus.Rejected"/>, or <see cref="BankTopUpPendingStatus.Expired"/>).</param>
    /// <param name="nowUtc">The transition UTC timestamp.</param>
    /// <param name="note">Optional gateway reference or administrator note.</param>
    /// <returns>The updated entry, or <c>null</c> if not found or already in terminal <see cref="BankTopUpPendingStatus.Credited"/> state.</returns>
    public BankTopUpPending? Finish(
        string? fileName,
        Guid id,
        BankTopUpPendingStatus newStatus,
        DateTime nowUtc,
        string? note = null)
    {
        if (newStatus == BankTopUpPendingStatus.Pending)
        {
            throw new ArgumentOutOfRangeException(nameof(newStatus), "Finish target status cannot be Pending.");
        }

        BankTopUpPending? result = null;
        this._stateStore.Update<List<BankTopUpPending>>(
            fileName,
            SectionKey,
            existing =>
            {
                var list = existing ?? [];
                var entry = list.FirstOrDefault(e => e.Id == id);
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

                if (entry.Status == BankTopUpPendingStatus.Rejected && newStatus != BankTopUpPendingStatus.Credited)
                {
                    result = null;
                    return list;
                }

                entry.Status = newStatus;
                entry.FinishedUtc = nowUtc.ToUniversalTime();
                if (!string.IsNullOrWhiteSpace(note))
                {
                    entry.ResolutionNote = note.Trim();
                }

                result = entry;
                return list;
            });

        return result;
    }

    private static bool IsOpen(BankTopUpPending entry, DateTime utcNow)
        => entry.Status == BankTopUpPendingStatus.Pending && utcNow < entry.ExpiresUtc;

    private static void ExpireStale(List<BankTopUpPending> list, DateTime utcNow)
    {
        foreach (var entry in list)
        {
            if (entry.Status == BankTopUpPendingStatus.Pending && utcNow >= entry.ExpiresUtc)
            {
                entry.Status = BankTopUpPendingStatus.Expired;
                entry.FinishedUtc ??= entry.ExpiresUtc;
            }
        }
    }

    private static void PruneFinished(List<BankTopUpPending> list)
    {
        var doneEntries = list
            .Where(e => e.Status != BankTopUpPendingStatus.Pending)
            .OrderBy(e => e.FinishedUtc ?? e.CreatedUtc)
            .ThenBy(e => e.CreatedUtc)
            .ToList();

        var excess = doneEntries.Count - KeptDone;
        if (excess <= 0)
        {
            return;
        }

        var toRemove = doneEntries.Take(excess).Select(e => e.Id).ToHashSet();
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
