// <copyright file="SeasonNineTerrainUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates.SeasonNine;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Gives the maps the ground of the Season 9 client.
/// </summary>
/// <remarks>
/// The maps which both seasons have were seeded with the ground of Season 6.3 (the <c>S9_</c> files replace it), and the
/// files of the Season 9 maps lacked their last two rows. Only the original terrain is replaced; a terrain which the host
/// changed is kept. The gates and monsters which stand in a wall of the new ground move with it, unless the host moved
/// them already. Valley of Loren, Crywolf and the Kanturu event are left out: they open and close by files of their own.
/// Season 6.3, Arena and Classic keep the ground of their own client.
/// </remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.SeasonNineTerrainUpdatePlugIn_Name), Description = nameof(PlugInResources.SeasonNineTerrainUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("6B0E4C57-93D1-4B7A-8E2F-51C7A9D3E864")]
public class SeasonNineTerrainUpdatePlugIn : SeasonNineUpdatePlugInBase
{
    private const string SeasonNinePrefix = "S9_";

    /// <summary>
    /// The corrected maps, with the SHA-256 hash of the terrain which they were seeded with.
    /// </summary>
    private static readonly (short[] MapNumbers, string FileName, string OldSeedHash)[] Terrains =
    [
        ([11, 12, 13, 14, 15, 16, 17, 52], "S9_Terrain12.att", "CDB95539F59A1E367FDD798AAA536301F49E9125CBD293C72B165E49ADCE4748"),
        ([18, 19, 20, 21, 22, 23, 53], "S9_Terrain19.att", "CB038F3261F7A74D4AFFA6CBB59AF94CC828145C8D6CFA527BDE591A7B1413FF"),
        ([0], "S9_Terrain1.att", "89527D3955CAF0484AEF15D7D4139387436F436B26324CF78600FE6D4623C42C"),
        ([1], "S9_Terrain2.att", "BADCF2270790F4BC351B68592C54AE89D36D91AE16661DC963CD7991DA144913"),
        ([2], "S9_Terrain3.att", "47863814BCE3059DF96552B85417BD3EC91027A50A099AC3F3687866FDE05F2B"),
        ([3], "S9_Terrain4.att", "362C93E110F92DCAC7E0BB34269BF015F70C5441B12039058C50C2F47EE493A9"),
        ([4], "S9_Terrain5.att", "0459858EAD7D775A4982009EE2A3D2B1F2E56EED8A6F2D67DD31CD8CC0ECC688"),
        ([6], "S9_Terrain7.att", "1C2FAE9740BEA4B11463DC83034679A09617D6F6BCC4814C57C90785343F996F"),
        ([7], "S9_Terrain8.att", "141B04F6D168AF90621B3EDDFFF6B1D222D39EDD3DFF034CBA51175F3501B65C"),
        ([8], "S9_Terrain9.att", "AFAF3BECE437DAD430A13F5A1B60D97F76AF4C01FA8B20E1EB02E45D79DC82B5"),
        ([10], "Terrain11.att", "EE3657579F17F132681A478A1D30575121B0EABFBB94847B7A87235587C183D9"),
        ([24, 25, 26, 27, 28, 29, 36], "S9_Terrain25.att", "970F6B831FC30AC315475468867991EB6138F499D9C9C51729A506FCD9AF0071"),
        ([31], "S9_Terrain32.att", "F8095CEB3B67D5512330473D48A2796240C3DA0E35346EF7B328F27617F3150E"),
        ([33], "S9_Terrain34.att", "2797B053B55E86A1751B8B65B2E1E32CF80CAB724E6DF2CC045A4024B7A253DC"),
        ([37], "S9_Terrain38.att", "98CDC2F6DE9D0261FAE25B9E0E69BF94304C58D693A5B8762DD0E758671B94A9"),
        ([38], "S9_Terrain39.att", "6795E33A774FA631A1F8D1D3968B27AC7B1B17CA77F32C3D31367D2CD1788FDD"),
        ([40], "S9_Terrain41.att", "14F320473CA31C5797B20DF2E4F3EE032B587DD35A789E0B713FE2D532061B7C"),
        ([41], "S9_Terrain42.att", "6925392F6E90C4F34ECE9C12FEAA7FF8734D80DB579B6847956C296C77AAA7A3"),
        ([42], "S9_Terrain43.att", "843543B1DE427149CFB29B661CE9894F042D46FBDC769C39570AE8170AD0DCEC"),
        ([51], "S9_Terrain52.att", "1E9499406DBB232FF505597A50AF543EC8F797B588A946954319C5347E97C938"),
        ([56], "S9_Terrain57.att", "45C213B03D0BC97757BF5719041E29A61F89722C78F1312F887E6CB469E32A17"),
        ([57], "S9_Terrain58.att", "FDADEB930A8F87EBBF37122B6E0AC38665368AAA5DADC60A1FDAC7AED88BA11C"),
        ([58], "S9_Terrain59.att", "26D2AE53DFC0DDD99C77345D121379571EED2565A58188FCC9BA1733EDF3335A"),
        ([63], "S9_Terrain64.att", "DDD1E02E452DCC38477BDDB0D7C1901B9886DF26E27A5540100A0EFE9D71827D"),
        ([79], "S9_Terrain80.att", "6C1E5379CAA1F80FA98364A80C898E03FE47B9AE10817A1BB8FB61CB3D591DBB"),
        ([91, 92], "Terrain92.att", "7E5AEF7A9B8B5CA9637FE1B66D950B10E19F720B2F4DC27CDAE3F9B3731E6B4E"),
        ([95, 96], "Terrain96.att", "1E9D2273B5DA8FEC17ECF1C44B0CBFD7717D3BD4470001FFD6EC9287FF5CD383"),
        ([98, 99], "Terrain99.att", "BFE359082CAFCDCE93C58C9B4302106F115F67CAE78E1D7E39EBE29A07931B0F"),
        ([100, 101], "Terrain101.att", "69309A3B03541C61CCD0AAE2976E1AA6575EE50A1D1D95D6F4D0FD5B73F65595"),
        ([102], "Terrain103.att", "5A1EFB08AD1BC4033CDBDECD54BEC7607E866ABB76569B7C2C10C15FB7A78A78"),
    ];

    /// <summary>
    /// The gates which the Season 9 client has at another place, as in its own gate file.
    /// </summary>
    private static readonly (short MapNumber, bool IsEntrance, Area Old, Area New)[] Gates =
    [
        (2, false, new(2, 246, 3, 247), new(5, 244, 7, 246)), // from Lost Tower
        (2, true, new(2, 248, 3, 249), new(4, 247, 5, 248)), // to Lost Tower
        (2, true, new(52, 92, 54, 92), new(52, 90, 54, 91)), // to Raklion
        (3, false, new(148, 5, 155, 6), new(150, 9, 153, 10)), // from Lorencia
        (3, true, new(148, 3, 155, 4), new(150, 6, 153, 7)), // to Lorencia
        (6, false, new(101, 115, 103, 117), new(72, 140, 73, 181)), // warp to the Stadium
        (6, false, new(101, 115, 101, 115), new(59, 153, 59, 153)),
        (6, false, new(101, 114, 101, 114), new(59, 164, 59, 165)),
    ];

    /// <summary>
    /// The monsters which would stand in a wall, and the closest open place.
    /// </summary>
    private static readonly (short MapNumber, short MonsterNumber, byte OldX, byte OldY, byte NewX, byte NewY)[] Spawns =
    [
        (1, 9, 18, 23, 18, 19),
        (1, 9, 18, 29, 22, 29),
        (1, 11, 46, 146, 43, 148),
        (1, 13, 247, 87, 247, 86),
        (1, 14, 120, 232, 120, 227),
        (1, 16, 115, 7, 115, 6),
        (37, 351, 69, 238, 69, 237),
        (37, 353, 225, 86, 226, 86),
        (56, 557, 121, 21, 123, 21),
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
    /// <remarks>Version 2 (25 Dec 2026): the maps which both seasons have, and the last two rows of the Season 9 maps.</remarks>
    public override int Version => 2;

    /// <inheritdoc />
    public override DateTime UpdatedAt => new(2026, 12, 25, 12, 2, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplySeasonNineAsync(IContext context, GameConfiguration gameConfiguration)
    {
        foreach (var (mapNumbers, fileName, oldSeedHash) in Terrains)
        {
            foreach (var map in gameConfiguration.Maps.Where(map => mapNumbers.Contains(map.Number)))
            {
                // A new database, or one which got the Season 6 update first, has the current ground of Season 6.3.
                var seasonSixFile = fileName.Replace(SeasonNinePrefix, string.Empty, StringComparison.Ordinal);
                if ((MapGrounds.HasHash(map.TerrainData, oldSeedHash) || HasGroundOf(map, seasonSixFile))
                    && TerrainUpdateHelper.ReadTerrainResource(fileName) is { } terrain)
                {
                    map.TerrainData = terrain;
                    MoveGatesAndSpawns(map);
                }
            }
        }

        return ValueTask.CompletedTask;
    }

    private static bool HasGroundOf(GameMapDefinition map, string fileName)
        => map.TerrainData is { } current
           && TerrainUpdateHelper.ReadTerrainResource(fileName) is { } terrain
           && current.AsSpan().SequenceEqual(terrain);

    private static void MoveGatesAndSpawns(GameMapDefinition map)
    {
        foreach (var (_, isEntrance, old, target) in Gates.Where(gate => gate.MapNumber == map.Number))
        {
            var gates = isEntrance ? map.EnterGates.Cast<Gate>() : map.ExitGates;
            foreach (var gate in gates.Where(gate => new Area(gate.X1, gate.Y1, gate.X2, gate.Y2) == old).ToList())
            {
                (gate.X1, gate.Y1, gate.X2, gate.Y2) = target;
            }
        }

        foreach (var (_, monsterNumber, oldX, oldY, newX, newY) in Spawns.Where(spawn => spawn.MapNumber == map.Number))
        {
            foreach (var spawn in map.MonsterSpawns.Where(spawn => spawn.MonsterDefinition?.Number == monsterNumber
                         && spawn.X1 == oldX && spawn.X2 == oldX && spawn.Y1 == oldY && spawn.Y2 == oldY))
            {
                spawn.X1 = spawn.X2 = newX;
                spawn.Y1 = spawn.Y2 = newY;
            }
        }
    }

    private readonly record struct Area(byte X1, byte Y1, byte X2, byte Y2);
}
