// <copyright file="CustomModuleConfigs.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CustomModules;

using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

/// <summary>
/// Lightweight player title definitions and display bounds (Hub-gated, default OFF).
/// </summary>
public sealed class CustomTitlesConfig
{
    /// <summary>Initializes a new instance of the <see cref="CustomTitlesConfig"/> class.</summary>
    public CustomTitlesConfig()
    {
    }

    /// <summary>Gets or sets a value indicating whether the module is enabled.</summary>
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; }

    /// <summary>Gets or sets a value indicating whether the Hub policy enables this module.</summary>
    [JsonPropertyName("hubEnabled")]
    public bool HubEnabled { get; set; }

    /// <summary>Gets or sets a value indicating whether the Host policy enables this module.</summary>
    [JsonPropertyName("hostEnabled")]
    public bool HostEnabled { get; set; }

    /// <summary>Gets or sets the maximum character length of a rendered player title.</summary>
    [JsonPropertyName("maxTitleLength")]
    public int MaxTitleLength { get; set; } = 32;

    /// <summary>Gets or sets the maximum number of active titles equippable per character.</summary>
    [JsonPropertyName("maxActiveTitlesPerPlayer")]
    public int MaxActiveTitlesPerPlayer { get; set; } = 1;

    /// <summary>Gets or sets the configured title definitions.</summary>
    [JsonPropertyName("titles")]
    public List<CustomTitleEntry> Titles { get; set; } = new();

    /// <summary>Returns whether this module is effectively active (all Hub and Host gates enabled).</summary>
    /// <returns><c>true</c> if enabled by module, Hub, and Host; otherwise <c>false</c>.</returns>
    public bool IsEffectiveEnabled() => this.Enabled && this.HubEnabled && this.HostEnabled;
}

/// <summary>
/// Single player title definition entry.
/// </summary>
public sealed class CustomTitleEntry
{
    /// <summary>Initializes a new instance of the <see cref="CustomTitleEntry"/> class.</summary>
    public CustomTitleEntry()
    {
    }

    /// <summary>Gets or sets the unique title identifier.</summary>
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    /// <summary>Gets or sets the display text for the title.</summary>
    [JsonPropertyName("displayText")]
    public string DisplayText { get; set; } = string.Empty;

    /// <summary>Gets or sets the hex color code (for example <c>#FFD700</c>).</summary>
    [JsonPropertyName("colorHex")]
    public string ColorHex { get; set; } = "#FFFFFF";
}

/// <summary>
/// Lightweight shader tint and color-reskin payload strictly bounded below 5 KB (Hub-gated, default OFF).
/// </summary>
public sealed class ShaderTintReskinConfig
{
    /// <summary>Exclusive upper bound in UTF-8 bytes (&lt; 5 KB = 5120 bytes).</summary>
    public const int MaxPayloadBytes = 5120;

    /// <summary>Initializes a new instance of the <see cref="ShaderTintReskinConfig"/> class.</summary>
    public ShaderTintReskinConfig()
    {
    }

    /// <summary>Gets or sets a value indicating whether the module is enabled.</summary>
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; }

    /// <summary>Gets or sets a value indicating whether the Hub policy enables this module.</summary>
    [JsonPropertyName("hubEnabled")]
    public bool HubEnabled { get; set; }

    /// <summary>Gets or sets a value indicating whether the Host policy enables this module.</summary>
    [JsonPropertyName("hostEnabled")]
    public bool HostEnabled { get; set; }

    /// <summary>Gets or sets the compact shader tint payload string (strictly &lt; 5120 UTF-8 bytes).</summary>
    [JsonPropertyName("payload")]
    public string Payload { get; set; } = string.Empty;

    /// <summary>Gets or sets the named tint presets.</summary>
    [JsonPropertyName("tints")]
    public List<ShaderTintEntry> Tints { get; set; } = new();

    /// <summary>Returns whether this module is effectively active (all Hub and Host gates enabled).</summary>
    /// <returns><c>true</c> if enabled by module, Hub, and Host; otherwise <c>false</c>.</returns>
    public bool IsEffectiveEnabled() => this.Enabled && this.HubEnabled && this.HostEnabled;
}

/// <summary>
/// Lightweight shader tint entry for a target item or character material.
/// </summary>
public sealed class ShaderTintEntry
{
    /// <summary>Initializes a new instance of the <see cref="ShaderTintEntry"/> class.</summary>
    public ShaderTintEntry()
    {
    }

    /// <summary>Gets or sets the target key (for example <c>armor_set_01</c>).</summary>
    [JsonPropertyName("targetKey")]
    public string TargetKey { get; set; } = string.Empty;

    /// <summary>Gets or sets the RGB hex tint value.</summary>
    [JsonPropertyName("tintHex")]
    public string TintHex { get; set; } = "#FFFFFF";

    /// <summary>Gets or sets the tint blend intensity in <c>[0.0, 1.0]</c>.</summary>
    [JsonPropertyName("intensity")]
    public float Intensity { get; set; } = 0.5f;
}

/// <summary>
/// Lightweight custom monster invasion schedule and spawn bounds (Hub-gated, default OFF).
/// Respects Classic 0.97d map and level bounds when running on Classic.
/// </summary>
public sealed class CustomMonsterInvasionConfig
{
    /// <summary>Initializes a new instance of the <see cref="CustomMonsterInvasionConfig"/> class.</summary>
    public CustomMonsterInvasionConfig()
    {
    }

    /// <summary>Gets or sets a value indicating whether the module is enabled.</summary>
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; }

    /// <summary>Gets or sets a value indicating whether the Hub policy enables this module.</summary>
    [JsonPropertyName("hubEnabled")]
    public bool HubEnabled { get; set; }

    /// <summary>Gets or sets a value indicating whether the Host policy enables this module.</summary>
    [JsonPropertyName("hostEnabled")]
    public bool HostEnabled { get; set; }

    /// <summary>Gets or sets the maximum concurrent custom invasion monsters per map.</summary>
    [JsonPropertyName("maxConcurrentSpawns")]
    public int MaxConcurrentSpawns { get; set; } = 10;

    /// <summary>Gets or sets the invasion respawn interval in seconds.</summary>
    [JsonPropertyName("respawnIntervalSeconds")]
    public int RespawnIntervalSeconds { get; set; } = 1800;

    /// <summary>Gets or sets the minimum character level required to participate.</summary>
    [JsonPropertyName("minPlayerLevel")]
    public short MinPlayerLevel { get; set; } = 1;

    /// <summary>Gets or sets the maximum character level (clamped to 350 on Classic 0.97d).</summary>
    [JsonPropertyName("maxPlayerLevel")]
    public short MaxPlayerLevel { get; set; } = 400;

    /// <summary>Gets or sets the allowed map numbers (filtered to 0..16 on Classic 0.97d).</summary>
    [JsonPropertyName("allowedMapNumbers")]
    public List<short> AllowedMapNumbers { get; set; } = new() { 0, 2, 3 };

    /// <summary>Returns whether this module is effectively active (all Hub and Host gates enabled).</summary>
    /// <returns><c>true</c> if enabled by module, Hub, and Host; otherwise <c>false</c>.</returns>
    public bool IsEffectiveEnabled() => this.Enabled && this.HubEnabled && this.HostEnabled;
}

/// <summary>
/// Lightweight map weather and festival visual schedule configuration (Hub-gated, default OFF).
/// </summary>
public sealed class MapWeatherFestivalConfig
{
    /// <summary>Initializes a new instance of the <see cref="MapWeatherFestivalConfig"/> class.</summary>
    public MapWeatherFestivalConfig()
    {
    }

    /// <summary>Gets or sets a value indicating whether the module is enabled.</summary>
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; }

    /// <summary>Gets or sets a value indicating whether the Hub policy enables this module.</summary>
    [JsonPropertyName("hubEnabled")]
    public bool HubEnabled { get; set; }

    /// <summary>Gets or sets a value indicating whether the Host policy enables this module.</summary>
    [JsonPropertyName("hostEnabled")]
    public bool HostEnabled { get; set; }

    /// <summary>Gets or sets the active weather effect key (for example <c>none</c>, <c>snow</c>, <c>rain</c>).</summary>
    [JsonPropertyName("weatherType")]
    public string WeatherType { get; set; } = "none";

    /// <summary>Gets or sets the active festival theme key.</summary>
    [JsonPropertyName("festivalId")]
    public string FestivalId { get; set; } = string.Empty;

    /// <summary>Gets or sets the particle density percentage in <c>[0, 100]</c>.</summary>
    [JsonPropertyName("particleDensityPercent")]
    public int ParticleDensityPercent { get; set; } = 25;

    /// <summary>Gets or sets the weather transition duration in seconds.</summary>
    [JsonPropertyName("transitionDurationSeconds")]
    public int TransitionDurationSeconds { get; set; } = 15;

    /// <summary>Gets or sets the target map numbers (filtered to 0..16 on Classic 0.97d).</summary>
    [JsonPropertyName("allowedMapNumbers")]
    public List<short> AllowedMapNumbers { get; set; } = new() { 0, 2, 3 };

    /// <summary>Returns whether this module is effectively active (all Hub and Host gates enabled).</summary>
    /// <returns><c>true</c> if enabled by module, Hub, and Host; otherwise <c>false</c>.</returns>
    public bool IsEffectiveEnabled() => this.Enabled && this.HubEnabled && this.HostEnabled;
}

/// <summary>
/// Lightweight rank badge and transform skin configuration (Hub-gated, default OFF).
/// </summary>
public sealed class RankBadgeAndTransformConfig
{
    /// <summary>Initializes a new instance of the <see cref="RankBadgeAndTransformConfig"/> class.</summary>
    public RankBadgeAndTransformConfig()
    {
    }

    /// <summary>Gets or sets a value indicating whether the module is enabled.</summary>
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; }

    /// <summary>Gets or sets a value indicating whether the Hub policy enables this module.</summary>
    [JsonPropertyName("hubEnabled")]
    public bool HubEnabled { get; set; }

    /// <summary>Gets or sets a value indicating whether the Host policy enables this module.</summary>
    [JsonPropertyName("hostEnabled")]
    public bool HostEnabled { get; set; }

    /// <summary>Gets or sets the maximum rank badge tier.</summary>
    [JsonPropertyName("maxRankTier")]
    public int MaxRankTier { get; set; } = 10;

    /// <summary>Gets or sets the transform skin duration in seconds.</summary>
    [JsonPropertyName("transformDurationSeconds")]
    public int TransformDurationSeconds { get; set; } = 300;

    /// <summary>Gets or sets the cooldown between transform activations in seconds.</summary>
    [JsonPropertyName("cooldownSeconds")]
    public int CooldownSeconds { get; set; } = 60;

    /// <summary>Gets or sets the allowed transform skin identifiers.</summary>
    [JsonPropertyName("transformSkinIds")]
    public List<int> TransformSkinIds { get; set; } = new();

    /// <summary>Returns whether this module is effectively active (all Hub and Host gates enabled).</summary>
    /// <returns><c>true</c> if enabled by module, Hub, and Host; otherwise <c>false</c>.</returns>
    public bool IsEffectiveEnabled() => this.Enabled && this.HubEnabled && this.HostEnabled;
}

/// <summary>
/// Combined configuration bundle for all 5 lightweight custom modules.
/// </summary>
public sealed class CustomModulesBundleConfig
{
    /// <summary>Initializes a new instance of the <see cref="CustomModulesBundleConfig"/> class.</summary>
    public CustomModulesBundleConfig()
    {
    }

    /// <summary>Gets or sets the custom titles module configuration.</summary>
    [JsonPropertyName("customTitles")]
    public CustomTitlesConfig CustomTitles { get; set; } = new();

    /// <summary>Gets or sets the shader tint / color-reskin module configuration.</summary>
    [JsonPropertyName("shaderTintReskin")]
    public ShaderTintReskinConfig ShaderTintReskin { get; set; } = new();

    /// <summary>Gets or sets the custom monster invasion module configuration.</summary>
    [JsonPropertyName("customMonsterInvasion")]
    public CustomMonsterInvasionConfig CustomMonsterInvasion { get; set; } = new();

    /// <summary>Gets or sets the map weather and festival module configuration.</summary>
    [JsonPropertyName("mapWeatherFestival")]
    public MapWeatherFestivalConfig MapWeatherFestival { get; set; } = new();

    /// <summary>Gets or sets the rank badge and transform skin module configuration.</summary>
    [JsonPropertyName("rankBadgeAndTransform")]
    public RankBadgeAndTransformConfig RankBadgeAndTransform { get; set; } = new();
}
