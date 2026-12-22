// <copyright file="IShowGuildInfoPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Guild;

/// <summary>
/// Shows guilds.
/// </summary>
public interface IShowGuildInfoPlugIn : IViewPlugIn
{
    /// <summary>Shows the name and logo of a guild.</summary>
    /// <param name="guildId">The number of the guild.</param>
    /// <returns>The task.</returns>
    ValueTask ShowGuildInfoAsync(uint guildId);
}
