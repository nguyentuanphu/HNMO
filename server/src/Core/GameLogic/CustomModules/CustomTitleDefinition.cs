// <copyright file="CustomTitleDefinition.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CustomModules;

/// <summary>A bilingual cosmetic player title with optional guild crest glow.</summary>
public sealed record CustomTitleDefinition
{
    /// <summary>Gets the stable title identifier.</summary>
    public string Id { get; init; } = string.Empty;

    /// <summary>Gets the English title text (1–24 Unicode characters).</summary>
    public string NameEn { get; init; } = string.Empty;

    /// <summary>Gets the Vietnamese title text (1–24 Unicode characters).</summary>
    public string NameVi { get; init; } = string.Empty;

    /// <summary>Gets the hex RGB color (<c>#RRGGBB</c>).</summary>
    public string ColorHex { get; init; } = "#FFFFFF";

    /// <summary>Gets a value indicating whether guild crest glow is shown for this title.</summary>
    public bool HasGuildCrestGlow { get; init; }
}
