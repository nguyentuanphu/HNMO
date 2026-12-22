// <copyright file="IGuildKickResultPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Guild;

/// <summary>
/// Shows the result of removing a guild member.
/// </summary>
public interface IGuildKickResultPlugIn : IViewPlugIn
{
    /// <summary>Shows the result.</summary>
    /// <param name="successCode">The result.</param>
    /// <returns>The task.</returns>
    ValueTask GuildKickResultAsync(GuildKickSuccess successCode);
}
