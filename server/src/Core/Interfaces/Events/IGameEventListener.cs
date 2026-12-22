// <copyright file="IGameEventListener.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>Is told about events of the game.</summary>
public interface IGameEventListener
{
    /// <summary>Handles an event.</summary>
    /// <param name="gameEvent">The event.</param>
    /// <returns>The task.</returns>
    ValueTask OnGameEventAsync(GameEvent gameEvent);
}
