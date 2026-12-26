// <copyright file="MapGrounds.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Security.Cryptography;
using HNMO.DataModel.Configuration;

/// <summary>
/// The grounds of the Season 6.3 client, which Season 6.3, Arena and Classic use, for existing databases.
/// </summary>
internal static class MapGrounds
{
    /// <summary>
    /// The corrected maps, with the SHA-256 hash of the terrain which they were seeded with.
    /// </summary>
    private static readonly (short[] MapNumbers, string FileName, string OldSeedHash)[] Terrains =
    [
        ([0], "Terrain1.att", "89527D3955CAF0484AEF15D7D4139387436F436B26324CF78600FE6D4623C42C"),
        ([2], "Terrain3.att", "47863814BCE3059DF96552B85417BD3EC91027A50A099AC3F3687866FDE05F2B"),
        ([4], "Terrain5.att", "0459858EAD7D775A4982009EE2A3D2B1F2E56EED8A6F2D67DD31CD8CC0ECC688"),
        ([7], "Terrain8.att", "141B04F6D168AF90621B3EDDFFF6B1D222D39EDD3DFF034CBA51175F3501B65C"),
        ([8], "Terrain9.att", "AFAF3BECE437DAD430A13F5A1B60D97F76AF4C01FA8B20E1EB02E45D79DC82B5"),
        ([10], "Terrain11.att", "EE3657579F17F132681A478A1D30575121B0EABFBB94847B7A87235587C183D9"),
        ([24, 25, 26, 27, 28, 29, 36], "Terrain25.att", "970F6B831FC30AC315475468867991EB6138F499D9C9C51729A506FCD9AF0071"),
        ([31], "Terrain32.att", "F8095CEB3B67D5512330473D48A2796240C3DA0E35346EF7B328F27617F3150E"),
        ([38], "Terrain39.att", "6795E33A774FA631A1F8D1D3968B27AC7B1B17CA77F32C3D31367D2CD1788FDD"),
        ([40], "Terrain41.att", "14F320473CA31C5797B20DF2E4F3EE032B587DD35A789E0B713FE2D532061B7C"),
        ([41], "Terrain42.att", "6925392F6E90C4F34ECE9C12FEAA7FF8734D80DB579B6847956C296C77AAA7A3"),
        ([42], "Terrain43.att", "843543B1DE427149CFB29B661CE9894F042D46FBDC769C39570AE8170AD0DCEC"),
        ([51], "Terrain52.att", "1E9499406DBB232FF505597A50AF543EC8F797B588A946954319C5347E97C938"),
        ([58], "Terrain59.att", "26D2AE53DFC0DDD99C77345D121379571EED2565A58188FCC9BA1733EDF3335A"),
    ];

    /// <summary>
    /// Gives the maps the ground of the client. Only the original terrain is replaced; one which the host changed is kept.
    /// </summary>
    /// <param name="gameConfiguration">The game configuration.</param>
    public static void Apply(GameConfiguration gameConfiguration)
    {
        foreach (var (mapNumbers, fileName, oldSeedHash) in Terrains)
        {
            foreach (var map in gameConfiguration.Maps.Where(map => mapNumbers.Contains(map.Number)))
            {
                if (HasHash(map.TerrainData, oldSeedHash) && TerrainUpdateHelper.ReadTerrainResource(fileName) is { } terrain)
                {
                    map.TerrainData = terrain;
                }
            }
        }
    }

    /// <summary>
    /// Determines whether the terrain has the given SHA-256 hash.
    /// </summary>
    /// <param name="terrain">The terrain data.</param>
    /// <param name="hash">The hash in upper case hexadecimal digits.</param>
    /// <returns><see langword="true"/> if it's the same terrain.</returns>
    public static bool HasHash(byte[]? terrain, string hash)
        => terrain is not null && Convert.ToHexString(SHA256.HashData(terrain)) == hash;
}
