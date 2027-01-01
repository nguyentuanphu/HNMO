// <copyright file="CustomModuleClientTitleSlice.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CustomModules;

/// <summary>Sanitized client-facing title entry carrying strictly zero gameplay stat change.</summary>
public sealed record CustomModuleClientTitleSlice
{
    /// <summary>Gets the stable title identifier.</summary>
    public string Id { get; init; } = string.Empty;

    /// <summary>Gets the source kind label.</summary>
    public string SourceKind { get; init; } = "custom_module";

    /// <summary>Gets the sanitized English title text (at most 24 Unicode code points).</summary>
    public string TextEn { get; init; } = string.Empty;

    /// <summary>Gets the sanitized Vietnamese title text (at most 24 Unicode code points).</summary>
    public string TextVi { get; init; } = string.Empty;

    /// <summary>Gets the validated 6-digit hex RGB color (neutral fallback when invalid).</summary>
    public string ColorHex { get; init; } = CustomModuleTextSanitizer.DefaultNeutralColorHex;

    /// <summary>Gets a value indicating whether this cosmetic title produces zero gameplay stat change (always <c>true</c>).</summary>
    public bool ZeroStatChange { get; init; } = true;
}
