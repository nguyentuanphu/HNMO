// <copyright file="FixKarutanTerrainUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.Persistence.Initialization.VersionSeasonSix.Maps;
using HNMO.PlugIns;

/// <summary>
/// Moves the ground of Karutan 1 and 2 by one column, to where the game has it.
/// </summary>
/// <remarks>
/// The seeded terrain files had a header of two bytes instead of three, so every cell was one column off. Only that
/// original terrain is replaced; a terrain which the host changed is kept.
/// </remarks>
[PlugIn]
[Display(Name = nameof(Properties.PlugInResources.FixKarutanTerrainUpdatePlugIn_Name), Description = nameof(Properties.PlugInResources.FixKarutanTerrainUpdatePlugIn_Description), ResourceType = typeof(Properties.PlugInResources))]
[Guid("0AF0FA19-8C6D-4392-B125-0CA7D33028B3")]
public class FixKarutanTerrainUpdatePlugIn : UpdatePlugInBase
{
    private const int HeaderSize = 3;

    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;

    /// <inheritdoc />
    public override string Name => Properties.PlugInResources.FixKarutanTerrainUpdatePlugIn_Name;

    /// <inheritdoc />
    public override string Description => Properties.PlugInResources.FixKarutanTerrainUpdatePlugIn_Description;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 24, 0, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        foreach (var map in gameConfiguration.Maps.Where(map => map.Number is Karutan1.Number or Karutan2.Number))
        {
            var terrain = TerrainUpdateHelper.ReadTerrainResource($"Terrain{map.Number + 1}.att");
            if (terrain is not null && map.TerrainData is { } current && IsOldSeed(current, terrain))
            {
                map.TerrainData = terrain;
            }
        }

        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// The old files were the same cells after a header of two bytes, and two empty bytes at the end.
    /// </summary>
    private static bool IsOldSeed(ReadOnlySpan<byte> current, ReadOnlySpan<byte> corrected)
    {
        var cells = corrected[HeaderSize..];
        const int oldHeaderSize = HeaderSize - 1;
        return current.Length == oldHeaderSize + cells.Length + 2
            && current.Slice(oldHeaderSize, cells.Length).SequenceEqual(cells);
    }
}
