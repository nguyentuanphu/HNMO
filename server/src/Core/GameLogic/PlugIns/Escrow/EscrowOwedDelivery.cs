// <copyright file="EscrowOwedDelivery.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Escrow;

/// <summary>Goods queued for in-game claim after an offline contract cancellation or settlement.</summary>
public sealed class EscrowOwedDelivery
{
    /// <summary>Gets or sets the unique delivery identifier.</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];

    /// <summary>Gets or sets the source contract identifier.</summary>
    public string ContractId { get; set; } = string.Empty;

    /// <summary>Gets or sets the recipient account login.</summary>
    public string AccountLogin { get; set; } = string.Empty;

    /// <summary>Gets or sets the returned items.</summary>
    public List<EscrowOfferedItem> Items { get; set; } = [];

    /// <summary>Gets or sets the returned Zen amount.</summary>
    public long Zen { get; set; }

    /// <summary>Gets or sets the returned jewel stacks.</summary>
    public Dictionary<string, long> Jewels { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets or sets the UTC timestamp when the delivery was queued.</summary>
    public DateTime QueuedUtc { get; set; }

    /// <summary>Gets or sets the English in-game claim prompt.</summary>
    public string PromptEn { get; set; } = string.Empty;

    /// <summary>Gets or sets the Vietnamese in-game claim prompt.</summary>
    public string PromptVi { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the delivery has been claimed in game.</summary>
    public bool Claimed { get; set; }
}
