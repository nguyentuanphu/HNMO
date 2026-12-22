// <copyright file="IOutlaw.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Somebody who can become an outlaw by killing players.
/// </summary>
public interface IOutlaw
{
    /// <summary>Gets a value indicating whether guards attack: from the first stage of a player killer on.</summary>
    bool IsOutlaw { get; }
}
