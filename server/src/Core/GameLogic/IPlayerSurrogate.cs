// <copyright file="IPlayerSurrogate.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>Something which acts for a player. What it does counts as done by the player.</summary>
public interface IPlayerSurrogate
{
    /// <summary>Gets the player.</summary>
    Player Owner { get; }
}
