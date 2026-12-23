// <copyright file="IShowDuelRequestPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Duel;

/// <summary>Asks the player whether to fight a duel.</summary>
public interface IShowDuelRequestPlugIn : IViewPlugIn
{
    /// <summary>Asks the player whether to fight a duel.</summary>
    /// <param name="requester">The one who asks.</param>
    /// <returns>The task.</returns>
    ValueTask ShowDuelRequestAsync(Player requester);
}
