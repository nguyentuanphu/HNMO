// <copyright file="InvasionDropRule.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CustomModules;

/// <summary>Allowlisted non-currency item drop rule for a custom monster invasion wave.</summary>
public sealed record InvasionDropRule
{
    /// <summary>Gets the item group.</summary>
    public byte ItemGroup { get; init; }

    /// <summary>Gets the item number.</summary>
    public short ItemNumber { get; init; }

    /// <summary>Gets the item upgrade level (<c>0..15</c>).</summary>
    public byte ItemLevel { get; init; }

    /// <summary>Gets the drop probability (<c>0.0..1.0</c>).</summary>
    public double DropChance { get; init; }

    /// <summary>Gets a value indicating whether the drop represents currency (always rejected).</summary>
    public bool IsCurrency { get; init; }

    /// <summary>Gets a value indicating whether the drop is a post-Classic wing item (rejected in Classic mode).</summary>
    public bool IsPostClassicWing { get; init; }

    /// <summary>Gets a value indicating whether the drop is a socket item (rejected in Classic mode).</summary>
    public bool IsSocketItem { get; init; }
}
