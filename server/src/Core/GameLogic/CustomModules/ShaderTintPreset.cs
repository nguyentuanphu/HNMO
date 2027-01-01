// <copyright file="ShaderTintPreset.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CustomModules;

/// <summary>Cosmetic shader tint / color reskin preset for an item.</summary>
public sealed record ShaderTintPreset
{
    /// <summary>Gets the stable preset identifier.</summary>
    public string Id { get; init; } = string.Empty;

    /// <summary>Gets the item group.</summary>
    public byte ItemGroup { get; init; }

    /// <summary>Gets the item number.</summary>
    public short ItemNumber { get; init; }

    /// <summary>Gets the minimum upgrade level (<c>0..15</c>).</summary>
    public byte MinUpgradeLevel { get; init; }

    /// <summary>Gets the base hex RGB color (<c>#RRGGBB</c>).</summary>
    public string BaseColorHex { get; init; } = "#FFFFFF";

    /// <summary>Gets the emissive hex RGB color (<c>#RRGGBB</c>).</summary>
    public string EmissiveColorHex { get; init; } = "#000000";

    /// <summary>Gets the emissive strength (<c>0.0..1.5</c>).</summary>
    public double EmissiveStrength { get; init; }
}
