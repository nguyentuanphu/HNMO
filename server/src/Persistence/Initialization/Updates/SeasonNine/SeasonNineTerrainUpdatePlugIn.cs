// <copyright file="SeasonNineTerrainUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates.SeasonNine;

using System.Runtime.InteropServices;
using System.Security.Cryptography;
using HNMO.DataModel.Configuration;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Gives Blood Castle, Chaos Castle, Loren Market and Uruk Mountain the ground of the Season 9 client.
/// </summary>
/// <remarks>
/// The first three were seeded with the ground of Season 6.3, whose client leaves the area outside of these maps open.
/// The file of Uruk Mountain lacked its last two rows. Only the original terrain is replaced; a terrain which the host
/// changed is kept. Season 6.3 and Arena keep the ground of their own client.
/// </remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.SeasonNineTerrainUpdatePlugIn_Name), Description = nameof(PlugInResources.SeasonNineTerrainUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("6B0E4C57-93D1-4B7A-8E2F-51C7A9D3E864")]
public class SeasonNineTerrainUpdatePlugIn : SeasonNineUpdatePlugInBase
{
    /// <summary>
    /// The corrected maps, with the SHA-256 hash of the terrain which they were seeded with.
    /// </summary>
    private static readonly (short[] MapNumbers, string FileName, string OldSeedHash)[] Terrains =
    [
        ([11, 12, 13, 14, 15, 16, 17, 52], "S9_Terrain12.att", "CDB95539F59A1E367FDD798AAA536301F49E9125CBD293C72B165E49ADCE4748"),
        ([18, 19, 20, 21, 22, 23, 53], "S9_Terrain19.att", "CB038F3261F7A74D4AFFA6CBB59AF94CC828145C8D6CFA527BDE591A7B1413FF"),
        ([79], "S9_Terrain80.att", "6C1E5379CAA1F80FA98364A80C898E03FE47B9AE10817A1BB8FB61CB3D591DBB"),
        ([100, 101], "Terrain101.att", "69309A3B03541C61CCD0AAE2976E1AA6575EE50A1D1D95D6F4D0FD5B73F65595"),
    ];

    /// <summary>
    /// Initializes a new instance of the <see cref="SeasonNineTerrainUpdatePlugIn"/> class.
    /// </summary>
    public SeasonNineTerrainUpdatePlugIn()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="SeasonNineTerrainUpdatePlugIn"/> class with an explicit season check.
    /// </summary>
    /// <param name="isSeasonNine">Returns <c>true</c> when running in Season 9 mode.</param>
    internal SeasonNineTerrainUpdatePlugIn(Func<bool> isSeasonNine)
        : base(isSeasonNine)
    {
    }

    /// <inheritdoc />
    public override string Name => PlugInResources.SeasonNineTerrainUpdatePlugIn_Name;

    /// <inheritdoc />
    public override string Description => PlugInResources.SeasonNineTerrainUpdatePlugIn_Description;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 24, 1, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplySeasonNineAsync(IContext context, GameConfiguration gameConfiguration)
    {
        foreach (var (mapNumbers, fileName, oldSeedHash) in Terrains)
        {
            foreach (var map in gameConfiguration.Maps.Where(map => mapNumbers.Contains(map.Number)))
            {
                if (map.TerrainData is { } current
                    && Convert.ToHexString(SHA256.HashData(current)) == oldSeedHash
                    && TerrainUpdateHelper.ReadTerrainResource(fileName) is { } terrain)
                {
                    map.TerrainData = terrain;
                }
            }
        }

        return ValueTask.CompletedTask;
    }
}
