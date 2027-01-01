// <copyright file="EscrowOfferedItem.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Escrow;

/// <summary>Snapshot of an item offered inside an escrow contract.</summary>
public sealed record EscrowOfferedItem
{
    /// <summary>Gets the item group.</summary>
    public byte Group { get; init; }

    /// <summary>Gets the item number within its group.</summary>
    public short Number { get; init; }

    /// <summary>Gets the item upgrade level.</summary>
    public byte Level { get; init; }

    /// <summary>Gets the human-readable item name.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Gets the internal permanent origin serial (never exposed on public browse).</summary>
    public Guid? Serial { get; init; }
}
