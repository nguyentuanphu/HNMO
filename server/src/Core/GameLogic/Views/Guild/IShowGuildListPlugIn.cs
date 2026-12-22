// <copyright file="IShowGuildListPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Guild;

using HNMO.Interfaces;

/// <summary>
/// Shows the members of the own guild.
/// </summary>
public interface IShowGuildListPlugIn : IViewPlugIn
{
    /// <summary>Shows the list.</summary>
    /// <param name="players">The members.</param>
    /// <param name="guild">The guild.</param>
    /// <returns>The task.</returns>
    ValueTask ShowGuildListAsync(IReadOnlyCollection<GuildListEntry> players, Guild guild);
}
