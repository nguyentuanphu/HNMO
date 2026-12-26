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
[Display(Name = nameof(PlugInResources.ClassicFruitLevelTableUpdatePlugIn_Name), Description = nameof(PlugInResources.ClassicFruitLevelTableUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("5B0E3C1A-9F6D-4E27-8D43-2C7A61F0B597")]
public class ClassicFruitLevelTableUpdatePlugIn : UpdatePlugInBase
{
    /// <inheritdoc />
    public override string Name => PlugInResources.ClassicFruitLevelTableUpdatePlugIn_Name;

    /// <inheritdoc />
    public override string Description => PlugInResources.ClassicFruitLevelTableUpdatePlugIn_Description;

    /// <inheritdoc />
    public override string DataInitializationKey => Version097d.DataInitialization.Id;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 23, 7, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        FixChaosMixesPlugInSeason6.ApplyFruitCraftingUpdate(context, gameConfiguration);
        return ValueTask.CompletedTask;
    }
}
