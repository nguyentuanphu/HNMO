// <copyright file="MiniGameRankingEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Statistics;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;

/// <summary>
/// An entry in the ranking of a mini game.
/// </summary>
public class MiniGameRankingEntry
{
    /// <summary>Gets or sets the id of the instance of the game.</summary>
    public Guid GameInstanceId { get; set; }

    /// <summary>Gets or sets the timestamp, if there is one.</summary>
    public DateTime? Timestamp { get; set; }

    /// <summary>Gets or sets the score.</summary>
    public int Score { get; set; }

    /// <summary>Gets or sets the rank.</summary>
    public int Rank { get; set; }

    /// <summary>Gets or sets the character.</summary>
    [Required]
    public virtual Character? Character { get; set; }

    /// <summary>Gets or sets the mini game.</summary>
    [Required]
    public virtual MiniGameDefinition? MiniGame { get; set; }
}
