// <copyright file="CrywolfOccupationState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Crywolf;

/// <summary>Who has the fortress of Crywolf.</summary>
public enum CrywolfOccupationState
{
    /// <summary>It is at peace.</summary>
    Peace,

    /// <summary>The monsters have occupied it.</summary>
    Occupied,

    /// <summary>There is a fight for it.</summary>
    War,
}
