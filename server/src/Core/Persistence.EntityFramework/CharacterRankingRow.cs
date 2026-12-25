// <copyright file="CharacterRankingRow.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

/// <summary>What the database gives about a character for the ranking.</summary>
internal sealed class CharacterRankingRow
{
    /// <summary>Gets the name.</summary>
    public required string Name { get; init; }

    /// <summary>Gets the number of resets.</summary>
    public float Resets { get; init; }

    /// <summary>Gets the master level.</summary>
    public float MasterLevel { get; init; }

    /// <summary>Gets the level.</summary>
    public float Level { get; init; }

    /// <summary>Gets the master experience.</summary>
    public long MasterExperience { get; init; }

    /// <summary>Gets the experience.</summary>
    public long Experience { get; init; }

    /// <summary>Gives what others may know.</summary>
    /// <returns>The summary.</returns>
    public CharacterSummary ToSummary() => new(this.Name, (int)this.Resets, (int)this.MasterLevel, (int)this.Level);
}
