// <copyright file="IShowShowGuildWarRequestResultPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Guild;

/// <summary>
/// Shows the result of declaring a guild war.
/// </summary>
public interface IShowShowGuildWarRequestResultPlugIn : IViewPlugIn
{
    /// <summary>Shows the result.</summary>
    /// <param name="result">The result.</param>
    /// <returns>The task.</returns>
    ValueTask ShowResultAsync(GuildWarRequestResult result);
}
