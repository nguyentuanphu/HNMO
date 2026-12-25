// <copyright file="TerrainFiles.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization;

/// <summary>Finds the file with the terrain of a map.</summary>
/// <param name="read">Reads a file by its name; <c>null</c> if there is none.</param>
public class TerrainFiles(Func<string, byte[]?> read)
{
    /// <summary>The longest terrain which is read. The rest of a longer file is left out.</summary>
    public const int MaximumLength = 3 * ushort.MaxValue;

    private const int Attempts = 10;

    /// <summary>Gets the terrain of a map.</summary>
    /// <param name="mapNumber">The number of the map. The numbers of the files are one higher.</param>
    /// <param name="mapName">The name of the map. If it ends with a digit, such as "Blood Castle 3", the map can share the file of an earlier one.</param>
    /// <param name="prefix">What stands before the name of the file, for versions with own files.</param>
    /// <param name="discriminator">Tells maps with the same number apart.</param>
    /// <returns>The terrain; <c>null</c> if there is no file.</returns>
    public byte[]? Find(short mapNumber, string mapName, string prefix = "", int discriminator = 0)
    {
        var isOneOfSeveral = mapName.Length > 0 && char.IsAsciiDigit(mapName[^1]);
        var first = mapNumber + 1;
        var last = isOneOfSeveral ? Math.Max(1, first - Attempts) : first;
        for (var number = first; number >= last; number--)
        {
            var name = $"{prefix}Terrain{number}";
            var terrain = (discriminator > 0 ? read($"{name}_{discriminator}.att") : null) ?? read($"{name}.att");
            if (terrain is not null)
            {
                return terrain.Length > MaximumLength ? terrain[..MaximumLength] : terrain;
            }
        }

        return null;
    }
}
