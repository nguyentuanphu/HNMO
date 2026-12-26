// <copyright file="IHasHostComputerOrigin.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Interface for players of whom the server can tell whether they sit at the host computer.
/// </summary>
/// <remarks>
/// A connection from this computer alone does not say that: behind a tunnel, a reverse proxy or a relay on this computer
/// every player looks local. Anything that isn't known for sure counts as another computer.
/// </remarks>
public interface IHasHostComputerOrigin
{
    /// <summary>
    /// Gets a value indicating whether the player is known to sit at the host computer.
    /// </summary>
    bool IsOnHostComputer { get; }
}
