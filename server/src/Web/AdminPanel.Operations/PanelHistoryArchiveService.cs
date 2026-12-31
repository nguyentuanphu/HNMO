// <copyright file="PanelHistoryArchiveService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

/// <summary>
/// Exports a host's pinned and recent AdminPanel save-history snapshots into a deterministic
/// gzipped JSON archive with SHA-256 manifest checksum and strict secret/connection-string redaction,
/// and validates checksums fail-closed before importing during host migration.
/// </summary>
public static class PanelHistoryArchiveService
{
    /// <summary>Current supported archive manifest schema version.</summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>One secret-redacted snapshot entry stored inside a migration archive.</summary>
    /// <param name="SnapshotId">Unique snapshot identifier.</param>
    /// <param name="Section">AdminPanel section or page route.</param>
    /// <param name="AtUtc">UTC timestamp of the snapshot.</param>
    /// <param name="Actor">Administrator identifier.</param>
    /// <param name="SummaryJson">Secret-redacted configuration/summary JSON.</param>
    /// <param name="IsPinned">Whether the snapshot was pinned.</param>
    /// <param name="PinLabel">Optional pin label.</param>
    public sealed record ArchiveSnapshotEntry(
        Guid SnapshotId,
        string Section,
        DateTime AtUtc,
        string Actor,
        string SummaryJson,
        bool IsPinned = false,
        string? PinLabel = null);

    /// <summary>Archive manifest containing schema version, SHA-256 checksum, and sanitized snapshots.</summary>
    /// <param name="SchemaVersion">Archive schema version.</param>
    /// <param name="Sha256Checksum">Lowercase hex SHA-256 checksum over the canonical snapshots payload.</param>
    /// <param name="Snapshots">Deterministically ordered secret-free snapshots.</param>
    public sealed record HistoryArchiveManifest(
        int SchemaVersion,
        string Sha256Checksum,
        IReadOnlyList<ArchiveSnapshotEntry> Snapshots);

    /// <summary>Outcome of validating and importing a save-history archive.</summary>
    /// <param name="Succeeded">Whether checksum and schema validation succeeded.</param>
    /// <param name="ImportedSnapshots">Imported secret-free snapshots on success; empty on failure.</param>
    /// <param name="MessageEn">English status or error message.</param>
    /// <param name="MessageVi">Vietnamese status or error message.</param>
    public sealed record ArchiveImportResult(
        bool Succeeded,
        IReadOnlyList<ArchiveSnapshotEntry> ImportedSnapshots,
        string MessageEn,
        string MessageVi);

    /// <summary>Exports snapshots to a deterministic secret-redacted JSON manifest.</summary>
    /// <param name="snapshots">Snapshots to export.</param>
    /// <returns>Serialized JSON manifest.</returns>
    public static string ExportArchiveJson(IEnumerable<ArchiveSnapshotEntry> snapshots)
    {
        ArgumentNullException.ThrowIfNull(snapshots);

        var sanitized = snapshots
            .Select(s => new ArchiveSnapshotEntry(
                s.SnapshotId,
                s.Section.Trim(),
                s.AtUtc.ToUniversalTime(),
                s.Actor.Trim(),
                PanelSaveHistory.StripSecretsFromJson(s.SummaryJson),
                s.IsPinned,
                s.PinLabel?.Trim()))
            .OrderBy(s => s.Section, StringComparer.OrdinalIgnoreCase)
            .ThenBy(s => s.AtUtc)
            .ThenBy(s => s.SnapshotId)
            .ToList();

        var checksum = ComputeSnapshotsChecksum(sanitized);
        var manifest = new HistoryArchiveManifest(CurrentSchemaVersion, checksum, sanitized);
        return JsonSerializer.Serialize(manifest);
    }

    /// <summary>Exports snapshots to a deterministic gzipped JSON archive.</summary>
    /// <param name="snapshots">Snapshots to export.</param>
    /// <returns>Gzipped UTF-8 manifest bytes.</returns>
    public static byte[] ExportArchiveBytes(IEnumerable<ArchiveSnapshotEntry> snapshots)
    {
        var json = ExportArchiveJson(snapshots);
        var utf8 = Encoding.UTF8.GetBytes(json);

        using var ms = new MemoryStream();
        using (var gzip = new GZipStream(ms, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            gzip.Write(utf8, 0, utf8.Length);
        }

        return ms.ToArray();
    }

    /// <summary>Validates and imports a gzipped JSON archive.</summary>
    /// <param name="archiveBytes">Gzipped archive bytes.</param>
    /// <returns>The import result.</returns>
    public static ArchiveImportResult TryImportArchiveBytes(byte[]? archiveBytes)
    {
        if (archiveBytes is null || archiveBytes.Length == 0)
        {
            return new ArchiveImportResult(
                false,
                [],
                "Archive file is empty or missing.",
                "Tệp lưu trữ bị trống hoặc không tồn tại.");
        }

        try
        {
            using var input = new MemoryStream(archiveBytes);
            using var gzip = new GZipStream(input, CompressionMode.Decompress);
            using var reader = new StreamReader(gzip, Encoding.UTF8);
            var json = reader.ReadToEnd();
            return TryImportArchiveJson(json);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException)
        {
            return new ArchiveImportResult(
                false,
                [],
                "Archive file is corrupt or not a valid gzipped history archive.",
                "Tệp lưu trữ bị hỏng hoặc không phải gói lịch sử nén hợp lệ.");
        }
    }

    /// <summary>Validates schema version and SHA-256 checksum before importing a JSON archive manifest.</summary>
    /// <param name="archiveJson">Raw JSON manifest.</param>
    /// <returns>The import result.</returns>
    public static ArchiveImportResult TryImportArchiveJson(string? archiveJson)
    {
        if (string.IsNullOrWhiteSpace(archiveJson))
        {
            return new ArchiveImportResult(
                false,
                [],
                "Archive manifest JSON is empty.",
                "Nội dung gói lưu trữ bị trống.");
        }

        HistoryArchiveManifest? manifest;
        try
        {
            manifest = JsonSerializer.Deserialize<HistoryArchiveManifest>(archiveJson);
        }
        catch (JsonException)
        {
            return new ArchiveImportResult(
                false,
                [],
                "Archive manifest contains invalid JSON.",
                "Gói lưu trữ chứa JSON không hợp lệ.");
        }

        if (manifest is null || manifest.Snapshots is null)
        {
            return new ArchiveImportResult(
                false,
                [],
                "Archive manifest is missing required snapshot data.",
                "Gói lưu trữ thiếu dữ liệu ảnh chụp bắt buộc.");
        }

        if (manifest.SchemaVersion != CurrentSchemaVersion)
        {
            return new ArchiveImportResult(
                false,
                [],
                $"Unsupported archive schema version {manifest.SchemaVersion}.",
                $"Phiên bản gói lưu trữ {manifest.SchemaVersion} không được hỗ trợ.");
        }

        var expectedChecksum = ComputeSnapshotsChecksum(manifest.Snapshots);
        if (!string.Equals(manifest.Sha256Checksum, expectedChecksum, StringComparison.OrdinalIgnoreCase))
        {
            return new ArchiveImportResult(
                false,
                [],
                "Archive checksum verification failed; archive may be tampered or corrupt.",
                "Xác minh mã kiểm tra (checksum) gói lưu trữ thất bại; dữ liệu có thể đã bị sửa đổi hoặc hỏng.");
        }

        var sanitized = manifest.Snapshots
            .Select(s => s with { SummaryJson = PanelSaveHistory.StripSecretsFromJson(s.SummaryJson) })
            .ToList();

        return new ArchiveImportResult(
            true,
            sanitized,
            $"Imported {sanitized.Count} verified snapshot(s) from archive.",
            $"Đã nhập {sanitized.Count} ảnh chụp đã xác minh từ gói lưu trữ.");
    }

    private static string ComputeSnapshotsChecksum(IReadOnlyList<ArchiveSnapshotEntry> snapshots)
    {
        var canonicalJson = JsonSerializer.Serialize(snapshots);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(canonicalJson));
        return Convert.ToHexStringLower(hash);
    }
}
