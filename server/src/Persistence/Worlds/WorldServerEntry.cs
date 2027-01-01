// <copyright file="WorldServerEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Worlds;

/// <summary>
/// Public server entry grouped inside a <see cref="WorldPublicSummary"/>.
/// </summary>
public sealed class WorldServerEntry
{
    /// <summary>Gets or sets the server identifier.</summary>
    public int Id { get; set; }

    /// <summary>Gets or sets the current player count.</summary>
    public int Players { get; set; }

    /// <summary>Gets or sets the player capacity.</summary>
    public int Capacity { get; set; }

    /// <summary>Gets or sets a value indicating whether this server is currently started.</summary>
    public bool IsRunning { get; set; }

    /// <summary>Gets or sets the live EXP rate of this server when known.</summary>
    public double? ExperienceRate { get; set; }

    /// <summary>Gets or sets the live master EXP rate of this server when known.</summary>
    public double? MasterExperienceRate { get; set; }

    /// <summary>Gets or sets the live drop rate of this server when known.</summary>
    public double? DropRate { get; set; }

    /// <summary>Gets or sets the live zen rate of this server when known.</summary>
    public double? ZenRate { get; set; }
}
