// <copyright file="TestItems.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.RemoteView;

using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Makes items whose definitions have every option which a test needs.</summary>
internal sealed class TestItems : IDisposable
{
    /// <summary>Initializes a new instance of the <see cref="TestItems"/> class.</summary>
    public TestItems() => this.Context = new InMemoryPersistenceContextProvider().CreateNewContext();

    /// <summary>Gets the configuration.</summary>
    public Model.GameConfiguration Configuration { get; } = new() { Id = Guid.NewGuid() };

    /// <summary>Gets where the items are made.</summary>
    public IContext Context { get; }

    /// <summary>Makes the definition of an item the one of wings.</summary>
    /// <param name="item">The item.</param>
    public static void MakeWing(Item item)
    {
        var definition = item.Definition!;
        (definition.Width, definition.Height, definition.MaximumItemLevel, definition.Durability) = (3, 3, 15, 200);
        var slot = new Model.ItemSlotType { Id = Guid.NewGuid() };
        slot.ItemSlots.Add(7);
        definition.ItemSlot = slot;
    }

    /// <summary>Gives an option to an item.</summary>
    /// <param name="item">The item.</param>
    /// <param name="type">The type.</param>
    /// <param name="number">The number.</param>
    /// <param name="level">The level.</param>
    /// <param name="element">The element of a sphere.</param>
    /// <param name="index">The number of the socket.</param>
    /// <param name="isFixed">If set to <c>true</c>, the option has no levels.</param>
    public static void Add(Item item, ItemOptionType type, int number = 0, int level = 0, int element = 0, int index = 0, bool isFixed = false)
    {
        var options = item.Definition!.PossibleItemOptions.First().PossibleOptions;
        if (options.FirstOrDefault(x => x.OptionType == type && x.Number == number && x.SubOptionType == element) is not { } option)
        {
            option = new Model.IncreasableItemOption { Id = Guid.NewGuid(), OptionType = type, Number = number, SubOptionType = element };
            if (!isFixed)
            {
                option.LevelDependentOptions.Add(new Model.ItemOptionOfLevel { Id = Guid.NewGuid(), Level = 1 });
            }

            options.Add(option);
        }

        item.ItemOptions.Add(new Model.ItemOptionLink { Id = Guid.NewGuid(), ItemOption = option, Level = level, Index = index });
    }

    /// <summary>Gives the excellent options or the options of wings to an item.</summary>
    /// <param name="item">The item.</param>
    /// <param name="type">The type.</param>
    /// <param name="bits">One bit for each option.</param>
    public static void AddBits(Item item, ItemOptionType type, int bits)
    {
        for (var i = 0; i < 6; i++)
        {
            if ((bits & (1 << i)) != 0)
            {
                Add(item, type, i + 1);
            }
        }
    }

    /// <summary>Makes an item an ancient one.</summary>
    /// <param name="item">The item.</param>
    /// <param name="discriminator">Which set it is.</param>
    /// <param name="bonusLevel">The level of the bonus; 0 for none.</param>
    public static void AddAncient(Item item, int discriminator, int bonusLevel = 0)
    {
        var definition = item.Definition!;
        if (definition.PossibleItemSetGroups.SelectMany(x => x.Items).FirstOrDefault(x => x.AncientSetDiscriminator == discriminator) is not { } piece)
        {
            var bonus = new Model.IncreasableItemOption { Id = Guid.NewGuid(), OptionType = ItemOptionTypes.AncientBonus };
            piece = new Model.ItemOfItemSet { Id = Guid.NewGuid(), AncientSetDiscriminator = discriminator, ItemDefinition = definition, BonusOption = bonus };
            var set = new Model.ItemSetGroup { Id = Guid.NewGuid() };
            piece.ItemSetGroup = set;
            set.Items.Add(piece);
            definition.PossibleItemSetGroups.Add(set);
        }

        item.ItemSetGroups.Add(piece);
        if (bonusLevel > 0)
        {
            item.ItemOptions.Add(new Model.ItemOptionLink { Id = Guid.NewGuid(), ItemOption = piece.BonusOption, Level = bonusLevel });
        }
    }

    /// <summary>Makes an item. Its definition is new if there is none with these numbers.</summary>
    /// <param name="group">The group.</param>
    /// <param name="number">The number.</param>
    /// <param name="level">The level.</param>
    /// <param name="durability">The durability.</param>
    /// <returns>The item.</returns>
    public Item Item(int group, int number, int level = 0, double durability = 1)
    {
        var item = this.Context.CreateNew<Item>();
        item.Definition = this.Define(group, number);
        (item.Level, item.Durability) = ((byte)level, durability);
        return item;
    }

    /// <summary>Gets a definition, or makes one.</summary>
    /// <param name="group">The group.</param>
    /// <param name="number">The number.</param>
    /// <returns>The definition.</returns>
    public Model.ItemDefinition Define(int group, int number)
    {
        if (this.Configuration.Items.FirstOrDefault(x => x.Group == group && x.Number == number) is Model.ItemDefinition known)
        {
            return known;
        }

        var definition = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = (byte)group, Number = (short)number };
        definition.PossibleItemOptions.Add(new Model.ItemOptionDefinition { Id = Guid.NewGuid() });
        this.Configuration.Items.Add(definition);
        return definition;
    }

    /// <inheritdoc />
    public void Dispose() => this.Context.Dispose();
}
