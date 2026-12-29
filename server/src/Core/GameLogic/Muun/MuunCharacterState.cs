// <copyright file="MuunCharacterState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Muun;

/// <summary>Persisted Muun state for a single character under section <c>s9.muun</c>.</summary>
public sealed class MuunCharacterState
{
    /// <summary>Gets or sets the shared Muun energy pool (<c>0..1000</c>).</summary>
    public int Energy { get; set; }

    /// <summary>Gets or sets the character's accumulated Muun evolution points.</summary>
    public int EvoPoints { get; set; }

    /// <summary>Gets or sets the character's stored evolution stone balance.</summary>
    public int EvolutionStones { get; set; }

    /// <summary>Gets or sets the currently equipped Muun entries.</summary>
    public List<MuunEquippedEntry> Equipped { get; set; } = [];

    /// <summary>Gets or sets per-item progress keyed by normalized item serial.</summary>
    public Dictionary<string, MuunItemProgress> ItemProgress { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets or sets recently processed exchange intent identifiers for idempotent replay handling.</summary>
    public List<Guid> ProcessedIntents { get; set; } = [];
}
