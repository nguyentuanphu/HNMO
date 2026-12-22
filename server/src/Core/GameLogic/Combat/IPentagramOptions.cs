// <copyright file="IPentagramOptions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The options of all Errtels in a worn pentagram.
/// </summary>
public interface IPentagramOptions
{
    /// <summary>Adds up the values of an option.</summary>
    /// <param name="optionIndex">The index of the option.</param>
    /// <returns>The sum; 0 if no Errtel has the option.</returns>
    int GetSum(int optionIndex);
}
