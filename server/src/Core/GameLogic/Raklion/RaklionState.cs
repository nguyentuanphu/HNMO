// <copyright file="RaklionState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Raklion;

/// <summary>How far the event in the hatchery of Raklion is.</summary>
public enum RaklionState
{
    /// <summary>The eggs are there, and the hatchery is open.</summary>
    Idle,

    /// <summary>Only a few eggs are left.</summary>
    Notify1,

    /// <summary>All eggs are gone.</summary>
    Standby,

    /// <summary>Selupan comes.</summary>
    Notify2,

    /// <summary>Selupan is there, and the hatchery is still open.</summary>
    Ready,

    /// <summary>The hatchery is closed.</summary>
    StartBattle,

    /// <summary>Selupan is dead.</summary>
    Notify3,

    /// <summary>The gate closes.</summary>
    CloseGate,

    /// <summary>No player is left.</summary>
    AllUserDie,

    /// <summary>The end is announced.</summary>
    Notify4,

    /// <summary>The hatchery stays closed for a long time.</summary>
    End,
}
