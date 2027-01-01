// <copyright file="CustomModuleClientTintSlice.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CustomModules;

/// <summary>Sanitized client-facing item tint preset carrying strictly zero gameplay stat bonus.</summary>
public sealed record CustomModuleClientTintSlice
{
    /// <summary>Gets the item group.</summary>
    public byte ItemGroup { get; init; }

    /// <summary>Gets the item number.</summary>
    public short ItemNumber { get; init; }

    /// <summary>Gets the base tint hex RGB color.</summary>
    public string BaseTintHex { get; init; } = CustomModuleTextSanitizer.DefaultNeutralColorHex;

    /// <summary>Gets the emissive tint hex RGB color.</summary>
    public string EmissiveHex { get; init; } = CustomModuleTextSanitizer.DefaultEmissiveColorHex;

    /// <summary>Gets the clamped emissive strength (<c>0.0..1.5</c>).</summary>
    public double EmissiveStrength { get; init; }

    /// <summary>Gets the gameplay stat bonus (always <c>0</c>).</summary>
    public double StatBonus { get; init; }
}
