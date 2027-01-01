// <copyright file="CustomModuleClientSlice.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CustomModules;

/// <summary>Sanitized read-only custom module slice served to web and installed clients.</summary>
public sealed record CustomModuleClientSlice
{
    /// <summary>Gets a value indicating whether any custom module is active and unexpired.</summary>
    public bool Enabled { get; init; }

    /// <summary>Gets the canonical realm key (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>).</summary>
    public string RealmKey { get; init; } = string.Empty;

    /// <summary>Gets the monotonic revision of the active bundle.</summary>
    public long Revision { get; init; }

    /// <summary>Gets the optional UTC expiration time of the active signed envelope.</summary>
    public DateTime? ExpiresAtUtc { get; init; }

    /// <summary>Gets a value indicating that cosmetics never alter gameplay stats (always <c>true</c>).</summary>
    public bool CosmeticStatChangeAlwaysZero { get; init; } = true;

    /// <summary>Gets a value indicating that PvP bonuses are always zero (always <c>true</c>).</summary>
    public bool PvpBonusAlwaysZero { get; init; } = true;

    /// <summary>Gets the sanitized titles list.</summary>
    public IReadOnlyList<CustomModuleClientTitleSlice> Titles { get; init; } = [];

    /// <summary>Gets the bounded tint list (dropped if serialized bytes reach or exceed 5,120).</summary>
    public IReadOnlyList<CustomModuleClientTintSlice> Tints { get; init; } = [];

    /// <summary>Gets the active per-map weather entries.</summary>
    public IReadOnlyList<CustomModuleClientWeatherSlice> Weather { get; init; } = [];

    /// <summary>Gets up to 12 PvM-only rank badge entries.</summary>
    public IReadOnlyList<CustomModuleClientRankSlice> Ranks { get; init; } = [];

    /// <summary>Creates an empty disabled slice (fail-closed default for unknown, missing, inactive, or expired realms).</summary>
    /// <param name="realmKey">The realm key string (empty when unknown).</param>
    /// <returns>The disabled client slice.</returns>
    public static CustomModuleClientSlice Disabled(string? realmKey) => new()
    {
        Enabled = false,
        RealmKey = realmKey ?? string.Empty,
        Revision = 0,
        ExpiresAtUtc = null,
        CosmeticStatChangeAlwaysZero = true,
        PvpBonusAlwaysZero = true,
        Titles = [],
        Tints = [],
        Weather = [],
        Ranks = [],
    };
}
