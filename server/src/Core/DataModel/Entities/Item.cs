// <copyright file="Item.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Entities;

using HNMO.DataModel.Attributes;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;

/// <summary>
/// An item.
/// </summary>
[Cloneable]
public partial class Item
{
    /// <summary>Gets or sets the slot of the storage which holds the item.</summary>
    public byte ItemSlot { get; set; }

    /// <summary>Gets or sets the definition.</summary>
    [Required]
    public virtual ItemDefinition? Definition { get; set; }

    /// <summary>Gets or sets the durability, or the number of pieces of a stack.</summary>
    public double Durability { get; set; }

    /// <summary>Gets or sets the level.</summary>
    public byte Level { get; set; }

    /// <summary>Gets or sets a value indicating whether the item has a skill.</summary>
    public bool HasSkill { get; set; }

    /// <summary>Gets the options.</summary>
    [MemberOfAggregate]
    public virtual ICollection<ItemOptionLink> ItemOptions { get; protected set; } = null!;

    /// <summary>Gets the sets to which the item belongs.</summary>
    public virtual ICollection<ItemOfItemSet> ItemSetGroups { get; protected set; } = null!;

    /// <summary>Gets or sets the number of sockets.</summary>
    public int SocketCount { get; set; }

    /// <summary>Gets or sets the price in the personal store.</summary>
    public int? StorePrice { get; set; }

    /// <summary>Gets or sets the item definition of the price in the personal store.</summary>
    public virtual ItemDefinition? StorePriceItemDefinition { get; set; }

    /// <summary>Gets or sets the coin type of the price in the personal store.</summary>
    public CashShopCoinType? StorePriceCoinType { get; set; }

    /// <summary>Gets or sets the experience of a pet.</summary>
    public int PetExperience { get; set; }

    /// <summary>Gets or sets the serial number.</summary>
    public Guid? Serial { get; set; }

    /// <summary>Gets or sets the element: 1 fire, 2 water, 3 earth, 4 wind, 5 darkness, or 0 for none.</summary>
    public byte PentagramElement { get; set; }

    /// <summary>Gets or sets the errtels of a pentagram, or the options of an errtel, as text.</summary>
    public string? PentagramErrtels { get; set; }

    /// <summary>Gets or sets the UTC end time of a time-limited item, or <c>null</c> if permanent.</summary>
    public virtual DateTime? ExpiresAtUtc { get; set; }

    /// <summary>Gives the item a <see cref="Serial"/> if it has none yet.</summary>
    /// <returns>The serial number.</returns>
    public Guid EnsureSerial()
    {
        if (this.Serial is { } serial && serial != Guid.Empty)
        {
            return serial;
        }

        serial = Guid.NewGuid();
        this.Serial = serial;
        return serial;
    }

    /// <summary>
    /// Takes over the values of another item, except for its slot and its price in the personal store.
    /// Options and sets are only replaced when the other item has some.
    /// </summary>
    /// <param name="otherItem">The other item.</param>
    public void AssignValues(Item otherItem)
    {
        this.Definition = otherItem.Definition;
        this.Durability = otherItem.Durability;
        this.Level = otherItem.Level;
        this.HasSkill = otherItem.HasSkill;
        this.SocketCount = otherItem.SocketCount;
        this.PetExperience = otherItem.PetExperience;
        this.Serial = otherItem.Serial;
        this.PentagramElement = otherItem.PentagramElement;
        this.PentagramErrtels = otherItem.PentagramErrtels;
        this.ExpiresAtUtc = otherItem.ExpiresAtUtc;

        if (otherItem.ItemOptions is { Count: > 0 } options)
        {
            Replace(this.ItemOptions, options.Select(this.CloneItemOptionLink).ToList());
        }

        if (otherItem.ItemSetGroups is { Count: > 0 } sets)
        {
            Replace(this.ItemSetGroups, sets.ToList());
        }
    }

    /// <inheritdoc />
    public override string ToString()
    {
        var text = new StringBuilder($"Slot {this.ItemSlot}: ");
        if (this.HasOption(ItemOptionTypes.Excellent))
        {
            text.Append("Excellent ");
        }

        if (this.ItemSetGroups.FirstOrDefault(x => x.AncientSetDiscriminator != 0)?.ItemSetGroup is { } ancientSet)
        {
            text.Append($"{ancientSet.Name} ");
        }

        text.Append(this.Definition?.GetNameForLevel(this.Level));
        if (this.Level > 0)
        {
            text.Append($"+{this.Level}");
        }

        var links = this.ItemOptions.Where(x => x.ItemOption?.OptionType != ItemOptionTypes.Luck);
        foreach (var powerUp in links.OrderBy(x => x.ItemOption?.OptionType == ItemOptionTypes.Option).Select(this.FindPowerUp).OfType<PowerUpDefinition>())
        {
            text.Append($"+{powerUp}");
        }

        if (this.HasSkill)
        {
            text.Append("+Skill");
        }

        if (this.HasOption(ItemOptionTypes.Luck))
        {
            text.Append("+Luck");
        }

        if (this.SocketCount > 0)
        {
            text.Append($"+{this.SocketCount}S");
        }

        return text.ToString();
    }

    /// <summary>Copies an option for this item.</summary>
    /// <param name="link">The option of another item.</param>
    /// <returns>The copy.</returns>
    protected virtual ItemOptionLink CloneItemOptionLink(ItemOptionLink link) => link.Clone();

    private static void Replace<T>(ICollection<T> target, List<T> values)
    {
        target.Clear();
        values.ForEach(target.Add);
    }

    private bool HasOption(ItemOptionType type) => this.ItemOptions.Any(x => x.ItemOption?.OptionType == type);

    private PowerUpDefinition? FindPowerUp(ItemOptionLink link)
    {
        var level = link.ItemOption?.LevelType == LevelType.ItemLevel ? this.Level : link.Level;
        var ofLevel = link.ItemOption?.LevelDependentOptions?.FirstOrDefault(x => x.Level == level);
        return ofLevel?.PowerUpDefinition ?? link.ItemOption?.PowerUpDefinition;
    }
}
