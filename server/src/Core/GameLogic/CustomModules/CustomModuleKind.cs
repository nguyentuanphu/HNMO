// <copyright file="CustomModuleKind.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CustomModules;

/// <summary>The five optional cosmetic and PvM-only custom module packs.</summary>
public enum CustomModuleKind
{
    /// <summary>Custom player titles and guild crest glow.</summary>
    TitlesAndCrestGlow,

    /// <summary>Shader tint and color reskin presets.</summary>
    ShaderTints,

    /// <summary>Server-only custom monster invasions.</summary>
    CustomInvasions,

    /// <summary>Per-map weather and festival visual presets.</summary>
    WeatherAndFestivals,

    /// <summary>PvM-only military rank badges and safe-zone fun transform rings.</summary>
    PvmRanksAndTransformRings,
}
