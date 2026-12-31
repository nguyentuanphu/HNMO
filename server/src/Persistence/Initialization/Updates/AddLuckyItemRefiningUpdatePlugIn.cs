// <copyright file="AddLuckyItemRefiningUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.Persistence.Initialization.VersionSeasonSix.Items;
using HNMO.PlugIns;

/// <summary>
/// This update lets David in Elveland refine a lucky armor to a jewel of extension or a jewel of elevation.
/// </summary>
[PlugIn]
[Display(Name = nameof(Properties.PlugInResources.AddLuckyItemRefiningUpdatePlugIn_Name), Description = nameof(Properties.PlugInResources.AddLuckyItemRefiningUpdatePlugIn_Description), ResourceType = typeof(Properties.PlugInResources))]
[Guid("8A6F3D51-2E7C-4B19-A0D4-F75C1E92B863")]
public class AddLuckyItemRefiningUpdatePlugIn : UpdatePlugInBase
{
    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;

    /// <inheritdoc />
    public override string Name => Properties.PlugInResources.AddLuckyItemRefiningUpdatePlugIn_Name;

    /// <inheritdoc />
    public override string Description => Properties.PlugInResources.AddLuckyItemRefiningUpdatePlugIn_Description;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 27, 0, 30, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    public override IEnumerable<UpdateDependency> DependsOn => [typeof(AddLuckyItemsUpdatePlugIn).GUID];

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        // A host who took the lucky items or the window away keeps it that way.
        if (gameConfiguration.Monsters.FirstOrDefault(m => m.NpcWindow == NpcWindow.CombineLuckyItem) is { } david
            && david.ItemCraftings.All(c => c.Number != LuckyItems.RefiningCraftingNumber)
            && gameConfiguration.Items.Any(LuckyItems.IsLuckyArmor)
            && gameConfiguration.Items.Count(item => item is { Group: 14, Number: 160 or 161 }) == 2)
        {
            david.ItemCraftings.Add(new LuckyItems(context, gameConfiguration).CreateRefiningCrafting());
        }

        return ValueTask.CompletedTask;
    }
}
