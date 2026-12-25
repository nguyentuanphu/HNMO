// <copyright file="CherryBlossomPlayBoxUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.Interfaces;
using HNMO.Persistence.Initialization.Properties;
using HNMO.PlugIns;

/// <summary>
/// The Cherry Blossom Play-Box gives an item in 10 % of the cases, else 30,000 Zen, instead of always one of its four items
/// with equal chances. Of the items, 45 % are the Golden Cherry Blossom Branch (owner, 25 Dec 2026).
/// </summary>
/// <remarks>
/// It runs on new databases, too, so both have the same content, and only replaces the content of the initial data: a box
/// which the host changed stays. The host can change all of it at the drops of the item.
/// Classic has no twin: the box isn't part of version 0.97d.
/// </remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.CherryBlossomPlayBoxUpdatePlugIn_Name), Description = nameof(PlugInResources.CherryBlossomPlayBoxUpdatePlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("5F92C7B4-0E6D-4A13-B8D5-93A1E4F0276C")]
public class CherryBlossomPlayBoxUpdatePlugIn : UpdatePlugInBase
{
    private const int Zen = 30_000;

    /// <summary>The items of group 14 with their chance per box: 10 % for all, of which 30, 10, 15 and 45 %.</summary>
    private static readonly (short Number, double Chance)[] Contents = [(85, 0.03), (86, 0.01), (87, 0.015), (90, 0.045)];

    /// <inheritdoc />
    public override string Name => PlugInResources.CherryBlossomPlayBoxUpdatePlugIn_Name;

    /// <inheritdoc />
    public override string Description => PlugInResources.CherryBlossomPlayBoxUpdatePlugIn_Description;

    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override bool RunsOnNewDatabase => true;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 12, 25, 4, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    protected override ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
    {
        if (gameConfiguration.Items.FirstOrDefault(i => i is { Group: 14, Number: 84 }) is not { DropItems.Count: 1 } box
            || box.DropItems.Single() is not { ItemType: SpecialItemType.RandomItem, SourceItemLevel: 0, Chance: 1 } old
            || !old.PossibleItems.Select(i => (i.Group, i.Number)).Order().SequenceEqual(Contents.Select(c => ((byte)14, c.Number))))
        {
            return ValueTask.CompletedTask;
        }

        // The old group stays for the first item. The Zen comes last, for what the chances of the items leave.
        var items = old.PossibleItems.ToDictionary(i => i.Number);
        old.PossibleItems.ToList().ForEach(i => old.PossibleItems.Remove(i));
        foreach (var (number, chance) in Contents)
        {
            var group = number == Contents[0].Number ? old : AddGroup(context, box, SpecialItemType.RandomItem);
            group.Chance = chance;
            group.Description = items[number].Name;
            group.PossibleItems.Add(items[number]);
        }

        var money = AddGroup(context, box, SpecialItemType.Money);
        money.Chance = 1;
        money.MoneyAmount = Zen;
        money.Description = LocalizedString.FromResource(() => ItemDropDescriptions.CherryBlossomPlayBoxMoney);
        return ValueTask.CompletedTask;
    }

    private static ItemDropItemGroup AddGroup(IContext context, ItemDefinition box, SpecialItemType itemType)
    {
        var group = context.CreateNew<ItemDropItemGroup>();
        group.ItemType = itemType;
        group.DropEffect = ItemDropEffect.Swirl;
        box.DropItems.Add(group);
        return group;
    }
}
