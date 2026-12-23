// <copyright file="KanturuState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

/// <summary>How far the event in Kanturu is.</summary>
public enum KanturuState
{
    /// <summary>Nothing is known.</summary>
    None,

    /// <summary>The event waits.</summary>
    Standby,

    /// <summary>The fight against Maya.</summary>
    MayaBattle,

    /// <summary>The fight against the Nightmare.</summary>
    NightmareBattle,

    /// <summary>The tower is open.</summary>
    Tower,

    /// <summary>The event is over.</summary>
    End,
}
