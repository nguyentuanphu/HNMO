// <copyright file="S6S9QuirksConfig.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.SeasonRules;

using System;
using System.Text.Json.Serialization;

/// <summary>
/// Per-season (<c>s6</c> / <c>s9</c>) quirks and custom rules configuration persisted in per-season JSON
/// under <c>s6s9QuirksConfig</c> (all flags <c>DEFAULT OFF</c>, zero database migrations).
/// </summary>
public sealed class S6S9QuirksConfig
{
    /// <summary>Initializes a new instance of the <see cref="S6S9QuirksConfig"/> class with all toggles disabled.</summary>
    public S6S9QuirksConfig()
    {
    }

    /// <summary>Gets or sets the configuration schema version.</summary>
    [JsonPropertyName("schemaVersion")]
    public int SchemaVersion { get; set; } = 1;

    /// <summary>Gets or sets a value indicating whether DW Mana Shield and DK Swell Life remove their modern caps.</summary>
    [JsonPropertyName("legacyManaShieldAndSwellLifeUncapped")]
    public bool LegacyManaShieldAndSwellLifeUncapped { get; set; }

    /// <summary>Gets or sets a value indicating whether classic S6/S9 agility-breakpoint quirks apply for DW/DL/Elf/MG.</summary>
    [JsonPropertyName("legacyAgilityBreakpoints")]
    public bool LegacyAgilityBreakpoints { get; set; }

    /// <summary>Gets or sets a value indicating whether classic Reflect hit-recoil stunlock behavior is enabled (bounded interval).</summary>
    [JsonPropertyName("legacyReflectStunlock")]
    public bool LegacyReflectStunlock { get; set; }

    /// <summary>Gets or sets a value indicating whether PvP / Castle Siege cooldown on DW Teleport is removed.</summary>
    [JsonPropertyName("legacyDwTeleportNoCooldown")]
    public bool LegacyDwTeleportNoCooldown { get; set; }

    /// <summary>Gets or sets a value indicating whether classic S6 RF range and unreduced Summoner Sleep PvP rules apply.</summary>
    [JsonPropertyName("legacyRfAndSummonerPvpRules")]
    public bool LegacyRfAndSummonerPvpRules { get; set; }

    /// <summary>Gets or sets a value indicating whether Ancient items may roll/hold Excellent options simultaneously.</summary>
    [JsonPropertyName("allowAncientPlusExcellent")]
    public bool AllowAncientPlusExcellent { get; set; }

    /// <summary>Gets or sets a value indicating whether Socket items may roll/hold Excellent options simultaneously (max 5 sockets).</summary>
    [JsonPropertyName("allowExcellentPlusSocket")]
    public bool AllowExcellentPlusSocket { get; set; }

    /// <summary>Gets or sets a value indicating whether Jewel of Harmony crafting/options are allowed on Ancient items.</summary>
    [JsonPropertyName("allowHarmonyOnAncient")]
    public bool AllowHarmonyOnAncient { get; set; }

    /// <summary>Gets or sets a value indicating whether the S9 5-trade limit on Pentagrams is removed (<c>s9</c> only; default <see langword="true"/>).</summary>
    [JsonPropertyName("pentagramUnlimitedTrades")]
    public bool PentagramUnlimitedTrades { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether the host explicitly configured the Pentagram trade limit toggle.
    /// Older saved configs without this flag keep unlimited trades by default even if <see cref="PentagramUnlimitedTrades"/> was <see langword="false"/>.
    /// </summary>
    [JsonPropertyName("pentagramTradeLimitConfigured")]
    public bool PentagramTradeLimitConfigured { get; set; }

    /// <summary>Gets or sets a value indicating whether PK Red (Murderer) players can drop non-bound items on death.</summary>
    [JsonPropertyName("pkRedDropItemsOnDeath")]
    public bool PkRedDropItemsOnDeath { get; set; }

    /// <summary>Gets or sets the configured PK Red death-drop percentage (clamped 0..100).</summary>
    [JsonPropertyName("pkRedDropChancePercent")]
    public int PkRedDropChancePercent { get; set; }

    /// <summary>Creates a fresh default-OFF <see cref="S6S9QuirksConfig"/> instance.</summary>
    /// <returns>A new <see cref="S6S9QuirksConfig"/> with all toggles set to <see langword="false"/>.</returns>
    public static S6S9QuirksConfig CreateDefault() => new();

    /// <summary>Creates a shallow copy of this configuration with clamped numeric bounds.</summary>
    /// <returns>A cloned <see cref="S6S9QuirksConfig"/>.</returns>
    public S6S9QuirksConfig Clone() => new()
    {
        SchemaVersion = this.SchemaVersion,
        LegacyManaShieldAndSwellLifeUncapped = this.LegacyManaShieldAndSwellLifeUncapped,
        LegacyAgilityBreakpoints = this.LegacyAgilityBreakpoints,
        LegacyReflectStunlock = this.LegacyReflectStunlock,
        LegacyDwTeleportNoCooldown = this.LegacyDwTeleportNoCooldown,
        LegacyRfAndSummonerPvpRules = this.LegacyRfAndSummonerPvpRules,
        AllowAncientPlusExcellent = this.AllowAncientPlusExcellent,
        AllowExcellentPlusSocket = this.AllowExcellentPlusSocket,
        AllowHarmonyOnAncient = this.AllowHarmonyOnAncient,
        PentagramUnlimitedTrades = this.PentagramUnlimitedTrades,
        PentagramTradeLimitConfigured = this.PentagramTradeLimitConfigured,
        PkRedDropItemsOnDeath = this.PkRedDropItemsOnDeath,
        PkRedDropChancePercent = Math.Clamp(this.PkRedDropChancePercent, 0, 100),
    };
}

/// <summary>
/// Container document for deserializing <c>s6s9QuirksConfig</c> from per-season JSON settings.
/// </summary>
public sealed class S6S9QuirksSettingsDocument
{
    /// <summary>Initializes a new instance of the <see cref="S6S9QuirksSettingsDocument"/> class.</summary>
    public S6S9QuirksSettingsDocument()
    {
    }

    /// <summary>Gets or sets the S6/S9 quirks configuration section.</summary>
    [JsonPropertyName("s6s9QuirksConfig")]
    public S6S9QuirksConfig S6S9QuirksConfig { get; set; } = new();
}
