// <copyright file="IShowGuildWarResultPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Guild;

/// <summary>
/// Shows the end of a guild war.
/// </summary>
public interface IShowGuildWarResultPlugIn : IViewPlugIn
{
    /// <summary>Shows the result.</summary>
    /// <param name="hostileGuildName">The name of the other guild.</param>
    /// <param name="result">The result.</param>
    /// <returns>The task.</returns>
    ValueTask ShowResultAsync(string hostileGuildName, GuildWarResult result);
}
