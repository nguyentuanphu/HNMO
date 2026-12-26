// <copyright file="SeasonNineDeathKingUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates.SeasonNine;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// Adds the Death King (55) to existing Season 9 databases: the Skeleton King Invasion announced it, but it never came,
/// because it wasn't in the data. A monster 55 which a host made stays as it is.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.SeasonNineDeathKingUpdatePlugIn_Name), Description = nameof(PlugInResources.SeasonNineDeathKingUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("6C0D2B7E-4F35-4A19-9E8C-71B5A3D2F046")]
public class SeasonNineDeathKingUpdatePlugIn : SeasonNineUpdatePlugInBase
{
    /// <summary>Initializes a new instance of the <see cref="SeasonNineDeathKingUpdatePlugIn"/> class.</summary>
    public SeasonNineDeathKingUpdatePlugIn()
    {
    }

    /// <summary>Initializes a new instance of the <see cref="SeasonNineDeathKingUpdatePlugIn"/> class with an explicit season check.</summary>
    /// <param name="isSeasonNine">Returns <c>true</c> when running in Season 9 mode.</param>
    internal SeasonNineDeathKingUpdatePlugIn(Func<bool> isSeasonNine)
        : base(isSeasonNine)
    {
    }

    /// <inheritdoc />
    public override string Name => PlugInResources.SeasonNineDeathKingUpdatePlugIn_Name;

    /// <inheritdoc />
    public override string Description => PlugInResources.SeasonNineDeathKingUpdatePlugIn_Description;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 26, 0, 30, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplySeasonNineAsync(IContext context, GameConfiguration gameConfiguration)
    {
        if (gameConfiguration.Monsters.All(monster => monster.Number != SeasonNineMonstersCatalog.DeathKingNumber))
        {
            var spec = SeasonNineMonstersCatalog.All.First(monster => monster.Number == SeasonNineMonstersCatalog.DeathKingNumber);
            gameConfiguration.Monsters.Add(SeasonNineMonstersUpdatePlugIn.CreateMonster(context, gameConfiguration, spec));
        }

        return ValueTask.CompletedTask;
    }
}
