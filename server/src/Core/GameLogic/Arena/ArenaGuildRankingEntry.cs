// <copyright file="ArenaGuildRankingEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Arena;

using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>Persisted Guild War ladder rating and record for a guild.</summary>
public sealed class ArenaGuildRankingEntry
{
    /// <summary>Gets or sets the guild identifier.</summary>
    public uint GuildId { get; set; }

    /// <summary>Gets or sets the guild rating.</summary>
    public int Rating { get; set; } = ArenaRankingEntry.DefaultRating;

    /// <summary>Gets or sets Guild War wins.</summary>
    public int Wins { get; set; }

    /// <summary>Gets or sets Guild War losses.</summary>
    public int Losses { get; set; }

    /// <summary>Gets or sets forward-compatible JSON fields.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}
