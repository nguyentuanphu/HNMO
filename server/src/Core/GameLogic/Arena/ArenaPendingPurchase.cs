// <copyright file="ArenaPendingPurchase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Arena;

using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>Durable record of an Honor Points shop purchase awaiting player save confirmation.</summary>
public sealed class ArenaPendingPurchase
{
    /// <summary>Gets or sets the unique reference identifier for this purchase attempt.</summary>
    public string ReferenceId { get; set; } = string.Empty;

    /// <summary>Gets or sets the account login name.</summary>
    public string LoginName { get; set; } = string.Empty;

    /// <summary>Gets or sets the purchased shop item key.</summary>
    public string ItemKey { get; set; } = string.Empty;

    /// <summary>Gets or sets the reserved Honor Points price.</summary>
    public int Price { get; set; }

    /// <summary>Gets or sets the UTC timestamp when the purchase was reserved.</summary>
    public DateTime CreatedAtUtc { get; set; }

    /// <summary>Gets or sets forward-compatible JSON fields.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}
