// <copyright file="IKillMoney.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>Decides from which experience the money of a kill is derived.</summary>
public interface IKillMoney
{
    /// <summary>Gets the experience for the money, so that a server with a high rate doesn't drop more money.</summary>
    /// <param name="gainedExperience">The experience of all who gained some.</param>
    /// <param name="serverRate">The experience rate of the server.</param>
    /// <returns>The experience.</returns>
    long GetExperienceForMoney(long gainedExperience, float serverRate);
}
