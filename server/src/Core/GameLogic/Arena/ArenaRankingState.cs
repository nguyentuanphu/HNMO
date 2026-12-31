// <copyright file="ArenaRankingState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Arena;

using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>Root persisted Arena ranking, guild rating, and Honor Points ledger document.</summary>
public sealed class ArenaRankingState
{
    /// <summary>Gets or sets per-account ladder entries keyed by login name.</summary>
    public Dictionary<string, ArenaRankingEntry> Rankings { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets or sets per-guild ladder entries keyed by guild id string.</summary>
    public Dictionary<string, ArenaGuildRankingEntry> GuildRankings { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Gets or sets the bounded per-account append-only Honor Points ledger.</summary>
    public List<ArenaPointsLedgerEntry> Ledger { get; set; } = [];

    /// <summary>Gets or sets identifiers of finished matches already recorded to prevent double application.</summary>
    public List<string> RecordedMatchIds { get; set; } = [];

    /// <summary>Gets or sets Honor Points shop purchases awaiting durable player save confirmation.</summary>
    public List<ArenaPendingPurchase> PendingPurchases { get; set; } = [];

    /// <summary>Gets or sets forward-compatible JSON fields.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}
