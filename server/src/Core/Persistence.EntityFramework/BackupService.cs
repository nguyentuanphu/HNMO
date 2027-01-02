// <copyright file="BackupService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Security.Cryptography;
using System.Threading;

/// <summary>
/// Checksum-verified backup manifest creation and atomic staged restore using <see cref="RestoreCopies"/>
/// naming (<c>_rst_</c> staging copy and <c>_old_</c> backup copy). Any failure before or during the swap
/// rolls back so the original database remains intact and accepting connections.
/// </summary>
public static class BackupService
{
    /// <summary>Creates a backup manifest for <paramref name="payload"/>.</summary>
    /// <param name="databaseName">The database name.</param>
    /// <param name="payload">The raw backup payload bytes.</param>
    /// <param name="createdAtUtc">The creation timestamp.</param>
    /// <returns>The <see cref="BackupManifest"/>.</returns>
    public static BackupManifest CreateManifest(string databaseName, ReadOnlySpan<byte> payload, DateTimeOffset createdAtUtc)
    {
        if (!RestoreCopies.IsValidTargetName(databaseName))
        {
            throw new ArgumentException($"Database name '{databaseName}' is not valid for backup/restore.", nameof(databaseName));
        }

        return new BackupManifest(
            databaseName,
            payload.Length,
            Convert.ToHexStringLower(SHA256.HashData(payload)),
            createdAtUtc);
    }

    /// <summary>Verifies that <paramref name="payload"/> matches <paramref name="expectedSha256Hex"/>.</summary>
    /// <param name="payload">The payload bytes.</param>
    /// <param name="expectedSha256Hex">Expected SHA-256 hex string (case-insensitive).</param>
    /// <returns><c>true</c> if the checksum matches.</returns>
    public static bool VerifyChecksum(ReadOnlySpan<byte> payload, string? expectedSha256Hex)
    {
        if (string.IsNullOrWhiteSpace(expectedSha256Hex))
        {
            return false;
        }

        var actual = Convert.ToHexStringLower(SHA256.HashData(payload));
        var expected = expectedSha256Hex.Trim().ToLowerInvariant();
        return actual.Length == expected.Length
            && CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(actual),
                Encoding.ASCII.GetBytes(expected));
    }

    /// <summary>
    /// Performs an atomic staged restore of <paramref name="payload"/> into <paramref name="databaseName"/>.
    /// Rolls back automatically if any step fails after staging starts, keeping original data untouched.
    /// </summary>
    /// <param name="databaseName">Target live database name.</param>
    /// <param name="payload">Backup payload bytes.</param>
    /// <param name="expectedSha256Hex">Expected SHA-256 hex digest of <paramref name="payload"/>.</param>
    /// <param name="target">Database operations target.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The <see cref="BackupRestoreResult"/>.</returns>
    public static async Task<BackupRestoreResult> RestoreDatabaseAsync(
        string databaseName,
        ReadOnlyMemory<byte> payload,
        string? expectedSha256Hex,
        IBackupRestoreTarget target,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!RestoreCopies.IsValidTargetName(databaseName))
        {
            return new BackupRestoreResult(false, false, $"Database name '{databaseName}' is invalid.");
        }

        if (payload.IsEmpty || !VerifyChecksum(payload.Span, expectedSha256Hex))
        {
            return new BackupRestoreResult(false, false, "Backup payload checksum verification failed.");
        }

        var restoreId = Guid.NewGuid();
        var filledName = RestoreCopies.GetFilledName(databaseName, restoreId);
        var oldName = RestoreCopies.GetOldName(databaseName, restoreId);
        var blocked = false;
        var movedOld = false;
        var movedFilled = false;

        try
        {
            // Stage 1: build and verify the replacement copy before touching the live database.
            await target.CreateDatabaseAsync(filledName, cancellationToken).ConfigureAwait(false);
            await target.LoadPayloadAsync(filledName, payload, cancellationToken).ConfigureAwait(false);

            // Stage 2: block new connections AND terminate open sessions before renaming.
            await target.BlockConnectionsAsync(databaseName, cancellationToken).ConfigureAwait(false);
            blocked = true;
            await target.TerminateConnectionsAsync(databaseName, cancellationToken).ConfigureAwait(false);
            await target.RenameDatabaseAsync(databaseName, oldName, cancellationToken).ConfigureAwait(false);
            movedOld = true;
            await target.TerminateConnectionsAsync(filledName, cancellationToken).ConfigureAwait(false);
            await target.RenameDatabaseAsync(filledName, databaseName, cancellationToken).ConfigureAwait(false);
            movedFilled = true;
            await target.AllowConnectionsAsync(databaseName, cancellationToken).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // Restore failure must roll back cleanly instead of leaving the DB unavailable.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            var rolledBack = false;
            try
            {
                if (movedFilled)
                {
                    await target.TerminateConnectionsAsync(databaseName, CancellationToken.None).ConfigureAwait(false);
                    await target.RenameDatabaseAsync(databaseName, filledName, CancellationToken.None).ConfigureAwait(false);
                }

                if (movedOld)
                {
                    await target.TerminateConnectionsAsync(oldName, CancellationToken.None).ConfigureAwait(false);
                    await target.RenameDatabaseAsync(oldName, databaseName, CancellationToken.None).ConfigureAwait(false);
                }

                if (blocked)
                {
                    await target.AllowConnectionsAsync(databaseName, CancellationToken.None).ConfigureAwait(false);
                }

                rolledBack = true;
            }
#pragma warning disable CA1031 // Preserve the original failure reason; RestoreCopies.RecoverAsync handles leftovers on next start.
            catch
#pragma warning restore CA1031
            {
            }

            var cleanupSucceeded = true;
            string? cleanupError = null;
            try
            {
                await target.DropDatabaseIfExistsAsync(filledName, CancellationToken.None).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // Cleanup failure must never overwrite RolledBack status.
            catch (Exception cleanupEx)
#pragma warning restore CA1031
            {
                cleanupSucceeded = false;
                cleanupError = cleanupEx.Message;
            }

            return new BackupRestoreResult(false, rolledBack, ex.Message, cleanupSucceeded, cleanupError);
        }

        // Best-effort cleanup of the old copy only after the new database is live and accepting connections.
        try
        {
            await target.DropDatabaseIfExistsAsync(oldName, CancellationToken.None).ConfigureAwait(false);
            return new BackupRestoreResult(true, false, null, CleanupSucceeded: true, CleanupError: null);
        }
#pragma warning disable CA1031 // Cleanup is best effort; RestoreCopies.CleanUpAsync removes leftovers later.
        catch (Exception cleanupEx)
#pragma warning restore CA1031
        {
            return new BackupRestoreResult(true, false, null, CleanupSucceeded: false, CleanupError: cleanupEx.Message);
        }
    }
}
