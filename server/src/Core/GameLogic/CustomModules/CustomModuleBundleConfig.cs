// <copyright file="CustomModuleBundleConfig.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CustomModules;

/// <summary>Local host configuration governing custom module bundle limits, local switches, and allowlists.</summary>
public sealed class CustomModuleBundleConfig
{
    /// <summary>Gets or sets the maximum number of titles allowed in bundle config (hard cap <c>64</c>).</summary>
    public int MaxTitles { get; set; } = 64;

    /// <summary>Gets or sets the maximum active titles per player (default <c>1</c>, hard cap <c>16</c>).</summary>
    public int MaxActiveTitlesPerPlayer { get; set; } = 1;

    /// <summary>Gets or sets the maximum shader tint presets (hard cap <c>32</c>).</summary>
    public int MaxTints { get; set; } = 32;

    /// <summary>Gets or sets the maximum weather/festival entries (hard cap <c>64</c>).</summary>
    public int MaxWeatherEntries { get; set; } = 64;

    /// <summary>Gets or sets the maximum PvM rank tiers allowed in bundle config (hard cap <c>50</c>; signed packs allow up to <c>12</c>).</summary>
    public int MaxPvmRanks { get; set; } = 50;

    /// <summary>Gets or sets the maximum concurrent invasion spawns across the bundle (hard cap <c>200</c>).</summary>
    public int MaxConcurrentInvasionSpawns { get; set; } = 200;

    /// <summary>Gets or sets the local host module switches (all five start off by default).</summary>
    public CustomModuleSwitches LocalHostSwitches { get; set; } = CustomModuleSwitches.AllOff;

    /// <summary>Gets or sets the allowlist of eligible tiers for signed envelopes. Empty means any non-blank tier matches.</summary>
    public IReadOnlySet<string> EligibleTiers { get; set; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets or sets the allowlist of non-currency invasion drop items (<c>ItemGroup, ItemNumber</c>).</summary>
    public IReadOnlySet<(byte Group, short Number)> AllowedInvasionItems { get; set; } = new HashSet<(byte, short)>();

    /// <summary>Gets or sets the optional Classic-mode allowlisted monster numbers.</summary>
    public IReadOnlySet<short>? ClassicAllowedMonsters { get; set; }

    /// <summary>Gets the effective maximum active titles per player (<c>1..16</c>).</summary>
    public int EffectiveMaxActiveTitlesPerPlayer => Math.Clamp(this.MaxActiveTitlesPerPlayer, 1, 16);
}
