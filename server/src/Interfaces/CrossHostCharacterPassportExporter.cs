// <copyright file="CrossHostCharacterPassportExporter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

/// <summary>
/// 4-layer fail-closed Cross-Host Giao Luu Arena venue gate (<c>cross-host-venue-policy.v1.json</c>).
/// Mandatory DEFAULT OFF (<c>enabled: false</c>) across all 4 layers.
/// </summary>
public sealed record CrossHostVenueGateConfig(
    bool Enabled,
    string HubMasterGateState,
    bool HostOptInEnabled,
    bool AdminPanelEnabled,
    bool ClientMenuVisible)
{
    /// <summary>Returns the mandatory default-OFF 4-layer gate configuration.</summary>
    /// <returns>Fail-closed <see cref="CrossHostVenueGateConfig"/>.</returns>
    public static CrossHostVenueGateConfig CreateDefaultOff() =>
        new(false, "off", false, false, false);

    /// <summary>Returns <see langword="true"/> only when all 4 layers are enabled and Hub gate is <c>pilot</c> or <c>on</c>.</summary>
    public bool IsExportAllowed =>
        this.Enabled &&
        this.HostOptInEnabled &&
        this.AdminPanelEnabled &&
        this.ClientMenuVisible &&
        (string.Equals(this.HubMasterGateState, "pilot", StringComparison.Ordinal) ||
         string.Equals(this.HubMasterGateState, "on", StringComparison.Ordinal));
}

/// <summary>Read-only visual appearance snapshot for a Cross-Host Character Passport.</summary>
public sealed record PassportAppearanceSnapshot(
    int BodyModelId,
    int HairStyleId,
    int HairColorId,
    int SkinToneId,
    int? WingVisualGroup,
    int? WingVisualIndex,
    int? WingVisualLevel,
    int? MountVisualId,
    int? PetVisualId,
    IReadOnlyList<int> ArmorSetPreviewIds);

/// <summary>Read-only stats snapshot for a Cross-Host Character Passport.</summary>
public sealed record PassportStatsSnapshot(
    int Level,
    int MasterLevel,
    int Strength,
    int Agility,
    int Vitality,
    int Energy,
    int Command,
    int TotalAllocated,
    int MaxHp,
    int MaxMp,
    int MaxSd,
    int MaxAg);

/// <summary>Read-only equipped item descriptor (zero DB row IDs or item serials).</summary>
public sealed record PassportEquippedItemDescriptor(
    int Slot,
    int ItemGroup,
    int ItemIndex,
    int Level,
    bool Skill,
    bool Luck,
    int OptionLevel,
    int ExcellentOptionMask,
    int AncientSetId,
    IReadOnlyList<int> SocketOptionIds,
    int HarmonyOptionId,
    int HarmonyLevel,
    bool IsFunClone = false);

/// <summary>Input character snapshot for <see cref="CrossHostCharacterPassportExporter"/>.</summary>
public sealed record CrossHostPassportExportInput(
    string DisplayName,
    string HostTag,
    string ClassCode,
    int ClassEvolutionTier,
    string RealmKind,
    string RulesMode,
    string TargetVenueId,
    PassportAppearanceSnapshot Appearance,
    PassportStatsSnapshot Stats,
    IReadOnlyList<PassportEquippedItemDescriptor>? EquippedItems);

/// <summary>Result of exporting a Cross-Host Character Passport.</summary>
public sealed record CrossHostPassportExportResult(
    bool Exported,
    int PayloadByteCount,
    string? PassportJson,
    string ErrorEn,
    string ErrorVi);

/// <summary>
/// Host-side Cross-Host Character Passport exporter (<c>cross-host-passport.v1.json</c> &amp; <c>cross-host-venue-policy.v1.json</c>):
/// enforces mandatory DEFAULT OFF 4-layer gate, <c>read_only_one_way: true</c>, <c>writeBackToOriginDb: false</c>,
/// strict <c>&lt;= 5,120</c> byte UTF-8 JSON cap, and zero PII/balances/vault/bag/item-serial leakage.
/// </summary>
public static partial class CrossHostCharacterPassportExporter
{
    /// <summary>Strict maximum UTF-8 JSON payload size (5 KB).</summary>
    public const int MaxPayloadBytes = 5120;

    /// <summary>Dedicated Hub passport signing domain.</summary>
    public const string SigningDomain = "HNMO-CROSS-HOST-PASSPORT-V1\n";

    /// <summary>Anti-spam invariant: Host MUST have a verified/linked Google account to export Cross-Host Passports.</summary>
    public const bool RequireVerifiedGoogleLogin = true;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    [GeneratedRegex(@"^[A-Za-z0-9_-]{2,16}$", RegexOptions.Compiled)]
    private static partial Regex DisplayNameRegex();

    [GeneratedRegex(@"^[A-Z0-9][A-Z0-9-]{1,11}$", RegexOptions.Compiled)]
    private static partial Regex HostTagRegex();

    [GeneratedRegex(@"^[a-z0-9][a-z0-9_-]{2,47}$", RegexOptions.Compiled)]
    private static partial Regex TargetVenueRegex();

    /// <summary>Exports a read-only one-way character passport JSON if the 4-layer gate is open, Google login is verified, and all schema invariants pass.</summary>
    /// <param name="gate">4-layer venue gate (must be explicitly enabled).</param>
    /// <param name="input">Read-only character snapshot.</param>
    /// <param name="hostHasVerifiedGoogleLogin">Whether the exporting Host has a linked &amp; verified Google account (<see cref="RequireVerifiedGoogleLogin"/>).</param>
    /// <returns>Deterministic <see cref="CrossHostPassportExportResult"/>.</returns>
    public static CrossHostPassportExportResult Export(
        CrossHostVenueGateConfig? gate,
        CrossHostPassportExportInput input,
        bool hostHasVerifiedGoogleLogin = true)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (RequireVerifiedGoogleLogin && !hostHasVerifiedGoogleLogin)
        {
            return Fail(
                "Cross-Host Passport export requires a verified Google account linked on the Host (requireVerifiedGoogleLogin=true).",
                "Xuất Hộ chiếu Liên Máy chủ yêu cầu Host phải liên kết và xác minh tài khoản Google (requireVerifiedGoogleLogin=true).");
        }

        if (gate is null || !gate.IsExportAllowed)
        {
            return new CrossHostPassportExportResult(
                false,
                0,
                null,
                "Cross-Host Arena passport export is disabled (fail-closed default OFF).",
                "Xuất hộ chiếu Đấu trường Liên Máy chủ đang tắt (mặc định TẮT an toàn).");
        }

        string displayName = (input.DisplayName ?? string.Empty).Trim();
        string hostTag = (input.HostTag ?? string.Empty).Trim();
        string targetVenue = (input.TargetVenueId ?? string.Empty).Trim();
        string realmKind = (input.RealmKind ?? string.Empty).Trim().ToLowerInvariant();
        string classCode = (input.ClassCode ?? string.Empty).Trim().ToUpperInvariant();
        string rulesMode = (input.RulesMode ?? string.Empty).Trim().ToLowerInvariant();

        if (!DisplayNameRegex().IsMatch(displayName) || !HostTagRegex().IsMatch(hostTag) || !TargetVenueRegex().IsMatch(targetVenue))
        {
            return Fail("Invalid displayName, hostTag, or targetVenueId format.", "Định dạng displayName, hostTag hoặc targetVenueId không hợp lệ.");
        }

        if (realmKind is not ("s6" or "s9" or "arena" or "classic"))
        {
            return Fail($"Unsupported realmKind '{realmKind}'.", $"realmKind '{realmKind}' không được hỗ trợ.");
        }

        if (rulesMode is not ("equalized" or "capped_open"))
        {
            return Fail($"Unsupported rulesMode '{rulesMode}'.", $"rulesMode '{rulesMode}' không được hỗ trợ.");
        }

        string bracketPool = realmKind == "classic" ? "classic_only" : "modern_open";
        if (realmKind == "classic" && classCode is not ("DW" or "DK" or "ELF" or "MG"))
        {
            return Fail("Classic 0.97d passports only permit DW, DK, ELF, or MG.", "Hộ chiếu Classic 0.97d chỉ cho phép DW, DK, ELF hoặc MG.");
        }

        if (classCode is not ("DW" or "DK" or "ELF" or "MG" or "DL" or "SUM" or "RF"))
        {
            return Fail($"Unsupported classCode '{classCode}'.", $"classCode '{classCode}' không được hỗ trợ.");
        }

        var equipped = (input.EquippedItems ?? Array.Empty<PassportEquippedItemDescriptor>())
            .Where(e => !e.IsFunClone)
            .Where(i => i is not null)
            .Take(12)
            .ToArray();

        var doc = new PassportDocument(
            SchemaVersion: 1,
            MaxPayloadBytes: MaxPayloadBytes,
            PassportId: Guid.NewGuid().ToString("D"),
            Jti: Guid.NewGuid().ToString("D"),
            DisplayName: displayName,
            HostTag: hostTag,
            RenderedLabel: $"{displayName} [{hostTag}]",
            ClassCode: classCode,
            ClassEvolutionTier: Math.Clamp(input.ClassEvolutionTier, 0, 2),
            RealmKind: realmKind,
            BracketPool: bracketPool,
            RulesMode: rulesMode,
            TargetVenueId: targetVenue,
            Mode: "read_only_one_way",
            ReadOnlyOneWay: true,
            WriteBackToOriginDb: false,
            input.Appearance,
            input.Stats,
            equipped);

        string json = JsonSerializer.Serialize(doc, JsonOptions);
        int byteCount = Encoding.UTF8.GetByteCount(json);
        if (byteCount > MaxPayloadBytes)
        {
            return new CrossHostPassportExportResult(
                false,
                byteCount,
                null,
                $"Serialized passport ({byteCount} B) exceeds {MaxPayloadBytes} B limit.",
                $"Hộ chiếu ({byteCount} B) vượt quá giới hạn {MaxPayloadBytes} B.");
        }

        return new CrossHostPassportExportResult(true, byteCount, json, string.Empty, string.Empty);
    }

    private static CrossHostPassportExportResult Fail(string en, string vi) =>
        new(false, 0, null, en, vi);

    private sealed record PassportDocument(
        int SchemaVersion,
        int MaxPayloadBytes,
        string PassportId,
        string Jti,
        string DisplayName,
        string HostTag,
        string RenderedLabel,
        string ClassCode,
        int ClassEvolutionTier,
        string RealmKind,
        string BracketPool,
        string RulesMode,
        string TargetVenueId,
        string Mode,
        [property: JsonPropertyName("read_only_one_way")] bool ReadOnlyOneWay,
        bool WriteBackToOriginDb,
        PassportAppearanceSnapshot Appearance,
        PassportStatsSnapshot Stats,
        IReadOnlyList<PassportEquippedItemDescriptor> EquippedItems);
}
