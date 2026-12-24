// <copyright file="KanturuPhaseKind.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

/// <summary>What happens in a phase of the Kanturu event.</summary>
public enum KanturuPhaseKind
{
    /// <summary>The players fight against monsters.</summary>
    MonsterWave = 0,

    /// <summary>The players go from Maya to the Nightmare.</summary>
    Transition = 1,

    /// <summary>The players fight against the Nightmare.</summary>
    Nightmare = 2,
}
