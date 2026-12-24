// <copyright file="SocketItemDropsUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// This update lets monsters drop socket items (owner's choice, 24 Dec 2026). The random and the excellent drop leave
/// them out on purpose, and no other drop group had them, so players could never find one. The group has its own row on
/// the item drop page, where the host can change the chance or set it to 0.
/// </summary>
[PlugIn]
[Display(Name = PlugInName, Description = PlugInDescription)]
[Guid("8E1B7C52-3F0A-4D6B-9A47-52C1E0D7F364")]
public class SocketItemDropsUpdatePlugIn : UpdatePlugInBase
{
    /// <summary>The plug-in name.</summary>
    internal const string PlugInName = "Socket items drop from monsters";

    /// <summary>The plug-in description.</summary>
    internal const string PlugInDescription = "Adds a drop group for socket items with a low chance to every map with the common excellent drop. The chance can be changed on the item drop page.";

    /// <summary>The number of the drop group, after the four common ones.</summary>
    internal const short GroupNumber = 5;

    /// <summary>The chance per kill, a tenth of the excellent drop.</summary>
    internal const double Chance = 0.0002;

    /// <summary>The lowest drop level of a socket item; below it, the group would only waste a drop.</summary>
    internal const byte MinimumMonsterLevel = 92;

    /// <inheritdoc />
    public override string Name => PlugInName;

    /// <inheritdoc />
    public override string Description => PlugInDescription;

    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>Adds the drop group, if there is no group for socket items yet.</summary>
    /// <param name="context">The context.</param>
    /// <param name="gameConfiguration">The game configuration.</param>
    internal static void Apply(IContext context, GameConfiguration gameConfiguration)
    {
        if (gameConfiguration.DropItemGroups.Any(g => g.ItemType == SpecialItemType.SocketItem)
            || !gameConfiguration.Items.Any(i => i.MaximumSockets > 0)
            || gameConfiguration.DropItemGroups.FirstOrDefault(g => g.GetId() == GuidHelper.CreateGuid<DropItemGroup>(3)) is not { } excellentGroup)
        {
            return;
        }

        var dropGroup = context.CreateNew<DropItemGroup>();
        dropGroup.SetGuid(GroupNumber);
        dropGroup.Description = LocalizedString.FromResource(() => DropGroupDescriptions.SocketItemsFromMonsters);
        dropGroup.Chance = Chance;
        dropGroup.MinimumMonsterLevel = MinimumMonsterLevel;
        dropGroup.ItemType = SpecialItemType.SocketItem;
        gameConfiguration.DropItemGroups.Add(dropGroup);
        foreach (var map in gameConfiguration.Maps.Where(m => m.DropItemGroups.Contains(excellentGroup)).ToList())
        {
            map.DropItemGroups.Add(dropGroup);
        }
    }

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        Apply(context, gameConfiguration);
        return ValueTask.CompletedTask;
    }
}
