// <copyright file="LauncherStartupGate.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Security.Core;

/// <summary>
/// Enforces pre-release 1-folder canary lease binding and copyright metadata integrity verification
/// for Desktop Launcher builds (<c>ClientLauncher.Core</c>, Windows &amp; macOS).
/// </summary>
public static class LauncherStartupGate
{
    /// <summary>Default filename for the Ed25519-signed canary lease inside the launcher folder.</summary>
    public const string CanaryLeaseFileName = "canary-lease.json";

    /// <summary>Default filename for monotonic clock high-water persistence inside user data.</summary>
    public const string ClockHighWaterFileName = "canary-clock-hw.json";

    /// <summary>
    /// Evaluates <see cref="PreReleaseStartupGate"/> for the Desktop Launcher folder using
    /// Hub's <c>SignedCanaryLeaseEnvelope</c> (<c>HNMO-CANARY-LEASE-V1\n</c>).
    /// </summary>
    /// <param name="launcherDirectory">Directory containing the launcher binary and optional <c>canary-lease.json</c>.</param>
    /// <param name="userDataDirectory">Per-user writable directory for <c>canary-clock-hw.json</c>.</param>
    /// <param name="version">Launcher version string (defaults to assembly informational version).</param>
    /// <param name="publicKeysPem">Trusted Ed25519 public key PEMs or raw keys (defaults to the keys of the hub's documents).</param>
    /// <param name="machineIdOverride">Optional machine identifier override for tests (defaults to the id of this computer, which the hub signs).</param>
    /// <param name="utcNow">Optional UTC clock override for tests.</param>
    /// <returns>Gate decision (<see cref="PreReleaseGateResult"/>).</returns>
    public static PreReleaseGateResult EvaluateLauncherFolder(
        string launcherDirectory,
        string userDataDirectory,
        string? version = null,
        IReadOnlyList<byte[]>? publicKeysPem = null,
        string? machineIdOverride = null,
        DateTimeOffset? utcNow = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(launcherDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(userDataDirectory);

        var resolvedVersion = string.IsNullOrWhiteSpace(version)
            ? ServerCatalog.GetAssemblyVersion(typeof(LauncherStartupGate).Assembly)
            : version.Trim();

        var leasePath = Path.Combine(launcherDirectory, CanaryLeaseFileName);
        var leaseBytes = File.Exists(leasePath) ? File.ReadAllBytes(leasePath) : Array.Empty<byte>();
        var highWaterPath = Path.Combine(userDataDirectory, ClockHighWaterFileName);
        var machineId = string.IsNullOrWhiteSpace(machineIdOverride)
            ? HostMachineIdentity.MachineId
            : machineIdOverride.Trim();

        return PreReleaseStartupGate.Evaluate(
            resolvedVersion,
            leaseBytes,
            highWaterPath,
            machineId,
            publicKeysPem ?? SecurityKeys.Documents,
            utcNow ?? DateTimeOffset.UtcNow);
    }

    /// <summary>
    /// Evaluates <see cref="PreReleaseStartupGate"/> using default launcher and user-data directories.
    /// </summary>
    /// <param name="launcherDirectory">Optional launcher directory override (defaults to <see cref="AppContext.BaseDirectory"/>).</param>
    /// <param name="userDataDirectory">Optional user-data directory override (defaults to <see cref="ServerCatalog.GetUserDataDirectory"/>).</param>
    /// <returns>Gate decision (<see cref="PreReleaseGateResult"/>).</returns>
    public static PreReleaseGateResult EvaluateDefaultLauncherFolder(
        string? launcherDirectory = null,
        string? userDataDirectory = null)
    {
        var appDir = string.IsNullOrWhiteSpace(launcherDirectory) ? AppContext.BaseDirectory : launcherDirectory;
        var dataDir = string.IsNullOrWhiteSpace(userDataDirectory)
            ? (Path.GetDirectoryName(ServerCatalog.GetCatalogFilePath())
               ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HNMO"))
            : userDataDirectory;
        Directory.CreateDirectory(dataDir);
        return EvaluateLauncherFolder(appDir, dataDir);
    }

    /// <summary>
    /// Extracts the canonical copyright banner and computes <c>copyrightBannerSha256</c> and
    /// <c>releaseMetadataSha256</c> for manifest binding and tamper detection.
    /// </summary>
    /// <param name="assembly">Target assembly (defaults to <see cref="LauncherStartupGate"/>'s assembly).</param>
    /// <returns>Tuple of banner text and lowercase hex SHA-256 digests.</returns>
    public static (string CopyrightBanner, string CopyrightBannerSha256, string ReleaseMetadataSha256) ComputeCopyrightMetadataDigests(
        Assembly? assembly = null)
    {
        var target = assembly ?? typeof(LauncherStartupGate).Assembly;
        var copyright = target.GetCustomAttribute<AssemblyCopyrightAttribute>()?.Copyright?.Trim() ?? string.Empty;
        var company = target.GetCustomAttribute<AssemblyCompanyAttribute>()?.Company?.Trim() ?? string.Empty;
        var product = target.GetCustomAttribute<AssemblyProductAttribute>()?.Product?.Trim() ?? string.Empty;
        var rights = target.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => string.Equals(a.Key, "HNMO-Rights", StringComparison.OrdinalIgnoreCase))
            ?.Value?.Trim() ?? string.Empty;

        var bannerSha256 = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(copyright)));
        var metadataComposite = $"{product}\n{company}\n{copyright}\n{rights}";
        var metadataSha256 = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(metadataComposite)));
        return (copyright, bannerSha256, metadataSha256);
    }

    /// <summary>
    /// Verifies that the assembly copyright banner is non-empty, contains zero GitHub URLs,
    /// and matches the manifest-bound <paramref name="expectedBannerSha256"/> and
    /// <paramref name="expectedMetadataSha256"/> digests. Fails closed on tamper.
    /// </summary>
    /// <param name="assembly">Target assembly to inspect.</param>
    /// <param name="expectedBannerSha256">Expected lowercase hex SHA-256 of <c>LegalCopyright</c>.</param>
    /// <param name="expectedMetadataSha256">Expected lowercase hex SHA-256 of composite release metadata.</param>
    /// <param name="reporter">Optional incident reporter to emit a redacted <c>security_anomaly</c> on tamper.</param>
    /// <returns>Integrity check result with EN/VI failure message if tampered.</returns>
    public static (bool Ok, string Message) VerifyCopyrightMetadataSeal(
        Assembly? assembly,
        string? expectedBannerSha256,
        string? expectedMetadataSha256,
        AutoIncidentReporter? reporter = null)
    {
        var (banner, actualBannerSha, actualMetadataSha) = ComputeCopyrightMetadataDigests(assembly);
        var forbiddenHost = string.Concat("git", "hub.com");
        var hasForbiddenLink = banner.Contains(forbiddenHost, StringComparison.OrdinalIgnoreCase);

        if (string.IsNullOrWhiteSpace(banner) || hasForbiddenLink)
        {
            reporter?.TryEnqueue(
                IncidentCategory.SecurityAnomaly,
                "P0",
                "desktop-launcher",
                "COPYRIGHT_BANNER_MISSING_OR_INVALID",
                "Launcher copyright metadata is missing or invalid.");
            return (false, "Integrity check failed: launcher metadata is missing or invalid. / Kiểm tra toàn vẹn thất bại: thiếu hoặc sai thông tin bản quyền launcher.");
        }

        if ((!string.IsNullOrWhiteSpace(expectedBannerSha256) &&
             !string.Equals(actualBannerSha, expectedBannerSha256.Trim(), StringComparison.OrdinalIgnoreCase)) ||
            (!string.IsNullOrWhiteSpace(expectedMetadataSha256) &&
             !string.Equals(actualMetadataSha, expectedMetadataSha256.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            reporter?.TryEnqueue(
                IncidentCategory.SecurityAnomaly,
                "P0",
                "desktop-launcher",
                "COPYRIGHT_METADATA_TAMPER",
                "Launcher copyright or release metadata digest mismatch detected.");
            return (false, "Integrity check failed: launcher files were modified. / Kiểm tra toàn vẹn thất bại: tệp launcher đã bị chỉnh sửa.");
        }

        return (true, string.Empty);
    }
}
