// <copyright file="BackupArchiveIntegrityVerifier.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

/// <summary>Result of pre-restore backup archive validation (<c>HVR-110-BACKUP-VERIFIER</c>).</summary>
public sealed record BackupIntegrityCheckResult(
    bool IsValid,
    string Format,
    string ComputedSha256,
    string MessageEn,
    string MessageVi,
    IReadOnlyList<string> FailureReasonsEn,
    IReadOnlyList<string> FailureReasonsVi);

/// <summary>
/// Deterministic PG16 backup archive integrity &amp; pre-restore validator (<c>HVR-110-BACKUP-VERIFIER</c>):
/// validates <c>.hnmo</c>, <c>.dump</c>, and <c>.sql</c> backups for non-zero size, header/magic bytes,
/// SHA-256 sidecar match, and schema/version compatibility, failing closed with EN/VI messages.
/// </summary>
public static class BackupArchiveIntegrityVerifier
{
    private static readonly byte[] HnmoMagic = "HNMO"u8.ToArray();
    private static readonly byte[] PgDumpMagic = "PGDMP"u8.ToArray();

    /// <summary>Validates an archive file on disk and its SHA-256 sidecar file (<c>&lt;archive&gt;.sha256</c>).</summary>
    /// <param name="archivePath">Path to the <c>.hnmo</c>, <c>.dump</c>, or <c>.sql</c> backup file.</param>
    /// <param name="sha256SidecarPath">Optional explicit path to the <c>.sha256</c> sidecar; defaults to <c>archivePath + ".sha256"</c>.</param>
    /// <param name="archiveSchemaVersion">Schema version recorded for the backup archive.</param>
    /// <param name="minSupportedSchemaVersion">Minimum compatible schema version.</param>
    /// <param name="maxSupportedSchemaVersion">Maximum compatible schema version.</param>
    /// <returns>Fail-closed <see cref="BackupIntegrityCheckResult"/>.</returns>
    public static BackupIntegrityCheckResult VerifyFile(
        string archivePath,
        string? sha256SidecarPath,
        int archiveSchemaVersion,
        int minSupportedSchemaVersion,
        int maxSupportedSchemaVersion)
    {
        if (string.IsNullOrWhiteSpace(archivePath) || !File.Exists(archivePath))
        {
            return Fail(
                Path.GetExtension(archivePath ?? string.Empty).ToLowerInvariant(),
                string.Empty,
                "Backup archive file does not exist.",
                "Tệp sao lưu không tồn tại.");
        }

        string sidecar = string.IsNullOrWhiteSpace(sha256SidecarPath) ? archivePath + ".sha256" : sha256SidecarPath;
        if (!File.Exists(sidecar))
        {
            return Fail(
                Path.GetExtension(archivePath).ToLowerInvariant(),
                string.Empty,
                "SHA-256 sidecar file is missing; refusing restore.",
                "Thiếu tệp kiểm tra SHA-256; từ chối khôi phục.");
        }

        byte[] data = File.ReadAllBytes(archivePath);
        string expectedHex = ParseSha256Token(File.ReadAllText(sidecar));
        return VerifyBytes(
            Path.GetFileName(archivePath),
            data,
            expectedHex,
            archiveSchemaVersion,
            minSupportedSchemaVersion,
            maxSupportedSchemaVersion);
    }

    /// <summary>Validates in-memory backup archive bytes against expected SHA-256 and schema version bounds.</summary>
    /// <param name="fileName">Archive file name (used to determine <c>.hnmo</c> / <c>.dump</c> / <c>.sql</c> format).</param>
    /// <param name="archiveBytes">Raw archive bytes.</param>
    /// <param name="expectedSha256Hex">Expected 64-character SHA-256 hex digest from sidecar.</param>
    /// <param name="archiveSchemaVersion">Schema version recorded for the backup archive.</param>
    /// <param name="minSupportedSchemaVersion">Minimum compatible schema version.</param>
    /// <param name="maxSupportedSchemaVersion">Maximum compatible schema version.</param>
    /// <returns>Fail-closed <see cref="BackupIntegrityCheckResult"/>.</returns>
    public static BackupIntegrityCheckResult VerifyBytes(
        string fileName,
        byte[]? archiveBytes,
        string? expectedSha256Hex,
        int archiveSchemaVersion,
        int minSupportedSchemaVersion,
        int maxSupportedSchemaVersion)
    {
        string ext = Path.GetExtension(fileName ?? string.Empty).ToLowerInvariant();
        var reasonsEn = new List<string>();
        var reasonsVi = new List<string>();

        if (ext is not (".hnmo" or ".dump" or ".sql"))
        {
            reasonsEn.Add($"Unsupported backup format '{ext}'.");
            reasonsVi.Add($"Định dạng sao lưu không được hỗ trợ '{ext}'.");
            return new BackupIntegrityCheckResult(
                false,
                ext,
                string.Empty,
                reasonsEn[0],
                reasonsVi[0],
                reasonsEn,
                reasonsVi);
        }

        if (archiveBytes is null || archiveBytes.Length == 0)
        {
            reasonsEn.Add("Backup archive is empty (0 bytes) or truncated.");
            reasonsVi.Add("Tệp sao lưu bị rỗng (0 byte) hoặc bị cắt cụt.");
            return new BackupIntegrityCheckResult(
                false,
                ext,
                string.Empty,
                reasonsEn[0],
                reasonsVi[0],
                reasonsEn,
                reasonsVi);
        }

        string computedSha256 = Convert.ToHexStringLower(SHA256.HashData(archiveBytes));

        if (!HasValidHeader(ext, archiveBytes))
        {
            reasonsEn.Add($"Invalid or truncated header/magic bytes for '{ext}' archive.");
            reasonsVi.Add($"Header/magic bytes không hợp lệ hoặc bị cắt cụt cho tệp '{ext}'.");
        }

        string normalizedExpected = ParseSha256Token(expectedSha256Hex);
        if (normalizedExpected.Length != 64 ||
            !CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(computedSha256),
                Encoding.ASCII.GetBytes(normalizedExpected)))
        {
            reasonsEn.Add("SHA-256 checksum mismatch; archive may be tampered or corrupted.");
            reasonsVi.Add("Mã SHA-256 không khớp; tệp sao lưu có thể đã bị sửa đổi hoặc hỏng.");
        }

        if (archiveSchemaVersion < minSupportedSchemaVersion || archiveSchemaVersion > maxSupportedSchemaVersion)
        {
            reasonsEn.Add($"Incompatible schema version v{archiveSchemaVersion} (supported v{minSupportedSchemaVersion}..v{maxSupportedSchemaVersion}).");
            reasonsVi.Add($"Phiên bản schema v{archiveSchemaVersion} không tương thích (hỗ trợ v{minSupportedSchemaVersion}..v{maxSupportedSchemaVersion}).");
        }

        if (reasonsEn.Count > 0)
        {
            return new BackupIntegrityCheckResult(
                false,
                ext,
                computedSha256,
                string.Join(" ", reasonsEn),
                string.Join(" ", reasonsVi),
                reasonsEn,
                reasonsVi);
        }

        return new BackupIntegrityCheckResult(
            true,
            ext,
            computedSha256,
            $"Backup archive verified ({ext}, {archiveBytes.Length} bytes, schema v{archiveSchemaVersion}).",
            $"Đã xác minh tệp sao lưu ({ext}, {archiveBytes.Length} byte, schema v{archiveSchemaVersion}).",
            reasonsEn,
            reasonsVi);
    }

    private static bool HasValidHeader(string ext, byte[] bytes)
    {
        if (ext == ".hnmo")
        {
            return bytes.Length >= 16 && bytes.AsSpan(0, HnmoMagic.Length).SequenceEqual(HnmoMagic);
        }

        if (ext == ".dump")
        {
            return bytes.Length >= 16 && bytes.AsSpan(0, PgDumpMagic.Length).SequenceEqual(PgDumpMagic);
        }

        if (ext == ".sql")
        {
            if (bytes.Length < 8)
            {
                return false;
            }

            string head = Encoding.UTF8.GetString(bytes, 0, Math.Min(bytes.Length, 128)).TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
            return head.StartsWith("--", StringComparison.Ordinal) ||
                   head.StartsWith("/*", StringComparison.Ordinal) ||
                   head.StartsWith("SET ", StringComparison.OrdinalIgnoreCase) ||
                   head.StartsWith("BEGIN", StringComparison.OrdinalIgnoreCase) ||
                   head.StartsWith("CREATE ", StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }

    private static string ParseSha256Token(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var token = raw.Trim().Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)[0];
        return token.ToLowerInvariant();
    }

    private static BackupIntegrityCheckResult Fail(string format, string sha, string en, string vi) =>
        new(false, format, sha, en, vi, new[] { en }, new[] { vi });
}
