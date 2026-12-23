// <copyright file="ClassicFruitLevelTableUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.PlugIns;

/// <summary>
/// Gives the fruit crafting of existing Classic 0.97d databases its fruit level table, like
/// <see cref="FixChaosMixesPlugInSeason6"/> does for Season 6.
/// </summary>
/// <remarks>
/// The levels of the fruits were fixed in the code of the crafting handler before. Without the table, every fruit of an
/// existing Classic database would have the level 0.
/// </remarks>
[PlugIn]
[Display(Name = PlugInName, Description = PlugInDescription)]
[Guid("5B0E3C1A-9F6D-4E27-8D43-2C7A61F0B597")]
public class ClassicFruitLevelTableUpdatePlugIn : UpdatePlugInBase
{
    /// <summary>The plug-in name.</summary>
    internal const string PlugInName = "Classic 0.97d: fruit level table";

    /// <summary>The plug-in description.</summary>
    internal const string PlugInDescription = "Moves the chances of the fruit levels (0 to 4) of the fruit crafting from the code into a table which can be changed in the admin panel. The chances stay the same.";

    /// <inheritdoc />
    public override string Name => PlugInName;

    /// <inheritdoc />
    public override string Description => PlugInDescription;

    /// <inheritdoc />
    public override string DataInitializationKey => Version097d.DataInitialization.Id;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 23, 7, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        if (gameConfiguration.Monsters.FirstOrDefault(m => m.NpcWindow == NpcWindow.ChaosMachine) is { } chaosGoblin)
        {
            FixChaosMixesPlugInSeason6.ApplyFruitCraftingUpdate(context, gameConfiguration, chaosGoblin.ItemCraftings);
        }

        return ValueTask.CompletedTask;
    }
}
