// <copyright file="CustomVisualsSliceBuilder.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CustomModules;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

/// <summary>
/// Builds the client-safe, verified visual slice (titles, shader tints, weather, rank badges)
/// from <see cref="CustomModulesPackStore"/> for web and installed game clients.
/// Fails closed (empty disabled slice) whenever a pack is missing, off, expired, or invalid.
/// </summary>
public static partial class CustomVisualsSliceBuilder
{
    /// <summary>Maximum allowed Unicode code points per title string.</summary>
    public const int MaxTitleCodePoints = 24;

    /// <summary>Strict upper bound for serialized tint entries (&lt; 5 KB).</summary>
    public const int MaxTintsBytes = 5_120;

    /// <summary>Client-ready visual slice DTO shared with web (<c>customTitlesAndShaderTint.ts</c>) and native clients.</summary>
    public sealed record CustomVisualsSlice(
        [property: JsonPropertyName("enabled")] bool Enabled,
        [property: JsonPropertyName("realmKey")] string RealmKey,
        [property: JsonPropertyName("revision")] long Revision,
        [property: JsonPropertyName("expiresAtUtc")] DateTimeOffset? ExpiresAtUtc,
        [property: JsonPropertyName("zeroGameplayStatChange")] bool ZeroGameplayStatChange,
        [property: JsonPropertyName("pvpBonusZero")] bool PvpBonusZero,
        [property: JsonPropertyName("titles")] IReadOnlyList<VisualTitleEntry> Titles,
        [property: JsonPropertyName("tints")] IReadOnlyList<VisualTintEntry> Tints,
        [property: JsonPropertyName("weather")] IReadOnlyList<FestivalWeatherRuntime.ActiveWeatherMessage> Weather,
        [property: JsonPropertyName("rankBadges")] IReadOnlyList<VisualRankBadgeEntry> RankBadges);

    /// <summary>Sanitized EN/VI overhead title entry (zero gameplay stat change).</summary>
    public sealed record VisualTitleEntry(
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("sourceKind")] string SourceKind,
        [property: JsonPropertyName("titleEn")] string TitleEn,
        [property: JsonPropertyName("titleVi")] string TitleVi,
        [property: JsonPropertyName("colorHex")] string ColorHex,
        [property: JsonPropertyName("zeroGameplayStatChange")] bool ZeroGameplayStatChange);

    /// <summary>Sanitized item/wing shader tint entry (zero gameplay stat change).</summary>
    public sealed record VisualTintEntry(
        [property: JsonPropertyName("itemGroup")] int ItemGroup,
        [property: JsonPropertyName("itemNumber")] int ItemNumber,
        [property: JsonPropertyName("baseTintRgb")] string BaseTintRgb,
        [property: JsonPropertyName("emissiveRgb")] string EmissiveRgb,
        [property: JsonPropertyName("emissiveStrength")] double EmissiveStrength,
        [property: JsonPropertyName("statBonus")] int StatBonus);

    /// <summary>PvP-safe rank badge entry validated through <see cref="PvMRewardGuard"/>.</summary>
    public sealed record VisualRankBadgeEntry(
        [property: JsonPropertyName("tierIndex")] int TierIndex,
        [property: JsonPropertyName("pvmDamageBonusPercent")] double PvmDamageBonusPercent,
        [property: JsonPropertyName("pvmDefenseBonusPercent")] double PvmDefenseBonusPercent,
        [property: JsonPropertyName("pvmExpBonusPercent")] double PvmExpBonusPercent,
        [property: JsonPropertyName("pvpDamageBonusPercent")] double PvpDamageBonusPercent,
        [property: JsonPropertyName("pvpDefenseBonusPercent")] double PvpDefenseBonusPercent,
        [property: JsonPropertyName("pvpExpBonusPercent")] double PvpExpBonusPercent);

    /// <summary>
    /// Builds the verified visual slice for <paramref name="realmKey"/> at <paramref name="nowUtc"/>.
    /// </summary>
    /// <param name="realmKey">Target realm (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>).</param>
    /// <param name="nowUtc">Current UTC timestamp used to enforce expiry fail-closed.</param>
    /// <param name="packStore">Optional pack store; defaults to <see cref="CustomModulesPackStore.SharedDefault"/>.</param>
    /// <returns>The verified <see cref="CustomVisualsSlice"/>, or a disabled empty slice.</returns>
    public static CustomVisualsSlice BuildSlice(
        string realmKey,
        DateTimeOffset nowUtc,
        CustomModulesPackStore? packStore = null)
    {
        var normalizedRealm = NormalizeRealm(realmKey);
        if (normalizedRealm is null)
        {
            return Empty(realmKey ?? string.Empty);
        }

        var store = packStore ?? CustomModulesPackStore.SharedDefault;
        var pack = store.GetActivePack(normalizedRealm);
        if (pack is null)
        {
            return Empty(normalizedRealm);
        }

        // Fail closed on expired lease.
        if (pack.ExpiresAtUtc != default && nowUtc >= pack.ExpiresAtUtc)
        {
            return Empty(normalizedRealm);
        }

        var titles = store.IsModuleActive(normalizedRealm, "titles") || store.IsModuleActive(normalizedRealm, "custom:titles-and-crest-glow")
            ? BuildTitles(pack.TitlesConfig)
            : [];

        var tints = store.IsModuleActive(normalizedRealm, "tints") || store.IsModuleActive(normalizedRealm, "custom:shader-tint-reskin")
            ? BuildTints(pack.TintsConfig)
            : [];

        var weatherRuntime = new FestivalWeatherRuntime(store);
        var weather = store.IsModuleActive(normalizedRealm, "weather") || store.IsModuleActive(normalizedRealm, "custom:map-weather-festival")
            ? pack.WeatherConfig
                .Select(w => weatherRuntime.ResolveActiveWeather(normalizedRealm, w.MapId, nowUtc))
                .Where(m => m.Enabled)
                .ToList()
            : [];

        var ranksOn = store.IsModuleActive(normalizedRealm, "ranks")
            || store.IsModuleActive(normalizedRealm, "ranks_and_rings")
            || store.IsModuleActive(normalizedRealm, "custom:rank-badge-and-rings");
        var rankBadges = ranksOn ? BuildRankBadges(pack.RanksAndRingsConfig) : [];

        var anyActive = titles.Count > 0 || tints.Count > 0 || weather.Count > 0 || rankBadges.Count > 0;
        if (!anyActive)
        {
            return Empty(normalizedRealm);
        }

        return new CustomVisualsSlice(
            Enabled: true,
            RealmKey: normalizedRealm,
            Revision: pack.Revision,
            ExpiresAtUtc: pack.ExpiresAtUtc == default ? null : pack.ExpiresAtUtc,
            ZeroGameplayStatChange: true,
            PvpBonusZero: true,
            Titles: titles,
            Tints: tints,
            Weather: weather,
            RankBadges: rankBadges);
    }

    private static CustomVisualsSlice Empty(string realmKey)
        => new(false, realmKey, 0, null, true, true, [], [], [], []);

    private static string? NormalizeRealm(string? realmKey) => (realmKey ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "s6" => "s6",
        "s9" => "s9",
        "arena" => "arena",
        "classic" or "classic-0.97d" or "0.97d" => "classic",
        _ => null,
    };

    private static List<VisualTitleEntry> BuildTitles(List<SignedTitleDefinition>? source)
    {
        if (source is null || source.Count == 0)
        {
            return [];
        }

        var list = new List<VisualTitleEntry>(source.Count);
        foreach (var t in source)
        {
            var en = SanitizeTitle(t.TitleText?.En);
            var vi = SanitizeTitle(t.TitleText?.Vi);
            if (en.Length == 0 && vi.Length == 0)
            {
                continue;
            }

            list.Add(new VisualTitleEntry(
                Id: (t.Id ?? string.Empty).Trim(),
                SourceKind: (t.SourceKind ?? "admin_manual").Trim(),
                TitleEn: en.Length > 0 ? en : vi,
                TitleVi: vi.Length > 0 ? vi : en,
                ColorHex: SanitizeHex(t.ColorHex, "#F1C67E"),
                ZeroGameplayStatChange: true));
        }

        return list;
    }

    private static List<VisualTintEntry> BuildTints(SignedTintsSlice? slice)
    {
        if (slice?.Presets is null || slice.Presets.Count == 0)
        {
            return [];
        }

        var list = new List<VisualTintEntry>(Math.Min(slice.Presets.Count, 32));
        foreach (var p in slice.Presets.Take(32))
        {
            if (p.ItemGroup < 0 || p.ItemGroup > 15 || p.ItemNumber < 0)
            {
                continue;
            }

            list.Add(new VisualTintEntry(
                ItemGroup: p.ItemGroup,
                ItemNumber: p.ItemNumber,
                BaseTintRgb: SanitizeHex(p.BaseTintRgb, "#FFFFFF"),
                EmissiveRgb: SanitizeHex(p.EmissiveRgb, "#FFFFFF"),
                EmissiveStrength: Math.Clamp(double.IsFinite(p.EmissiveStrength) ? p.EmissiveStrength : 0.0, 0.0, 1.5),
                StatBonus: 0));
        }

        // Enforce strict < 5 KB cap fail-closed.
        var byteLen = Encoding.UTF8.GetByteCount(JsonSerializer.Serialize(list));
        return byteLen < MaxTintsBytes ? list : [];
    }

    private static List<VisualRankBadgeEntry> BuildRankBadges(SignedRanksAndRingsSlice? slice)
    {
        if (slice?.Ranks is null || slice.Ranks.Count == 0)
        {
            return [];
        }

        var list = new List<VisualRankBadgeEntry>(Math.Min(slice.Ranks.Count, 12));
        foreach (var r in slice.Ranks.Take(12))
        {
            // Enforce PvM caps and strictly ZERO PvP bonus through PvMRewardGuard.
            var pvm = PvMRewardGuard.EvaluateCombatBonus(moduleEnabled: true, r, ring: null, CombatRewardContext.PvM);
            var pvp = PvMRewardGuard.EvaluateCombatBonus(moduleEnabled: true, r, ring: null, CombatRewardContext.PvpPk);
            list.Add(new VisualRankBadgeEntry(
                TierIndex: Math.Clamp(r.TierIndex, 1, 12),
                PvmDamageBonusPercent: pvm.DamageBonusPercent,
                PvmDefenseBonusPercent: pvm.DefenseBonusPercent,
                PvmExpBonusPercent: pvm.ExpBonusPercent,
                PvpDamageBonusPercent: pvp.DamageBonusPercent,
                PvpDefenseBonusPercent: pvp.DefenseBonusPercent,
                PvpExpBonusPercent: pvp.ExpBonusPercent));
        }

        return list;
    }

    private static string SanitizeTitle(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var stripped = ControlAndBidiRegex().Replace(raw, string.Empty);
        stripped = HtmlTagRegex().Replace(stripped, string.Empty);
        stripped = stripped.Replace('\r', ' ').Replace('\n', ' ').Trim();

        var sb = new StringBuilder();
        var count = 0;
        foreach (var rune in stripped.EnumerateRunes())
        {
            if (count >= MaxTitleCodePoints)
            {
                break;
            }

            sb.Append(rune.ToString());
            count++;
        }

        return sb.ToString().Trim();
    }

    private static string SanitizeHex(string? raw, string fallback)
    {
        var trimmed = (raw ?? string.Empty).Trim();
        return HexColorRegex().IsMatch(trimmed) ? trimmed.ToUpperInvariant() : fallback;
    }

    [GeneratedRegex(@"^#[0-9a-fA-F]{6}$")]
    private static partial Regex HexColorRegex();

    [GeneratedRegex(@"<[^>]*>")]
    private static partial Regex HtmlTagRegex();

    [GeneratedRegex(@"[\u0000-\u001F\u007F-\u009F\u061C\u200E\u200F\u202A-\u202E\u2066-\u2069]")]
    private static partial Regex ControlAndBidiRegex();
}
