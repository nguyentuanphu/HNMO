// <copyright file="DoppelgangerResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

/// <summary>How a game with Doppelgangers has ended. Unconfirmed: the names, which are those of the packet.</summary>
public enum DoppelgangerResult
{
    /// <summary>The players have held out.</summary>
    Success,

    /// <summary>The players have lost.</summary>
    Failed,

    /// <summary>Too many monsters have reached the magic circle.</summary>
    MonstersReachedMagicCircle,
}
