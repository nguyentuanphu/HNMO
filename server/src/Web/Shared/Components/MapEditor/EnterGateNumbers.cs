// <copyright file="EnterGateNumbers.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components.MapEditor;

using HNMO.DataModel.Configuration;

/// <summary>Numbers for entrance gates which a host adds.</summary>
public static class EnterGateNumbers
{
    /// <summary>The numbers of the game's own gate table end below it; some of them have rules of their own (Atlans, Icarus).</summary>
    public const short FirstOwnNumber = 512;

    /// <summary>
    /// Gets a number which no gate of the map uses. The server finds a gate by map and number, and 0 means the teleport skill.
    /// </summary>
    /// <param name="map">The map which gets the gate.</param>
    /// <returns>The free number.</returns>
    public static short Next(GameMapDefinition map)
    {
        var used = map.EnterGates.Select(gate => gate.Number).ToHashSet();
        var number = FirstOwnNumber;
        while (used.Contains(number))
        {
            number++;
        }

        return number;
    }
}
