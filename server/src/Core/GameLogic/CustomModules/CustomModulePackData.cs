// <copyright file="CustomModulePackData.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CustomModules;

/// <summary>Typed data slices carried inside a signed <see cref="CustomModuleEnvelope"/>.</summary>
public sealed record CustomModulePackData
{
    /// <summary>Gets an empty data payload containing no entries.</summary>
    public static CustomModulePackData Empty { get; } = new();

    /// <summary>Gets the bilingual titles and guild crest glow slice.</summary>
    public IReadOnlyList<CustomTitleDefinition> Titles { get; init; } = [];

    /// <summary>Gets the shader tint / color reskin presets slice.</summary>
    public IReadOnlyList<ShaderTintPreset> Tints { get; init; } = [];

    /// <summary>Gets the per-map weather and festival visuals slice.</summary>
    public IReadOnlyList<MapWeatherEntry> Weather { get; init; } = [];

    /// <summary>Gets the PvM-only military rank tiers slice.</summary>
    public IReadOnlyList<PvmRankTier> PvmRanks { get; init; } = [];

    /// <summary>Gets the safe-zone fun transform rings slice.</summary>
    public IReadOnlyList<TransformRingDefinition> TransformRings { get; init; } = [];

    /// <summary>Gets the server-only custom monster invasion waves slice.</summary>
    public IReadOnlyList<InvasionWaveDefinition> Invasions { get; init; } = [];
}
