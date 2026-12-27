// <copyright file="CastleSiegeParticipant.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege;

/// <summary>
/// Tracks a character's participation in the active Castle Siege battle.
/// </summary>
public class CastleSiegeParticipant
{
    /// <summary>
    /// Gets or sets the persistent character identifier.
    /// </summary>
    public Guid CharacterId { get; set; }

    /// <summary>
    /// Gets or sets the character name.
    /// </summary>
    public string CharacterName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the runtime guild identifier.
    /// </summary>
    public uint GuildId { get; set; }

    /// <summary>
    /// Gets or sets the accumulated participation time.
    /// </summary>
    public TimeSpan ParticipationTime { get; set; }

    /// <summary>
    /// Gets or sets the persistent account identifier for offline extra-prize queuing.
    /// </summary>
    internal Guid AccountId { get; set; }

    /// <summary>
    /// Gets or sets the login name for offline extra-prize queuing.
    /// </summary>
    internal string LoginName { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the UTC time of the latest participation update.
    /// </summary>
    internal DateTime LastUpdateUtc { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the current participation interval is active.
    /// </summary>
    internal bool IsTracking { get; set; }
}
