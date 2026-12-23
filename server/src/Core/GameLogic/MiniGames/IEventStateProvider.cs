// <copyright file="IEventStateProvider.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

/// <summary>Says how far an event is, for example for monsters which only come back while it runs.</summary>
public interface IEventStateProvider
{
    /// <summary>Gets a value indicating whether the event runs.</summary>
    bool IsEventRunning { get; }

    /// <summary>Determines whether a wave of monsters is there now.</summary>
    /// <param name="waveNumber">The number of the wave.</param>
    /// <returns><c>true</c> if it is.</returns>
    bool IsSpawnWaveActive(byte waveNumber);
}
