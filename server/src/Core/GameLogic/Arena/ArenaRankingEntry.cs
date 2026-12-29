// <copyright file="ArenaRankingEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Arena;

using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>Persisted Arena ladder rating, Honor Points, and lifetime combat record for an account.</summary>
public sealed class ArenaRankingEntry
{
    /// <summary>Default starting Elo rating.</summary>
    public const int DefaultRating = 1000;

    /// <summary>Gets or sets the account login name.</summary>
    public string LoginName { get; set; } = string.Empty;

    /// <summary>Gets or sets the last observed character name.</summary>
    public string CharacterName { get; set; } = string.Empty;

    /// <summary>Gets or sets the current Elo rating.</summary>
    public int Rating { get; set; } = DefaultRating;

    /// <summary>Gets or sets spendable Arena Honor Points.</summary>
    public int Points { get; set; }

    /// <summary>Gets or sets total Arena match wins.</summary>
    public int Wins { get; set; }

    /// <summary>Gets or sets total Arena match losses.</summary>
    public int Losses { get; set; }

    /// <summary>Gets or sets total Arena kills.</summary>
    public int Kills { get; set; }

    /// <summary>Gets or sets total Arena deaths.</summary>
    public int Deaths { get; set; }

    /// <summary>Gets or sets forward-compatible JSON fields.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }
}
