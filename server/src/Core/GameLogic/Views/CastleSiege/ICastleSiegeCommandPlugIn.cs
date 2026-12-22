// <copyright file="ICastleSiegeCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.CastleSiege;

/// <summary>
/// Shows commands of guild masters.
/// </summary>
public interface ICastleSiegeCommandPlugIn : IViewPlugIn
{
    /// <summary>Shows a command on the map.</summary>
    /// <param name="team">The number of the team.</param>
    /// <param name="positionX">The x-coordinate.</param>
    /// <param name="positionY">The y-coordinate.</param>
    /// <param name="command">The command.</param>
    /// <returns>The task.</returns>
    ValueTask ShowGuildCommandAsync(byte team, byte positionX, byte positionY, CastleSiegeCommandType command);
}
