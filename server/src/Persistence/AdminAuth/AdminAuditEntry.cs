// <copyright file="AdminAuditEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.AdminAuth;

/// <summary>A durable record of an attempted administrative action. Pending means its outcome is unknown.</summary>
public sealed class AdminAuditEntry
{
    /// <summary>Gets or sets the audit identifier.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the UTC start time.</summary>
    public DateTime StartedAt { get; set; }

    /// <summary>Gets or sets the UTC completion time.</summary>
    public DateTime? CompletedAt { get; set; }

    /// <summary>Gets or sets the stable principal identifier.</summary>
    public string PrincipalId { get; set; } = string.Empty;

    /// <summary>Gets or sets the display name.</summary>
    public string PrincipalName { get; set; } = string.Empty;

    /// <summary>Gets or sets the initiating front end.</summary>
    public string Frontend { get; set; } = string.Empty;

    /// <summary>Gets or sets the operation name.</summary>
    public string Operation { get; set; } = string.Empty;

    /// <summary>Gets or sets the sanitized arguments.</summary>
    public string ArgumentsJson { get; set; } = "{}";

    /// <summary>Gets or sets the sanitized result projection.</summary>
    public string ResultJson { get; set; } = "{}";

    /// <summary>Gets or sets the action outcome, without exception details.</summary>
    public string Outcome { get; set; } = "Pending";

    /// <summary>Gets or sets the previous finalized entry's SHA-256 hash in the append-only audit chain (K3).</summary>
    public string PrevHash { get; set; } = string.Empty;

    /// <summary>Gets or sets this entry's SHA-256 hash over <see cref="PrevHash"/> and canonical fields (K3).</summary>
    public string EntryHash { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the position of this entry in the hash chain (1, 2, 3, ...), assigned when the entry is sealed (K3).
    /// 0 means not sealed yet (pending) or written before the chain existed. The chain follows this order, not
    /// <see cref="StartedAt"/>, because entries are sealed when they complete and long actions complete out of order.
    /// </summary>
    public long ChainSequence { get; set; }
}

/// <summary>
/// Result of verifying the append-only <see cref="AdminAuditEntry"/> hash chain (K3).
/// </summary>
/// <param name="IsValid">True when every finalized entry matches its predecessor and canonical hash.</param>
/// <param name="CheckedCount">Number of finalized entries checked.</param>
/// <param name="FirstBrokenEntryId">The first broken entry's <see cref="AdminAuditEntry.Id"/>, if tampered.</param>
public sealed record AdminAuditChainStatus(bool IsValid, int CheckedCount, Guid? FirstBrokenEntryId = null);

/// <summary>
/// Computes and verifies SHA-256 hash chains for <see cref="AdminAuditEntry"/> rows (K3).
/// </summary>
public static class AdminAuditHashChain
{
    /// <summary>Returns whether <paramref name="entry"/> is final and still needs its place in the chain.</summary>
    /// <param name="entry">The audit entry.</param>
    /// <returns><see langword="true"/> when it must be sealed before it is saved.</returns>
    public static bool NeedsSeal(AdminAuditEntry entry)
        => !string.Equals(entry.Outcome, "Pending", StringComparison.Ordinal) && string.IsNullOrEmpty(entry.EntryHash);

    /// <summary>Puts <paramref name="entry"/> at the end of the chain whose last entry has <paramref name="headSequence"/> and <paramref name="headHash"/>.</summary>
    /// <param name="entry">The final entry to seal.</param>
    /// <param name="headSequence">The sequence of the current last sealed entry (0 when the chain is empty).</param>
    /// <param name="headHash">The hash of the current last sealed entry (empty when the chain is empty).</param>
    public static void Seal(AdminAuditEntry entry, long headSequence, string headHash)
    {
        ArgumentNullException.ThrowIfNull(entry);
        entry.ChainSequence = headSequence + 1;
        entry.PrevHash = headHash;
        entry.EntryHash = ComputeHash(entry, headHash);
    }

    /// <summary>Computes the SHA-256 hex digest for <paramref name="entry"/> chained onto <paramref name="prevHash"/>.</summary>
    /// <param name="entry">The audit entry.</param>
    /// <param name="prevHash">The predecessor's hash (empty for the first entry).</param>
    /// <returns>Uppercase 64-char hex SHA-256 digest.</returns>
    public static string ComputeHash(AdminAuditEntry entry, string? prevHash)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var payload = string.Join(
            '|',
            prevHash ?? string.Empty,
            entry.ChainSequence.ToString(System.Globalization.CultureInfo.InvariantCulture),
            entry.Id.ToString("D"),
            (entry.StartedAt.ToUniversalTime().Ticks / TimeSpan.TicksPerMillisecond).ToString(System.Globalization.CultureInfo.InvariantCulture),
            entry.PrincipalId,
            entry.PrincipalName,
            entry.Frontend,
            entry.Operation,
            entry.ArgumentsJson,
            entry.ResultJson,
            entry.Outcome);
        var bytes = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(payload));
        return Convert.ToHexString(bytes);
    }

    /// <summary>
    /// Verifies the chain: every sealed entry (<see cref="AdminAuditEntry.ChainSequence"/> &gt; 0), in sequence order,
    /// must follow the previous one without a gap, point at its hash and match its own recomputed hash. An edited row
    /// fails its hash; a deleted row leaves a gap and breaks the next row's <see cref="AdminAuditEntry.PrevHash"/>.
    /// Rows that are pending, or older than the chain (sequence 0 and no hash), are not part of it. A row that has a hash
    /// but no sequence was tampered with. Removing only the newest rows cannot be seen from the rows alone.
    /// </summary>
    /// <param name="entries">The stored entries, in any order.</param>
    /// <returns>The verification status.</returns>
    public static AdminAuditChainStatus Verify(IReadOnlyList<AdminAuditEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        if (entries.FirstOrDefault(e => e.ChainSequence <= 0 && !string.IsNullOrEmpty(e.EntryHash)) is { } orphan)
        {
            return new AdminAuditChainStatus(false, 0, orphan.Id);
        }

        var expectedPrev = string.Empty;
        var expectedSequence = 1L;
        var checkedCount = 0;
        foreach (var entry in entries.Where(e => e.ChainSequence > 0).OrderBy(e => e.ChainSequence).ThenBy(e => e.Id))
        {
            if (entry.ChainSequence != expectedSequence
                || !string.Equals(entry.PrevHash, expectedPrev, StringComparison.Ordinal)
                || !string.Equals(entry.EntryHash, ComputeHash(entry, expectedPrev), StringComparison.Ordinal))
            {
                return new AdminAuditChainStatus(false, checkedCount, entry.Id);
            }

            expectedPrev = entry.EntryHash;
            expectedSequence++;
            checkedCount++;
        }

        return new AdminAuditChainStatus(true, checkedCount, null);
    }
}
