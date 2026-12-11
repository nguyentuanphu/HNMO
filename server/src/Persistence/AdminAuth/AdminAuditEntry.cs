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

    /// <summary>Verifies an ordered sequence (oldest to newest) of <see cref="AdminAuditEntry"/> rows.</summary>
    /// <param name="orderedEntries">Entries ordered by <c>StartedAt, Id</c>.</param>
    /// <returns>The verification status.</returns>
    public static AdminAuditChainStatus Verify(IReadOnlyList<AdminAuditEntry> orderedEntries)
    {
        ArgumentNullException.ThrowIfNull(orderedEntries);
        var expectedPrev = string.Empty;
        var checkedCount = 0;
        foreach (var entry in orderedEntries)
        {
            if (string.Equals(entry.Outcome, "Pending", StringComparison.Ordinal) && string.IsNullOrEmpty(entry.EntryHash))
            {
                continue;
            }

            if (string.IsNullOrEmpty(entry.EntryHash))
            {
                // Legacy pre-K3 row without a hash: do not fail legacy rows, reset expectedPrev for the first hashed row.
                if (checkedCount == 0)
                {
                    continue;
                }

                return new AdminAuditChainStatus(false, checkedCount, entry.Id);
            }

            if (!string.Equals(entry.PrevHash, expectedPrev, StringComparison.Ordinal))
            {
                return new AdminAuditChainStatus(false, checkedCount, entry.Id);
            }

            var actual = ComputeHash(entry, expectedPrev);
            if (!string.Equals(entry.EntryHash, actual, StringComparison.Ordinal))
            {
                return new AdminAuditChainStatus(false, checkedCount, entry.Id);
            }

            expectedPrev = entry.EntryHash;
            checkedCount++;
        }

        return new AdminAuditChainStatus(true, checkedCount, null);
    }
}
