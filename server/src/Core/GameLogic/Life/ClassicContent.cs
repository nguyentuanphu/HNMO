// <copyright file="ClassicContent.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The classes and maps which exist in the Classic realm.
/// </summary>
public static class ClassicContent
{
    private const int LastMap = 16;
    private const int LimitedMap = 9;
    private const int LastLimitedVariant = 4;

    /// <summary>Determines whether a character class exists: the first two jobs of three families, and the magic gladiator.</summary>
    /// <param name="classNumber">The number of the class.</param>
    /// <returns><c>true</c> if it does.</returns>
    public static bool IsClassAllowed(int classNumber) => classNumber is 0 or 2 or 4 or 6 or 8 or 10 or 12;

    /// <summary>Determines whether a map exists.</summary>
    /// <param name="mapNumber">The number of the map.</param>
    /// <param name="variant">The second number of the map. Map 9 exists only with 1 to 4.</param>
    /// <returns><c>true</c> if it does.</returns>
    public static bool IsMapAllowed(int mapNumber, int variant)
        => mapNumber is >= 0 and <= LastMap && (mapNumber != LimitedMap || variant is >= 1 and <= LastLimitedVariant);
}
