// <copyright file="IShowGuildCreateResultPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Guild;

/// <summary>
/// Shows the result of creating a guild.
/// </summary>
public interface IShowGuildCreateResultPlugIn : IViewPlugIn
{
    /// <summary>Shows the result.</summary>
    /// <param name="errorDetail">The reason.</param>
    /// <returns>The task.</returns>
    ValueTask ShowGuildCreateResultAsync(GuildCreateErrorDetail errorDetail);
}
