// <copyright file="BoxOfKundunItemsUpdatePlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.Persistence.Initialization.Items;
using HNMO.Persistence.Initialization.Properties;

/// <summary>
/// Corrects two boxes of Kundun: +3 gives the Staff of Resurrection instead of the Thunder Staff (which is in +2),
/// and +4 doesn't give the four divine weapons of the archangel any more.
/// </summary>
/// <remarks>A box whose items the host changed is left alone.</remarks>
public abstract class BoxOfKundunItemsUpdatePlugInBase : UpdatePlugInBase
{
    private const byte BoxGroup = 14;

    private const short BoxNumber = 11;

    private const byte Plus3Level = 10;

    private const byte Plus4Level = 11;

    private static readonly (byte Group, short Number) ThunderStaff = (5, 3);

    private static readonly (byte Group, short Number) StaffOfResurrection = (5, 6);

    private static readonly (byte Group, short Number)[] DivineWeapons = [(0, 19), (2, 13), (4, 18), (5, 10)];

    private static readonly (byte Group, short Number)[] OldPlus3Items =
    [
        (0, 11), (0, 12), (0, 13), (0, 14), (0, 15), (0, 32), (1, 8), (2, 5), (2, 6), (2, 7), (2, 10), (3, 9),
        (4, 5), (4, 6), (4, 13), (4, 14), ThunderStaff, (5, 5), (5, 7), (5, 17), (5, 18),
        (6, 9), (6, 10), (6, 11), (6, 12), (6, 14), (13, 21), (13, 22), (13, 23), (13, 24), (13, 25), (13, 26), (13, 27), (13, 28),
    ];

    private static readonly short[] OldPlus3Sets = [9, 1, 3, 14, 15, 26, 42, 59];

    private static readonly (byte Group, short Number)[] OldPlus4Items =
    [
        (0, 16), (0, 17), (0, 18), (0, 33), (2, 11), (2, 12), (3, 10), (4, 16), (4, 17), (4, 19), (5, 8), (5, 9), (5, 19),
        (6, 13), (6, 15), (6, 16), .. DivineWeapons,
    ];

    private static readonly short[] OldPlus4Sets = [16, 17, 18, 19, 20, 27, 43, 60];

    /// <inheritdoc />
    public override string Name => PlugInResources.BoxOfKundunItemsUpdatePlugIn_Name;

    /// <inheritdoc />
    public override string Description => PlugInResources.BoxOfKundunItemsUpdatePlugIn_Description;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 25, 0, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        if (gameConfiguration.Items.FirstOrDefault(i => i.Group == BoxGroup && i.Number == BoxNumber) is not { } box)
        {
            return ValueTask.CompletedTask;
        }

        if (FindUnchanged(gameConfiguration, box, Plus3Level, OldPlus3Items, OldPlus3Sets) is { } plus3
            && Find(gameConfiguration, StaffOfResurrection) is { } staff)
        {
            Remove(plus3, ThunderStaff);
            plus3.PossibleItems.Add(staff);
        }

        if (FindUnchanged(gameConfiguration, box, Plus4Level, OldPlus4Items, OldPlus4Sets) is { } plus4)
        {
            foreach (var weapon in DivineWeapons)
            {
                Remove(plus4, weapon);
            }
        }

        return ValueTask.CompletedTask;
    }

    private static ItemDropItemGroup? FindUnchanged(GameConfiguration gameConfiguration, ItemDefinition box, byte level, (byte Group, short Number)[] items, short[] sets)
    {
        var expected = items
            .Concat(sets.SelectMany(set => new[] { ItemGroups.Helm, ItemGroups.Armor, ItemGroups.Pants, ItemGroups.Gloves, ItemGroups.Boots }.Select(part => ((byte)part, set))))
            .Where(key => Find(gameConfiguration, key) is not null)
            .ToHashSet();
        var groups = box.DropItems.Where(g => g.SourceItemLevel == level && g.PossibleItems.Count > 0).ToList();
        return groups.Count == 1 && expected.SetEquals(groups[0].PossibleItems.Select(i => (i.Group, i.Number))) ? groups[0] : null;
    }

    private static ItemDefinition? Find(GameConfiguration gameConfiguration, (byte Group, short Number) key)
        => gameConfiguration.Items.FirstOrDefault(i => i.Group == key.Group && i.Number == key.Number);

    private static void Remove(ItemDropItemGroup dropGroup, (byte Group, short Number) key)
    {
        if (dropGroup.PossibleItems.FirstOrDefault(i => i.Group == key.Group && i.Number == key.Number) is { } item)
        {
            dropGroup.PossibleItems.Remove(item);
        }
    }
}
