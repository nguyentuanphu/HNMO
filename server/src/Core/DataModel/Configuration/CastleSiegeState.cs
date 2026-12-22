// <copyright file="CastleSiegeState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

/// <summary>
/// The states of the castle siege.
/// </summary>
public enum CastleSiegeState : byte
{
    /// <summary>Idle, for the first time.</summary>
    Idle1 = 0,

    /// <summary>Guilds are registered.</summary>
    RegisterGuild = 1,

    /// <summary>Idle, for the second time.</summary>
    Idle2 = 2,

    /// <summary>Marks are registered.</summary>
    RegisterMark = 3,

    /// <summary>Idle, for the third time.</summary>
    Idle3 = 4,

    /// <summary>Notification.</summary>
    Notify = 5,

    /// <summary>Ready.</summary>
    Ready = 6,

    /// <summary>The start.</summary>
    Start = 7,

    /// <summary>The end.</summary>
    End = 8,

    /// <summary>The end of the cycle.</summary>
    EndCycle = 9,
}
