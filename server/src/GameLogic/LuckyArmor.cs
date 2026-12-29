// <copyright file="LuckyArmor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Configuration.Items;

/// <summary>
/// The lucky armors, which a player gets for a lucky item ticket. They take no other jewels than the
/// Jewel of Extension and the Jewel of Elevation, and they can't be repaired for zen.
/// </summary>
public static class LuckyArmor
{
    /// <summary>
    /// The first item number of the lucky helms, armors, pants, gloves and boots.
    /// </summary>
    public const short FirstNumber = 62;

    /// <summary>
    /// The last item number of the lucky helms, armors, pants, gloves and boots.
    /// </summary>
    public const short LastNumber = 72;

    /// <summary>
    /// Determines whether the item definition is a lucky armor.
    /// </summary>
    /// <param name="definition">The item definition.</param>
    /// <returns><c>true</c>, if the item definition is a lucky armor.</returns>
    public static bool IsLuckyArmor(this ItemDefinition definition) =>
        definition.Group is >= 7 and <= 11 && definition.Number is >= FirstNumber and <= LastNumber;
}
