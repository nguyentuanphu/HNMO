// <copyright file="EventBagPendingOp.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.EventBag;

/// <summary>Write-ahead journal record written before mutating inventory and event-bag storage so restarts never lose or double items.</summary>
public sealed class EventBagPendingOp
{
    /// <summary>Gets or sets the unique operation receipt identifier.</summary>
    public Guid OperationId { get; set; }

    /// <summary>Gets or sets the operation kind (<c>"deposit"</c> or <c>"withdraw"</c>).</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>Gets or sets the target or source event-bag slot (0–31).</summary>
    public int Slot { get; set; }

    /// <summary>Gets or sets the item serial used to determine whether the inventory save committed on restart.</summary>
    public Guid? ItemSerial { get; set; }

    /// <summary>Gets or sets the staged event-bag entry (for deposits).</summary>
    public EventBagEntry? Entry { get; set; }

    /// <summary>Gets or sets the UTC timestamp when the pending intent was written.</summary>
    public DateTime CreatedAtUtc { get; set; }
}
