// <copyright file="CrossHostVenueBootstrapValidator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

/// <summary>Venue bootstrap configuration for <c>--venue</c> mode (<c>HVR-110-VENUE-MODE-BOOTSTRAP</c>).</summary>
public sealed record CrossHostVenueBootstrapConfig(
    CrossHostVenueGateConfig Gate,
    string? HubEd25519PublicKey,
    bool IsIsolatedArenaDb,
    string RulesMode,
    int? CappedOpenMaxTotalStats);

/// <summary>Result of validating <c>--venue</c> startup configuration.</summary>
public sealed record VenueBootstrapValidationResult(
    bool CanStartVenue,
    string EffectiveRulesMode,
    int EffectiveMaxTotalStats,
    IReadOnlyList<string> ErrorsEn,
    IReadOnlyList<string> ErrorsVi);

/// <summary>
/// Lightweight Cross-Host Venue (<c>--venue</c>) bootstrap validator (<c>HVR-110-VENUE-MODE-BOOTSTRAP</c>):
/// enforces <c>enabled: false</c> DEFAULT OFF, loads Hub Ed25519 Public Key ONLY (explicitly rejecting private keys),
/// verifies isolated Arena DB flag, and validates <c>equalized</c> stat normalization &amp; <c>capped_open</c> stat cap clamping.
/// </summary>
public static partial class CrossHostVenueBootstrapValidator
{
    /// <summary>Default normalized total stats for <c>equalized</c> Arena mode.</summary>
    public const int EqualizedNormalizedTotalStats = 2000;

    /// <summary>Minimum allowed <c>capped_open</c> total stat cap.</summary>
    public const int MinCappedOpenTotalStats = 400;

    /// <summary>Maximum allowed <c>capped_open</c> total stat cap.</summary>
    public const int MaxCappedOpenTotalStats = 327675;

    [GeneratedRegex(@"^[A-Za-z0-9+/=_-]{43,44}$", RegexOptions.Compiled)]
    private static partial Regex Ed25519PublicKeyBase64Regex();

    /// <summary>Validates <c>--venue</c> bootstrap config fail-closed.</summary>
    /// <param name="config">Venue bootstrap config.</param>
    /// <returns>Deterministic <see cref="VenueBootstrapValidationResult"/>.</returns>
    public static VenueBootstrapValidationResult Validate(CrossHostVenueBootstrapConfig? config)
    {
        var errorsEn = new List<string>();
        var errorsVi = new List<string>();

        if (config is null || config.Gate is null || !config.Gate.IsExportAllowed)
        {
            errorsEn.Add("Cross-Host Venue (--venue) is disabled (fail-closed DEFAULT OFF across 4 layers).");
            errorsVi.Add("Chế độ Đấu trường Liên Máy chủ (--venue) đang tắt (mặc định TẮT an toàn 4 lớp).");
            return new VenueBootstrapValidationResult(false, "equalized", EqualizedNormalizedTotalStats, errorsEn, errorsVi);
        }

        string key = (config.HubEd25519PublicKey ?? string.Empty).Trim();
        if (ContainsPrivateKeyMaterial(key))
        {
            errorsEn.Add("Refused private key material in HubEd25519PublicKey; Venue MUST load Hub Ed25519 PUBLIC key ONLY.");
            errorsVi.Add("Từ chối khóa bí mật (private key) trong HubEd25519PublicKey; Venue CHỈ được nạp PUBLIC key Ed25519 của Hub.");
        }
        else if (!IsValidEd25519PublicKey(key))
        {
            errorsEn.Add("Missing or invalid Hub Ed25519 public key.");
            errorsVi.Add("Thiếu hoặc sai định dạng Hub Ed25519 public key.");
        }

        if (!config.IsIsolatedArenaDb)
        {
            errorsEn.Add("Venue requires an isolated Arena database (IsIsolatedArenaDb=true) to guarantee zero origin DB write-back.");
            errorsVi.Add("Venue bắt buộc dùng cơ sở dữ liệu Arena cô lập (IsIsolatedArenaDb=true) để bảo đảm không ghi ngược DB gốc.");
        }

        string mode = (config.RulesMode ?? string.Empty).Trim().ToLowerInvariant();
        int effectiveStats = EqualizedNormalizedTotalStats;
        if (mode == "equalized")
        {
            effectiveStats = EqualizedNormalizedTotalStats;
        }
        else if (mode == "capped_open")
        {
            if (config.CappedOpenMaxTotalStats is null || config.CappedOpenMaxTotalStats <= 0)
            {
                errorsEn.Add("capped_open mode requires a positive Hub-signed CappedOpenMaxTotalStats ceiling.");
                errorsVi.Add("Chế độ capped_open yêu cầu giới hạn tổng chỉ số CappedOpenMaxTotalStats hợp lệ từ Hub.");
            }
            else
            {
                effectiveStats = Math.Clamp(config.CappedOpenMaxTotalStats.Value, MinCappedOpenTotalStats, MaxCappedOpenTotalStats);
            }
        }
        else
        {
            errorsEn.Add($"Unsupported Venue rulesMode '{config.RulesMode}'.");
            errorsVi.Add($"Chế độ luật Venue '{config.RulesMode}' không được hỗ trợ.");
            mode = "equalized";
        }

        return new VenueBootstrapValidationResult(errorsEn.Count == 0, mode, effectiveStats, errorsEn, errorsVi);
    }

    /// <summary>Clamps or normalizes a character's total stats for the validated Venue mode.</summary>
    /// <param name="rawTotalStats">Character's origin total stats.</param>
    /// <param name="rulesMode"><c>equalized</c> or <c>capped_open</c>.</param>
    /// <param name="cappedOpenMaxTotalStats">Hub-signed ceiling for <c>capped_open</c>.</param>
    /// <returns>Effective Venue total stats.</returns>
    public static int NormalizeStatsForVenue(int rawTotalStats, string rulesMode, int? cappedOpenMaxTotalStats = null)
    {
        if (string.Equals(rulesMode, "capped_open", StringComparison.OrdinalIgnoreCase))
        {
            int cap = Math.Clamp(cappedOpenMaxTotalStats ?? EqualizedNormalizedTotalStats, MinCappedOpenTotalStats, MaxCappedOpenTotalStats);
            return Math.Clamp(Math.Max(0, rawTotalStats), 0, cap);
        }

        return EqualizedNormalizedTotalStats;
    }

    private static bool ContainsPrivateKeyMaterial(string key) =>
        key.Contains("PRIVATE KEY", StringComparison.OrdinalIgnoreCase) ||
        key.Contains("\"d\"", StringComparison.OrdinalIgnoreCase) ||
        key.StartsWith("ed25519-priv:", StringComparison.OrdinalIgnoreCase) ||
        key.Length >= 86 && key.Length <= 128 && !key.Contains("PUBLIC KEY", StringComparison.OrdinalIgnoreCase);

    private static bool IsValidEd25519PublicKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return false;
        }

        if (key.Contains("BEGIN PUBLIC KEY", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return Ed25519PublicKeyBase64Regex().IsMatch(key);
    }
}
