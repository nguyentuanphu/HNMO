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
/// <param name="IsValid">True when the chain was verified and every finalized entry matches its predecessor and canonical hash.</param>
/// <param name="CheckedCount">Number of finalized entries checked.</param>
/// <param name="FirstBrokenEntryId">The first broken entry's <see cref="AdminAuditEntry.Id"/>, if tampered.</param>
public sealed record AdminAuditChainStatus(bool IsValid, int CheckedCount, Guid? FirstBrokenEntryId = null)
{
    /// <summary>
    /// Gets the status of a store that could not verify the chain (no chain support, or verification failed to run).
    /// It is neither valid nor broken.
    /// </summary>
    public static AdminAuditChainStatus Unknown { get; } = new(false, 0, null) { IsVerified = false };

    /// <summary>
    /// Gets a value indicating whether the chain was actually verified. When <see langword="false"/> the result is
    /// unknown: <see cref="IsValid"/> is <see langword="false"/> but nothing was found broken either.
    /// </summary>
    public bool IsVerified { get; init; } = true;

    /// <summary>Gets a value indicating whether the chain was verified and found broken.</summary>
    public bool IsBroken => this.IsVerified && !this.IsValid;
}

/// <summary>
/// Computes and verifies SHA-256 hash chains for <see cref="AdminAuditEntry"/> rows (K3).
/// </summary>
/// <remarks>
/// <para>
/// Payload versions: version 1 (the first sealed rows) joined the fields with <c>|</c>, which is ambiguous because a
/// field may itself contain <c>|</c> (two different entries could produce the same payload). Version 2, used for every
/// new seal, starts with <see cref="PayloadV2Marker"/> and writes each field as its UTF-8 byte length, a colon and the
/// field itself, so the fields can always be told apart. When verifying, a row may use version 1 only while no earlier
/// row of the chain uses version 2: the chain can switch from version 1 to version 2 once, never back.
/// </para>
/// <para>
/// What the chain does not detect: it proves that the rows that are there were not edited, reordered, or removed from
/// the middle. Removing the newest rows (the end of the chain) leaves a shorter chain that is still valid, and
/// <c>TRUNCATE</c> leaves an empty chain that is still valid. Both are left to the database: the append-only row
/// trigger refuses <c>DELETE</c> of sealed rows and a statement trigger refuses <c>TRUNCATE</c> (migrations
/// <c>AddAdminAuditHashChain</c> and <c>AddAdminAuditChainGuards</c>), but a database superuser can switch triggers off.
/// Keep an external copy of the newest <see cref="AdminAuditEntry.ChainSequence"/> and <see cref="AdminAuditEntry.EntryHash"/>
/// (for example in backups or log shipping) to detect that.
/// </para>
/// </remarks>
public static class AdminAuditHashChain
{
    /// <summary>The marker at the start of a version 2 payload (length-prefixed fields).</summary>
    public const string PayloadV2Marker = "HNMO-AUDIT-V2";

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

    /// <summary>
    /// Computes the SHA-256 hex digest for <paramref name="entry"/> chained onto <paramref name="prevHash"/>, with the
    /// current (version 2, unambiguous) payload. Every new seal uses it.
    /// </summary>
    /// <param name="entry">The audit entry.</param>
    /// <param name="prevHash">The predecessor's hash (empty for the first entry).</param>
    /// <returns>Uppercase 64-char hex SHA-256 digest.</returns>
    public static string ComputeHash(AdminAuditEntry entry, string? prevHash)
        => Digest(BuildPayload(entry, prevHash));

    /// <summary>
    /// Computes the digest with the version 1 payload (fields joined with <c>|</c>). Only used to verify rows that were
    /// sealed before version 2 existed.
    /// </summary>
    /// <param name="entry">The audit entry.</param>
    /// <param name="prevHash">The predecessor's hash (empty for the first entry).</param>
    /// <returns>Uppercase 64-char hex SHA-256 digest.</returns>
    public static string ComputeLegacyHash(AdminAuditEntry entry, string? prevHash)
        => Digest(BuildLegacyPayload(entry, prevHash));

    /// <summary>
    /// Builds the version 2 payload: <see cref="PayloadV2Marker"/>, then for each field its UTF-8 byte length, a colon
    /// and the field. A field can contain any character (including <c>|</c> and digits) and still never runs into the
    /// next one, so two different entries never share a payload.
    /// </summary>
    /// <param name="entry">The audit entry.</param>
    /// <param name="prevHash">The predecessor's hash (empty for the first entry).</param>
    /// <returns>The payload that is hashed.</returns>
    public static string BuildPayload(AdminAuditEntry entry, string? prevHash)
    {
        var builder = new System.Text.StringBuilder(PayloadV2Marker);
        foreach (var value in Fields(entry, prevHash))
        {
            var field = value ?? string.Empty;
            builder.Append(System.Text.Encoding.UTF8.GetByteCount(field).ToString(System.Globalization.CultureInfo.InvariantCulture))
                .Append(':')
                .Append(field);
        }

        return builder.ToString();
    }

    /// <summary>Builds the version 1 payload (fields joined with <c>|</c>; ambiguous, kept only to verify old rows).</summary>
    /// <param name="entry">The audit entry.</param>
    /// <param name="prevHash">The predecessor's hash (empty for the first entry).</param>
    /// <returns>The payload that was hashed by version 1.</returns>
    public static string BuildLegacyPayload(AdminAuditEntry entry, string? prevHash)
        => string.Join('|', Fields(entry, prevHash));

    /// <summary>
    /// Verifies the chain: every sealed entry (<see cref="AdminAuditEntry.ChainSequence"/> &gt; 0), in sequence order,
    /// must follow the previous one without a gap, point at its hash and match its own recomputed hash. An edited row
    /// fails its hash; a deleted row leaves a gap and breaks the next row's <see cref="AdminAuditEntry.PrevHash"/>.
    /// Rows that are pending, or older than the chain (sequence 0 and no hash), are not part of it. A row that has a hash
    /// but no sequence was tampered with. Rows may use the version 1 payload only until the first version 2 row.
    /// Removing only the newest rows, or all rows (<c>TRUNCATE</c>), cannot be seen from the rows alone (see the
    /// remarks of <see cref="AdminAuditHashChain"/>).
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
        var legacyAllowed = true;
        foreach (var entry in entries.Where(e => e.ChainSequence > 0).OrderBy(e => e.ChainSequence).ThenBy(e => e.Id))
        {
            if (entry.ChainSequence != expectedSequence
                || !string.Equals(entry.PrevHash, expectedPrev, StringComparison.Ordinal))
            {
                return new AdminAuditChainStatus(false, checkedCount, entry.Id);
            }

            if (string.Equals(entry.EntryHash, ComputeHash(entry, expectedPrev), StringComparison.Ordinal))
            {
                legacyAllowed = false;
            }
            else if (!legacyAllowed || !string.Equals(entry.EntryHash, ComputeLegacyHash(entry, expectedPrev), StringComparison.Ordinal))
            {
                return new AdminAuditChainStatus(false, checkedCount, entry.Id);
            }

            expectedPrev = entry.EntryHash;
            expectedSequence++;
            checkedCount++;
        }

        return new AdminAuditChainStatus(true, checkedCount, null);
    }

    private static string Digest(string payload)
        => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(payload)));

    private static string[] Fields(AdminAuditEntry entry, string? prevHash)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return
        [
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
            entry.Outcome,
        ];
    }
}
