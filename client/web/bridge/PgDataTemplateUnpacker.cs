// <copyright file="PgDataTemplateUnpacker.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

using System;
using System.Collections.Generic;
using System.Formats.Tar;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ZstdSharp;

namespace HNMO.Web;

/// <summary>Metadata emitted by CI for <c>app/pgdata-template/pgdata-template.meta.json</c>.</summary>
internal sealed record PgDataTemplateMeta(
    int SchemaVersion,
    string PostgresVersion,
    string ArchiveFile,
    string Sha256,
    long UncompressedBytes,
    string HnmoVersion);

/// <summary>Result of attempting to unpack a pre-seeded <c>pgdata-template</c>.</summary>
internal sealed record PgDataUnpackResult(
    bool UsedTemplate,
    bool FallbackToLiveInit,
    string MessageEn,
    string MessageVi,
    string? GeneratedAppPassword = null,
    string? InstallId = null);

/// <summary>
/// Unpacks <c>app/pgdata-template/pgdata-template.tar.zst</c> into <c>data/pgdata/</c> on fresh installs,
/// enforcing SHA-256 verification, path-traversal and zip-bomb guards, fresh CSPRNG secrets, and loopback
/// <c>scram-sha-256</c>-only <c>pg_hba.conf</c>.
/// </summary>
internal static class PgDataTemplateUnpacker
{
    public const string ReadyMarkerFileName = "hnmo-template.ready";
    public static readonly TimeSpan DefaultSingleUserTimeout = TimeSpan.FromSeconds(30);
    private const long ExtraSafetyMarginBytes = 256L * 1024 * 1024;

    // PostgreSQL doesn't start when pg_hba.conf begins with a byte order mark.
    private static readonly Encoding Utf8WithoutBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Generates a fresh CSPRNG base64url password (at least 32 random bytes).</summary>
    public static string GenerateFreshPassword(int byteLength = 32)
    {
        byte[] bytes = RandomNumberGenerator.GetBytes(Math.Max(32, byteLength));
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    /// <summary>Validates that an archive entry path stays strictly inside <paramref name="stagingRoot"/>.</summary>
    public static bool IsSafeArchiveEntryPath(string entryName, string stagingRoot, out string fullDestination)
    {
        fullDestination = string.Empty;
        if (string.IsNullOrWhiteSpace(entryName))
        {
            return false;
        }

        string trimmed = entryName.Replace('\\', '/');
        if (trimmed.StartsWith("./", StringComparison.Ordinal))
        {
            trimmed = trimmed[2..];
        }

        if (trimmed.StartsWith("/", StringComparison.Ordinal)
            || trimmed.Contains(':', StringComparison.Ordinal)
            || entryName.Contains("..", StringComparison.Ordinal))
        {
            return false;
        }

        string normalizedRel = entryName.TrimStart('.', '/', '\\');
        if (string.IsNullOrEmpty(normalizedRel) || normalizedRel == ".")
        {
            fullDestination = Path.GetFullPath(stagingRoot);
            return true;
        }

        string rootFull = Path.GetFullPath(stagingRoot);
        if (!rootFull.EndsWith(Path.DirectorySeparatorChar))
        {
            rootFull += Path.DirectorySeparatorChar;
        }

        string candidate = Path.GetFullPath(Path.Combine(rootFull, normalizedRel));
        if (!candidate.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        fullDestination = candidate;
        return true;
    }

    /// <summary>
    /// Attempts to unpack the pre-seeded template when <c>data/pgdata/PG_VERSION</c> is missing.
    /// Never overwrites an existing cluster; falls back to live <c>initdb</c> on any mismatch/corruption.
    /// </summary>
    public static async Task<PgDataUnpackResult> TryUnpackAsync(
        string templateDir,
        string pgDataDir,
        string configDir,
        string expectedPostgresVersion,
        long availableFreeBytes,
        CancellationToken cancellationToken = default,
        string? overridePassword = null,
        Func<string, string, CancellationToken, Task>? rotatePasswordAsync = null)
    {
        if (File.Exists(Path.Combine(pgDataDir, "PG_VERSION"))
            || (Directory.Exists(pgDataDir) && Directory.EnumerateFileSystemEntries(pgDataDir).Any()))
        {
            return new PgDataUnpackResult(
                UsedTemplate: false,
                FallbackToLiveInit: false,
                "Existing PostgreSQL cluster preserved.",
                "Đã giữ nguyên cụm PostgreSQL hiện có.");
        }

        string metaPath = Path.Combine(templateDir, "pgdata-template.meta.json");
        if (!File.Exists(metaPath))
        {
            return Fallback(
                "Pre-seeded template metadata not found; falling back to live database initialization.",
                "Không thấy tệp mô tả dữ liệu mẫu; chuyển sang khởi tạo cơ sở dữ liệu trực tiếp.");
        }

        PgDataTemplateMeta? meta;
        try
        {
            string json = await File.ReadAllTextAsync(metaPath, cancellationToken).ConfigureAwait(false);
            meta = JsonSerializer.Deserialize<PgDataTemplateMeta>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            return Fallback(
                $"Pre-seeded template metadata unreadable ({ex.Message}); falling back to live initialization.",
                $"Không đọc được mô tả dữ liệu mẫu ({ex.Message}); chuyển sang khởi tạo trực tiếp.");
        }

        if (meta is null || meta.SchemaVersion != 1 || string.IsNullOrWhiteSpace(meta.ArchiveFile))
        {
            return Fallback(
                "Unsupported pre-seeded template metadata; falling back to live initialization.",
                "Định dạng mô tả dữ liệu mẫu không hợp lệ; chuyển sang khởi tạo trực tiếp.");
        }

        if (!string.Equals(meta.PostgresVersion, expectedPostgresVersion, StringComparison.OrdinalIgnoreCase))
        {
            return Fallback(
                $"Template PostgreSQL version {meta.PostgresVersion} does not match bundled {expectedPostgresVersion}; falling back to live initialization.",
                $"Phiên bản PostgreSQL mẫu ({meta.PostgresVersion}) không khớp bản đóng gói ({expectedPostgresVersion}); chuyển sang khởi tạo trực tiếp.");
        }

        long requiredBytes = (long)Math.Ceiling(meta.UncompressedBytes * 1.25) + ExtraSafetyMarginBytes;
        if (availableFreeBytes < requiredBytes)
        {
            return Fallback(
                "Insufficient free disk space for template unpack; falling back to live initialization.",
                "Không đủ dung lượng đĩa trống để giải nén dữ liệu mẫu; chuyển sang khởi tạo trực tiếp.");
        }

        string archivePath = Path.Combine(templateDir, Path.GetFileName(meta.ArchiveFile));
        if (!File.Exists(archivePath))
        {
            return Fallback(
                "Pre-seeded template archive missing; falling back to live initialization.",
                "Thiếu tệp nén dữ liệu mẫu; chuyển sang khởi tạo trực tiếp.");
        }

        string actualHash;
        await using (var fs = File.OpenRead(archivePath))
        {
            byte[] digest = await SHA256.HashDataAsync(fs, cancellationToken).ConfigureAwait(false);
            actualHash = Convert.ToHexString(digest).ToLowerInvariant();
        }

        if (!string.Equals(actualHash, meta.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            return Fallback(
                "Pre-seeded template checksum mismatch; falling back to live initialization.",
                "Mã kiểm tra dữ liệu mẫu không khớp; chuyển sang khởi tạo trực tiếp.");
        }

        string stagingDir = pgDataDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + ".staging";
        if (Directory.Exists(stagingDir))
        {
            Directory.Delete(stagingDir, recursive: true);
        }

        Directory.CreateDirectory(stagingDir);
        try
        {
            await ExtractTarZstAsync(archivePath, stagingDir, meta.UncompressedBytes, cancellationToken).ConfigureAwait(false);
            string freshPassword = !string.IsNullOrEmpty(overridePassword) ? overridePassword : GenerateFreshPassword();
            string installId = Guid.NewGuid().ToString("N");
            if (rotatePasswordAsync is not null)
            {
                await rotatePasswordAsync(stagingDir, freshPassword, cancellationToken).ConfigureAwait(false);
            }

            await WriteHardenedConfigAsync(stagingDir, cancellationToken).ConfigureAwait(false);

            // Write the finish marker LAST inside staging so a power cut mid-setup falls back to clean initdb.
            await File.WriteAllTextAsync(
                Path.Combine(stagingDir, ReadyMarkerFileName),
                DateTimeOffset.UtcNow.ToString("O"),
                Utf8WithoutBom,
                cancellationToken).ConfigureAwait(false);

            string? parent = Path.GetDirectoryName(pgDataDir);
            if (!string.IsNullOrEmpty(parent))
            {
                Directory.CreateDirectory(parent);
            }

            if (Directory.Exists(pgDataDir))
            {
                Directory.Delete(pgDataDir, recursive: true);
            }

            Directory.Move(stagingDir, pgDataDir);
            return new PgDataUnpackResult(
                UsedTemplate: true,
                FallbackToLiveInit: false,
                "Pre-seeded database unpacked with fresh local credentials.",
                "Đã giải nén cơ sở dữ liệu mẫu với thông tin bảo mật mới.",
                freshPassword,
                installId);
        }
        catch (Exception ex)
        {
            try
            {
                if (Directory.Exists(stagingDir))
                {
                    Directory.Delete(stagingDir, recursive: true);
                }
            }
            catch
            {
                // Best-effort cleanup.
            }

            return Fallback(
                $"Pre-seeded unpack failed ({ex.Message}); falling back to live initialization.",
                $"Giải nén dữ liệu mẫu thất bại ({ex.Message}); chuyển sang khởi tạo trực tiếp.");
        }
    }

    /// <summary>
    /// Builds the SQL executed in <c>postgres --single</c> mode to disable template login and create the
    /// local <c>postgres</c> superuser with a freshly generated password.
    /// </summary>
    internal static string BuildRotateRoleSql(string newPassword)
    {
        var escapedPassword = newPassword.Replace("'", "''", StringComparison.Ordinal);
        return
            "ALTER ROLE hnmo_bootstrap WITH NOLOGIN;\n" +
            $"CREATE ROLE postgres WITH SUPERUSER CREATEDB CREATEROLE LOGIN PASSWORD '{escapedPassword}';\n";
    }

    /// <summary>
    /// Builds hardened <c>pg_hba.conf</c> content using <c>scram-sha-256</c> only (zero <c>trust</c> rules).
    /// Non-Windows platforms also include a <c>local</c> Unix socket rule.
    /// </summary>
    internal static string BuildPgHbaContent(bool isWindows)
    {
        var sb = new StringBuilder();
        sb.Append("# HNMO hardened loopback-only authentication\n");
        if (!isWindows)
        {
            sb.Append("local   all             all                                     scram-sha-256\n");
        }

        sb.Append("host    all             all             127.0.0.1/32            scram-sha-256\n");
        sb.Append("host    all             all             ::1/128                 scram-sha-256\n");
        return sb.ToString();
    }

    /// <summary>Returns an error message if <c>postgres --single</c> exited non-zero or emitted ERROR/FATAL.</summary>
    internal static string? DetectSingleUserFailure(int exitCode, string stderr)
    {
        if (exitCode != 0
            || stderr.Contains("ERROR:", StringComparison.Ordinal)
            || stderr.Contains("FATAL:", StringComparison.Ordinal))
        {
            return $"postgres --single failed (exit {exitCode}): {stderr.Trim()}";
        }

        return null;
    }

    /// <summary>
    /// Sets the bootstrap superuser password using PostgreSQL single-user mode (<c>postgres --single</c>),
    /// so no network port is opened and trust auth is never enabled. Never logs or prints the password.
    /// </summary>
    public static async Task RotateRolePasswordSingleUserAsync(
        string postgresExe,
        string pgDataDir,
        string newPassword,
        CancellationToken cancellationToken = default,
        TimeSpan? timeout = null)
    {
        var effectiveTimeout = timeout ?? DefaultSingleUserTimeout;
        var sql = BuildRotateRoleSql(newPassword);

        var psi = new System.Diagnostics.ProcessStartInfo
        {
            FileName = postgresExe,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add("--single");
        psi.ArgumentList.Add("-D");
        psi.ArgumentList.Add(DatabasePath.For(pgDataDir));
        psi.ArgumentList.Add("postgres");

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(effectiveTimeout);
        var ct = timeoutCts.Token;

        using var proc = System.Diagnostics.Process.Start(psi)
            ?? throw new InvalidOperationException("Could not start postgres --single to rotate template password.");
        try
        {
            await proc.StandardInput.WriteAsync(sql.AsMemory(), ct).ConfigureAwait(false);
            proc.StandardInput.Close();
            var stderrTask = proc.StandardError.ReadToEndAsync(ct);
            var stdoutTask = proc.StandardOutput.ReadToEndAsync(ct);
            await proc.WaitForExitAsync(ct).ConfigureAwait(false);
            _ = await stdoutTask.ConfigureAwait(false);
            var stderr = await stderrTask.ConfigureAwait(false);
            if (DetectSingleUserFailure(proc.ExitCode, stderr) is { } failure)
            {
                throw new InvalidOperationException(failure);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"postgres --single timed out after {effectiveTimeout.TotalSeconds:0.#}s.");
        }
        finally
        {
            if (!proc.HasExited)
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
            }
        }
    }

    private static PgDataUnpackResult Fallback(string en, string vi)
        => new(UsedTemplate: false, FallbackToLiveInit: true, en, vi);

    private static async Task ExtractTarZstAsync(
        string archivePath,
        string stagingDir,
        long maxUncompressedBytes,
        CancellationToken cancellationToken)
    {
        long totalWritten = 0;
        await using var fileStream = File.OpenRead(archivePath);
        await using var zstdStream = new DecompressionStream(fileStream);
        await using var tarReader = new TarReader(zstdStream);

        while (await tarReader.GetNextEntryAsync(copyData: false, cancellationToken).ConfigureAwait(false) is { } entry)
        {
            if (entry.EntryType is TarEntryType.SymbolicLink or TarEntryType.HardLink)
            {
                throw new InvalidDataException($"Disallowed link entry in template archive: {entry.Name}");
            }

            if (!IsSafeArchiveEntryPath(entry.Name, stagingDir, out string destination))
            {
                throw new InvalidDataException($"Unsafe path in template archive: {entry.Name}");
            }

            if (entry.EntryType == TarEntryType.Directory)
            {
                Directory.CreateDirectory(destination);
                continue;
            }

            if (entry.EntryType != TarEntryType.RegularFile)
            {
                continue;
            }

            totalWritten += entry.Length;
            if (maxUncompressedBytes > 0 && totalWritten > maxUncompressedBytes)
            {
                throw new InvalidDataException("Template archive exceeded declared uncompressedBytes limit.");
            }

            string? dir = Path.GetDirectoryName(destination);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            await entry.ExtractToFileAsync(destination, overwrite: true, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task WriteHardenedConfigAsync(
        string stagingDir,
        CancellationToken cancellationToken)
    {
        // Enforce loopback-only scram-sha-256 authentication (zero trust rules).
        string pgHba = BuildPgHbaContent(OperatingSystem.IsWindows());
        await File.WriteAllTextAsync(Path.Combine(stagingDir, "pg_hba.conf"), pgHba, Utf8WithoutBom, cancellationToken).ConfigureAwait(false);
    }
}
