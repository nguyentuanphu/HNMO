// <copyright file="CustomModuleSwitches.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CustomModules;

/// <summary>Per-module enable switches. All five default to <c>false</c> (off).</summary>
public sealed record CustomModuleSwitches
{
    /// <summary>Gets all five switches turned off.</summary>
    public static CustomModuleSwitches AllOff { get; } = new();

    /// <summary>Gets a value indicating whether custom player titles and guild crest glow are enabled.</summary>
    public bool TitlesAndCrestGlow { get; init; }

    /// <summary>Gets a value indicating whether shader tint / color reskins are enabled.</summary>
    public bool ShaderTints { get; init; }

    /// <summary>Gets a value indicating whether custom monster invasions are enabled.</summary>
    public bool CustomInvasions { get; init; }

    /// <summary>Gets a value indicating whether map weather and festival visuals are enabled.</summary>
    public bool WeatherAndFestivals { get; init; }

    /// <summary>Gets a value indicating whether PvM-only rank badges and fun transform rings are enabled.</summary>
    public bool PvmRanksAndTransformRings { get; init; }

    /// <summary>Computes the logical AND across module, verified signed policy, and local host switches.</summary>
    /// <param name="module">Module switches from the signed envelope.</param>
    /// <param name="policy">Verified signed policy switches.</param>
    /// <param name="localHost">Local host operator switches.</param>
    /// <returns>The effective switches where each module is on only when all three switches are on.</returns>
    public static CustomModuleSwitches Intersect(
        CustomModuleSwitches module,
        CustomModuleSwitches policy,
        CustomModuleSwitches localHost)
        => new()
        {
            TitlesAndCrestGlow = module.TitlesAndCrestGlow && policy.TitlesAndCrestGlow && localHost.TitlesAndCrestGlow,
            ShaderTints = module.ShaderTints && policy.ShaderTints && localHost.ShaderTints,
            CustomInvasions = module.CustomInvasions && policy.CustomInvasions && localHost.CustomInvasions,
            WeatherAndFestivals = module.WeatherAndFestivals && policy.WeatherAndFestivals && localHost.WeatherAndFestivals,
            PvmRanksAndTransformRings = module.PvmRanksAndTransformRings && policy.PvmRanksAndTransformRings && localHost.PvmRanksAndTransformRings,
        };

    /// <summary>Returns whether the specified module switch is enabled.</summary>
    /// <param name="kind">The module kind.</param>
    /// <returns><c>true</c> if enabled; otherwise <c>false</c>.</returns>
    public bool IsEnabled(CustomModuleKind kind) => kind switch
    {
        CustomModuleKind.TitlesAndCrestGlow => this.TitlesAndCrestGlow,
        CustomModuleKind.ShaderTints => this.ShaderTints,
        CustomModuleKind.CustomInvasions => this.CustomInvasions,
        CustomModuleKind.WeatherAndFestivals => this.WeatherAndFestivals,
        CustomModuleKind.PvmRanksAndTransformRings => this.PvmRanksAndTransformRings,
        _ => false,
    };
}
