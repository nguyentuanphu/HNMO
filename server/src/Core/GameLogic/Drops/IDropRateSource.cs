// <copyright file="IDropRateSource.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>Knows the current multipliers of drops, which events and the settings of the server change.</summary>
public interface IDropRateSource
{
    /// <summary>Gets the multipliers on a map.</summary>
    /// <param name="map">The map.</param>
    /// <returns>The multipliers.</returns>
    DropRates GetRates(GameMap map);

    /// <summary>Gets the money table of a map.</summary>
    /// <param name="map">The map.</param>
    /// <returns>The entry; <c>null</c> if the money comes from the experience.</returns>
    ZenTableEntry? GetZenTable(GameMap map);
}
