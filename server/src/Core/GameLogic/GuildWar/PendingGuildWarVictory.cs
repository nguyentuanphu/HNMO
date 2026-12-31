// <copyright file="PendingGuildWarVictory.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.GuildWar;

/// <summary>Serializable pending guild war or battle soccer victory persisted for retry after a failed score write.</summary>
public sealed class PendingGuildWarVictory
{
    /// <summary>Gets or sets the original match identifier used for idempotent score updates across retries and restarts.</summary>
    public Guid OperationId { get; set; }

    /// <summary>Gets or sets the winning guild identifier.</summary>
    public uint GuildId { get; set; }

    /// <summary>Gets or sets the score increment to apply.</summary>
    public int Amount { get; set; } = 1;

    /// <summary>Gets or sets the UTC timestamp when the victory was queued.</summary>
    public DateTime RecordedUtc { get; set; }
}
