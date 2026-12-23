// <copyright file="IShowGuildWarRequestPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Guild;

using HNMO.GameLogic.GuildWar;

/// <summary>
/// Asks a guild master whether there shall be a war.
/// </summary>
public interface IShowGuildWarRequestPlugIn : IViewPlugIn
{
    /// <summary>Shows the question.</summary>
    /// <param name="requestingGuildName">The name of the guild which asks.</param>
    /// <param name="warType">The kind of the war.</param>
    /// <returns>The task.</returns>
    ValueTask ShowRequestAsync(string requestingGuildName, GuildWarType warType);
}
