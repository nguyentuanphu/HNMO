// <copyright file="CrywolfState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Crywolf;

/// <summary>How far the event in Crywolf is.</summary>
public enum CrywolfState
{
    /// <summary>Nothing happens.</summary>
    None,

    /// <summary>The event is announced.</summary>
    Notify1,

    /// <summary>The event is announced for the last time, and the usual monsters are gone.</summary>
    Notify2,

    /// <summary>The altars can be contracted.</summary>
    Ready,

    /// <summary>The army attacks.</summary>
    Start,

    /// <summary>The fight is over.</summary>
    End,

    /// <summary>The fortress gets back to its usual state.</summary>
    EndCycle,
}
