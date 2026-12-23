// <copyright file="ItemReader.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView;

using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.Persistence;

/// <summary>Makes an item from what its bytes tell.</summary>
/// <remarks>Unconfirmed: an option which the definition of the item doesn't have is an <see cref="InvalidOperationException"/>.</remarks>
internal sealed class ItemReader
{
    private readonly IContext _context;
    private readonly ItemDefinition _definition;

    /// <summary>Initializes a new instance of the <see cref="ItemReader"/> class.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <param name="context">Where the item is made.</param>
    /// <param name="group">The group of the item.</param>
    /// <param name="number">The number of the item.</param>
    /// <exception cref="ArgumentException">There is no such item.</exception>
    public ItemReader(GameConfiguration configuration, IContext context, int group, int number)
    {
        this._context = context;
        this._definition = configuration.Items.FirstOrDefault(x => x.Group == group && x.Number == number)
            ?? throw new ArgumentException($"There is no item with the group {group} and the number {number}.", nameof(number));
        this.Item = context.CreateNew<Item>();
        this.Item.Definition = this._definition;
    }

    /// <summary>Gets the item.</summary>
    public Item Item { get; }

    private IEnumerable<IncreasableItemOption> Options => this._definition.PossibleItemOptions.SelectMany(x => x.PossibleOptions);

    /// <summary>Reads the byte with the skill, the level, the luck and a part of the normal option.</summary>
    /// <param name="value">The byte.</param>
    public void ReadLevelByte(byte value)
    {
        this.Item.HasSkill = (value & 0x80) != 0;
        this.Item.Level = (byte)((value >> 3) & 0x0F);
        if ((value & 0x04) != 0)
        {
            this.Add(ItemOptionTypes.Luck);
        }
    }

    /// <summary>Adds the first option of a type.</summary>
    /// <param name="type">The type.</param>
    public void Add(ItemOptionType type) => this.Add(this.Options.First(x => x.OptionType == type), 0);

    /// <summary>Adds the option with a number.</summary>
    /// <param name="type">The type.</param>
    /// <param name="number">The number.</param>
    /// <param name="level">The level.</param>
    public void Add(ItemOptionType type, int number, int level) => this.Add(this.Options.First(x => x.OptionType == type && x.Number == number), level);

    /// <summary>Adds the normal option, or the fixed ones.</summary>
    /// <param name="number">The number; <c>null</c> if the bytes don't tell it.</param>
    /// <param name="level">The level, or the numbers of the fixed options together.</param>
    public void AddNormalOption(int? number, int level)
    {
        IncreasableItemOption[] options = [.. this.Options.Where(x => x.OptionType == ItemOptionTypes.Option)];
        if (options.Length > 0 && options.All(x => x.IsFixedOption()))
        {
            foreach (var option in options.Where(x => (x.Number & level) != 0))
            {
                this.Add(option, 0);
            }
        }
        else
        {
            this.Add(options.First(x => !x.IsFixedOption() && (number is null || x.Number == number)), level);
        }
    }

    /// <summary>Adds the excellent options, or the special options of wings.</summary>
    /// <param name="bits">One bit for each option.</param>
    public void AddExcellentOptions(int bits)
    {
        var type = this.Item.IsWing() ? ItemOptionTypes.Wing : ItemOptionTypes.Excellent;
        for (var number = 1; bits != 0; number++, bits >>= 1)
        {
            if ((bits & 1) != 0)
            {
                this.Add(type, number, 0);
            }
        }
    }

    /// <summary>Makes the item an ancient one.</summary>
    /// <param name="discriminator">Which of the sets of the item it is.</param>
    /// <param name="bonusLevel">The level of the bonus; 0 for none.</param>
    public void AddAncientSet(int discriminator, int bonusLevel)
    {
        var set = this._definition.PossibleItemSetGroups.SelectMany(x => x.Items).First(x => x.AncientSetDiscriminator == discriminator && x.ItemDefinition == this._definition);
        this.Item.ItemSetGroups.Add(set);
        if (bonusLevel > 0)
        {
            this.Add(set.BonusOption ?? throw new InvalidOperationException("The set of the item has no bonus."), bonusLevel);
        }
    }

    /// <summary>Adds the harmony option.</summary>
    /// <param name="value">The byte with the number and the level.</param>
    public void AddHarmonyOption(byte value) => this.Add(ItemOptionTypes.HarmonyOption, value >> 4, value & 0x0F);

    /// <summary>Adds the sockets with their spheres.</summary>
    /// <param name="sockets">One byte for each socket.</param>
    public void AddSockets(ReadOnlySpan<byte> sockets)
    {
        for (var i = 0; i < sockets.Length && sockets[i] != ItemSerializerHelper.NoSocket; i++)
        {
            this.Item.SocketCount = i + 1;
            if (sockets[i] != ItemSerializerHelper.EmptySocket)
            {
                var number = sockets[i] % ItemSerializerHelper.SphereLevelSize;
                var element = ItemSerializerHelper.ElementOffsets.Length - 1;
                while (ItemSerializerHelper.ElementOffsets[element] > number)
                {
                    element--;
                }

                number -= ItemSerializerHelper.ElementOffsets[element];
                var option = this.Options.First(x => x.OptionType == ItemOptionTypes.SocketOption && x.SubOptionType == element && x.Number == number);
                this.Add(option, (sockets[i] / ItemSerializerHelper.SphereLevelSize) + 1).Index = i;
            }
        }
    }

    private ItemOptionLink Add(IncreasableItemOption option, int level)
    {
        var link = this._context.CreateNew<ItemOptionLink>();
        link.ItemOption = option;
        link.Level = level;
        this.Item.ItemOptions.Add(link);
        return link;
    }
}
