// <copyright file="CustomModuleHostLoader.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CustomModules;

using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using HNMO.GameLogic.PlugIns.Engagement;
using HNMO.GameLogic.Seasons;
using Microsoft.Extensions.Logging;

/// <summary>
/// Optional host-composition loader for signed custom module bundles and live engagement PvM points wiring.
/// When environment paths are unset, performs zero disk I/O and keeps all five modules off by default.
/// </summary>
public static class CustomModuleHostLoader
{
    /// <summary>Environment variable specifying the signed custom module envelope JSON path.</summary>
    public const string EnvelopePathVariable = "HNMO_CUSTOM_MODULES_ENVELOPE_PATH";

    /// <summary>Environment variable specifying the detached ECDSA P-256 SHA-256 signature path.</summary>
    public const string SignaturePathVariable = "HNMO_CUSTOM_MODULES_SIGNATURE_PATH";

    /// <summary>Environment variable specifying the PEM-encoded ECDSA P-256 public key path.</summary>
    public const string PublicKeyPathVariable = "HNMO_CUSTOM_MODULES_PUBLIC_KEY_PATH";

    /// <summary>Environment variable specifying the expected target host identifier.</summary>
    public const string HostIdVariable = "HNMO_CUSTOM_MODULES_HOST_ID";

    /// <summary>Environment variable specifying an optional expected canonical season key (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>).</summary>
    public const string SeasonKeyVariable = "HNMO_CUSTOM_MODULES_SEASON_KEY";

    /// <summary>Environment variable specifying an optional eligible tier name.</summary>
    public const string TierVariable = "HNMO_CUSTOM_MODULES_TIER";

    /// <summary>Environment variable specifying an optional comma-separated list of Classic allowlisted monster numbers.</summary>
    public const string ClassicMonstersVariable = "HNMO_CUSTOM_MODULES_CLASSIC_MONSTERS";

    /// <summary>Creates a live PvM points provider reading the player's season points from <see cref="EngagementPlugIn"/> (or <c>0</c> when disabled or absent).</summary>
    /// <param name="context">The game context.</param>
    /// <returns>The points provider delegate.</returns>
    public static Func<Player, long> CreateEngagementPointsProvider(IGameContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return player => EngagementPlugIn.Find(context)?.GetPlayerSeasonPoints(player) ?? 0;
    }

    /// <summary>
    /// Wires <see cref="EngagementPlugIn"/> live PvM points onto <paramref name="context"/> and, when optional environment variables are set,
    /// loads and verifies the signed custom module bundle from disk. Performs zero disk I/O when all three path variables are unset.
    /// </summary>
    /// <param name="context">The game context.</param>
    /// <param name="logger">Optional logger for bilingual EN/VI failure warnings (never logs secrets or key material).</param>
    /// <param name="getVariable">Optional environment variable lookup override for tests.</param>
    /// <returns>The validation result, or <c>null</c> when no bundle paths are configured.</returns>
    public static CustomModuleValidationResult? TryLoadFromEnvironment(
        GameContext context,
        ILogger? logger = null,
        Func<string, string?>? getVariable = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        var readVar = getVariable ?? Environment.GetEnvironmentVariable;
        context.CustomModules.PvmPointsProvider = CreateEngagementPointsProvider(context);

        var envelopePath = readVar(EnvelopePathVariable);
        var signaturePath = readVar(SignaturePathVariable);
        var publicKeyPath = readVar(PublicKeyPathVariable);

        if (string.IsNullOrWhiteSpace(envelopePath)
            && string.IsNullOrWhiteSpace(signaturePath)
            && string.IsNullOrWhiteSpace(publicKeyPath))
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(envelopePath)
            || string.IsNullOrWhiteSpace(signaturePath)
            || string.IsNullOrWhiteSpace(publicKeyPath))
        {
            return FailAndLog(
                context,
                "incompleteConfig",
                "Custom module bundle requires envelope, signature, and public key paths together.",
                "Gói mô-đun tùy chỉnh yêu cầu đầy đủ đường dẫn gói, chữ ký và khóa công khai.",
                logger);
        }

        var expectedSeasonKey = SeasonRegistry.ToFeatureSeasonKey(context.Realm);
        var configuredSeasonKey = readVar(SeasonKeyVariable);
        if (!string.IsNullOrWhiteSpace(configuredSeasonKey)
            && !string.Equals(configuredSeasonKey.Trim(), expectedSeasonKey, StringComparison.OrdinalIgnoreCase))
        {
            return FailAndLog(
                context,
                "seasonEnvMismatch",
                "Configured custom module season key does not match this realm.",
                "Khóa phiên bản mô-đun tùy chỉnh không khớp với máy chủ này.",
                logger);
        }

        var expectedHostId = readVar(HostIdVariable)?.Trim() ?? string.Empty;
        var config = new CustomModuleBundleConfig();
        var tier = readVar(TierVariable);
        if (!string.IsNullOrWhiteSpace(tier))
        {
            config.EligibleTiers = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { tier.Trim() };
        }

        var classicMonsters = ParseMonsterList(readVar(ClassicMonstersVariable));
        if (classicMonsters is not null)
        {
            config.ClassicAllowedMonsters = classicMonsters;
        }

        return TryLoadFromFiles(context, envelopePath, signaturePath, publicKeyPath, expectedHostId, config, classicMonsters, logger);
    }

    /// <summary>
    /// Verifies a signed custom module envelope against a PEM-encoded ECDSA P-256 public key on disk.
    /// On any failure, logs a bilingual EN/VI warning, preserves the all-off default snapshot, and never throws.
    /// </summary>
    /// <param name="context">The game context.</param>
    /// <param name="envelopePath">Path to the signed envelope JSON file.</param>
    /// <param name="signaturePath">Path to the detached signature file.</param>
    /// <param name="publicKeyPath">Path to the PEM-encoded ECDSA P-256 public key file.</param>
    /// <param name="expectedHostId">Expected host identifier bound in the envelope.</param>
    /// <param name="config">Optional local host configuration (defaults to all five switches off).</param>
    /// <param name="classicAllowedMonsters">Optional Classic-mode allowlisted monster numbers.</param>
    /// <param name="logger">Optional logger for bilingual EN/VI warnings (never logs secrets or key material).</param>
    /// <returns>The validation result.</returns>
    public static CustomModuleValidationResult TryLoadFromFiles(
        GameContext context,
        string envelopePath,
        string signaturePath,
        string publicKeyPath,
        string expectedHostId,
        CustomModuleBundleConfig? config = null,
        IReadOnlySet<short>? classicAllowedMonsters = null,
        ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.CustomModules.PvmPointsProvider = CreateEngagementPointsProvider(context);

        if (string.IsNullOrWhiteSpace(publicKeyPath) || !File.Exists(publicKeyPath))
        {
            return FailAndLog(
                context,
                "publicKeyMissing",
                "ECDSA public key file for custom module verification is missing.",
                "Thiếu tệp khóa công khai ECDSA để xác minh mô-đun tùy chỉnh.",
                logger);
        }

        try
        {
            var pem = File.ReadAllText(publicKeyPath);
            if (pem.Contains("PRIVATE KEY", StringComparison.OrdinalIgnoreCase))
            {
                return FailAndLog(
                    context,
                    "publicKeyInvalid",
                    "Custom module verification requires a public key PEM, not a private key.",
                    "Xác minh mô-đun tùy chỉnh yêu cầu khóa công khai PEM, không được dùng khóa riêng.",
                    logger);
            }

            byte[] spkiBytes;
            using (var ecdsa = ECDsa.Create())
            {
                ecdsa.ImportFromPem(pem);
                spkiBytes = ecdsa.ExportSubjectPublicKeyInfo();
            }

            // Capture immutable SubjectPublicKeyInfo bytes so subsequent hot-reloads are thread-safe
            // and never invoke a disposed ECDsa instance.
            bool VerifyWithFreshKey(ReadOnlySpan<byte> payload, ReadOnlySpan<byte> signature)
            {
                using var verifyKey = ECDsa.Create();
                verifyKey.ImportSubjectPublicKeyInfo(spkiBytes, out _);
                return CustomModuleBundleManager.CreateEcdsaVerifier(verifyKey)(payload, signature);
            }

            var manager = new CustomModuleBundleManager(
                context.Realm,
                expectedHostId,
                config ?? new CustomModuleBundleConfig(),
                VerifyWithFreshKey,
                context.Clock)
            {
                PvmPointsProvider = CreateEngagementPointsProvider(context),
            };

            var result = manager.ReloadFromFiles(envelopePath, signaturePath, classicAllowedMonsters);
            if (!result.IsValid)
            {
                logger?.LogWarning(
                    "Custom module bundle rejected ({Code}): {ReasonEn} | {ReasonVi}",
                    result.ErrorCode,
                    result.ReasonEn,
                    result.ReasonVi);
                return result with { Snapshot = context.CustomModules.Current, PreservedPrevious = context.CustomModules.Current.IsLoaded };
            }

            context.CustomModules = manager;
            return result;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or ArgumentException)
        {
            return FailAndLog(
                context,
                "publicKeyInvalid",
                "Could not read or parse the ECDSA public key for custom module verification.",
                "Không thể đọc hoặc phân tích khóa công khai ECDSA cho mô-đun tùy chỉnh.",
                logger);
        }
    }

    private static HashSet<short>? ParseMonsterList(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var result = new HashSet<short>();
        foreach (var part in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (short.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) && number >= 0)
            {
                result.Add(number);
            }
        }

        return result.Count > 0 ? result : null;
    }

    private static CustomModuleValidationResult FailAndLog(
        GameContext context,
        string code,
        string reasonEn,
        string reasonVi,
        ILogger? logger)
    {
        logger?.LogWarning("Custom module bundle rejected ({Code}): {ReasonEn} | {ReasonVi}", code, reasonEn, reasonVi);
        var current = context.CustomModules.Current;
        return new CustomModuleValidationResult
        {
            IsValid = false,
            ErrorCode = code,
            ReasonEn = reasonEn,
            ReasonVi = reasonVi,
            Snapshot = current,
            PreservedPrevious = current.IsLoaded,
        };
    }
}
