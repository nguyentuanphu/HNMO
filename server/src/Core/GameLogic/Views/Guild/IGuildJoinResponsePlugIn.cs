// <copyright file="IGuildJoinResponsePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Guild;

/// <summary>
/// Shows the answer to asking for a place in a guild.
/// </summary>
public interface IGuildJoinResponsePlugIn : IViewPlugIn
{
    /// <summary>Shows the answer.</summary>
    /// <param name="response">The answer.</param>
    /// <returns>The task.</returns>
    ValueTask ShowGuildJoinResponseAsync(GuildRequestAnswerResult response);
}
