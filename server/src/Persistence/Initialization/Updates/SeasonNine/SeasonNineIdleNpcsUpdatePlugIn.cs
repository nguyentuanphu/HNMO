// <copyright file="SeasonNineIdleNpcsUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates.SeasonNine;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Season 9: takes Deruvish (Acheron) and Ellin (Loren Market) off their maps, because there is nothing to do with them yet;
/// talking to them only told that it isn't implemented. The NPCs themselves stay, so a spawn area brings them back.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.SeasonNineIdleNpcsUpdatePlugIn_Name), Description = nameof(PlugInResources.SeasonNineIdleNpcsUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("A94C6E21-0B7F-4D58-9A3E-C5F1D27B8E60")]
public class SeasonNineIdleNpcsUpdatePlugIn : SeasonNineUpdatePlugInBase
{
    private static readonly (short MapNumber, short NpcNumber, byte X, byte Y)[] IdleNpcs =
    [
        (91, 581, 29, 210),
        (79, 669, 113, 132),
        (79, 643, 113, 127),
        (79, 643, 113, 132),
        (79, 643, 113, 119),
    ];

    /// <summary>
    /// Initializes a new instance of the <see cref="SeasonNineIdleNpcsUpdatePlugIn"/> class.
    /// </summary>
    public SeasonNineIdleNpcsUpdatePlugIn()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="SeasonNineIdleNpcsUpdatePlugIn"/> class with an explicit season check.
    /// </summary>
    /// <param name="isSeasonNine">Returns <c>true</c> when running in Season 9 mode.</param>
    internal SeasonNineIdleNpcsUpdatePlugIn(Func<bool> isSeasonNine)
        : base(isSeasonNine)
    {
    }

    /// <inheritdoc />
    public override string Name => PlugInResources.SeasonNineIdleNpcsUpdatePlugIn_Name;

    /// <inheritdoc />
    public override string Description => PlugInResources.SeasonNineIdleNpcsUpdatePlugIn_Description;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 24, 23, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    public override int Version => 2;

    /// <inheritdoc />
    public override DateTime UpdatedAt => new(2026, 12, 25, 17, 45, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    /// <remarks>An NPC which the host moved, or gave a window, a shop or quests, stays.</remarks>
    protected override async ValueTask ApplySeasonNineAsync(IContext context, GameConfiguration gameConfiguration)
    {
        foreach (var (mapNumber, npcNumber, x, y) in IdleNpcs)
        {
            foreach (var map in gameConfiguration.Maps.Where(m => m.Number == mapNumber))
            {
                var areas = map.MonsterSpawns
                    .Where(s => s.X1 == x && s.X2 == x && s.Y1 == y && s.Y2 == y
                        && s.MonsterDefinition is { NpcWindow: NpcWindow.Undefined, MerchantStore: null } npc
                        && npc.Number == npcNumber
                        && npc.Quests.Count == 0)
                    .ToList();
                foreach (var area in areas)
                {
                    map.MonsterSpawns.Remove(area);
                    await context.DeleteAsync(area).ConfigureAwait(false);
                }
            }
        }
    }
}
