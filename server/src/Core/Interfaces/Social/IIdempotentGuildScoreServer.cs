// <copyright file="IIdempotentGuildScoreServer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>Extends guild score updates with idempotent operation identifiers.</summary>
public interface IIdempotentGuildScoreServer
{
    /// <summary>Increases the score of a guild at most once for the specified <paramref name="operationId"/>.</summary>
    /// <param name="guildId">The runtime identifier of the guild.</param>
    /// <param name="amount">The additional score.</param>
    /// <param name="operationId">The unique identifier for this score award.</param>
    /// <returns>The task.</returns>
    ValueTask IncreaseGuildScoreAsync(uint guildId, int amount, Guid operationId);
}
