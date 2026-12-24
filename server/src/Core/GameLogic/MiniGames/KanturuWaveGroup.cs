// <copyright file="KanturuWaveGroup.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

/// <summary>The phases of the Kanturu event which share a time limit.</summary>
public enum KanturuWaveGroup
{
    /// <summary>The fight until the left hand of Maya is dead.</summary>
    MayaLeftHand = 0,

    /// <summary>The fight until the right hand of Maya is dead.</summary>
    MayaRightHand = 1,

    /// <summary>The fight until both hands of Maya are dead.</summary>
    MayaBothHands = 2,

    /// <summary>The fight against the Nightmare.</summary>
    Nightmare = 3,
}
