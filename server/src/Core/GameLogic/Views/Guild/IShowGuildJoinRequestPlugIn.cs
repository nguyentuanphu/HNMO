// <copyright file="IShowGuildJoinRequestPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Guild;

/// <summary>
/// Asks a guild master whether somebody may join.
/// </summary>
public interface IShowGuildJoinRequestPlugIn : IViewPlugIn
{
    /// <summary>Shows the question.</summary>
    /// <param name="requester">Who wants to join.</param>
    /// <returns>The task.</returns>
    ValueTask ShowGuildJoinRequestAsync(Player requester);
}
