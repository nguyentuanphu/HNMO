// <copyright file="RaklionState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Raklion;

/// <summary>How far the event in the hatchery of Raklion is.</summary>
public enum RaklionState
{
    /// <summary>The eggs are there, and the hatchery is open.</summary>
    Idle,

    /// <summary>Only a few eggs are left. It only passes by.</summary>
    Notify1,

    /// <summary>All eggs are gone, and Selupan is about to come.</summary>
    Standby,

    /// <summary>Selupan comes. It only passes by.</summary>
    Notify2,

    /// <summary>The fight is about to begin. It only passes by.</summary>
    Ready,

    /// <summary>The players fight, and the hatchery is still open.</summary>
    StartBattle,

    /// <summary>The hatchery closes. It only passes by.</summary>
    Notify3,

    /// <summary>The players fight, and the hatchery is closed.</summary>
    CloseGate,

    /// <summary>No player is left. It only passes by.</summary>
    AllUserDie,

    /// <summary>The fight is over, and the hatchery stays closed for a long time.</summary>
    Notify4,

    /// <summary>The next event is about to begin.</summary>
    End,
}
