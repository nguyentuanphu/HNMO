// <copyright file="GuildServerExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Guild;

using HNMO.Interfaces;

/// <summary>Questions to the guild server which several actions have.</summary>
internal static class GuildServerExtensions
{
    /// <summary>Finds out if a guild belongs to an alliance, as its master or as another member.</summary>
    /// <param name="guilds">The guild server.</param>
    /// <param name="guildId">The identifier of the guild.</param>
    /// <returns>Whether it does.</returns>
    /// <remarks>
    /// The guild itself is asked: <see cref="IGuildServer.GetPersistentAllianceMasterGuildIdAsync"/> gives the own identifier for a guild
    /// without an alliance, so its answer says nothing about this.
    /// </remarks>
    public static async ValueTask<bool> IsInAllianceAsync(this IGuildServer guilds, uint guildId)
        => await guilds.GetGuildAsync(guildId).ConfigureAwait(false) is { AllianceGuild: not null };
}
