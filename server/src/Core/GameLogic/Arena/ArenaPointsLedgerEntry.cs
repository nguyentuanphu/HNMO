// <copyright file="ArenaPointsLedgerEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Arena;

using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>Append-only ledger entry recording Arena Honor Point awards and spends.</summary>
public sealed class ArenaPointsLedgerEntry
{
    /// <summary>Gets or sets the unique ledger identifier.</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];

    /// <summary>Gets or sets the account login name.</summary>
    public string LoginName { get; set; } = string.Empty;

    /// <summary>Gets or sets the point delta (positive for awards, negative for spends).</summary>
    public int Delta { get; set; }

    /// <summary>Gets or sets the human-readable reason code.</summary>
    public string Reason { get; set; } = string.Empty;

    /// <summary>Gets or sets the mode that produced the change.</summary>
    public ArenaMode Mode { get; set; }

    /// <summary>Gets or sets the associated match identifier, if any.</summary>
    public string MatchId { get; set; } = string.Empty;

    /// <summary>Gets or sets the UTC timestamp of the ledger entry.</summary>
    public DateTime AtUtc { get; set; }

    /// <summary>Gets or sets forward-compatible JSON fields.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}
