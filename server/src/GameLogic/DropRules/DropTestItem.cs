// <copyright file="DropTestItem.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.DropRules;

using HNMO.DataModel.Configuration.Items;

/// <summary>
/// One line of a drop test: the same item with the same level, and how often it dropped.
/// </summary>
public sealed class DropTestItem
{
    private readonly Dictionary<IncreasableItemOption, int> _excellentOptions = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Initializes a new instance of the <see cref="DropTestItem"/> class.
    /// </summary>
    /// <param name="definition">The definition of the item.</param>
    /// <param name="level">The level of the item.</param>
    /// <param name="isExcellent">Whether the item is excellent.</param>
    /// <param name="ancientSet">The ancient set of the item, if it belongs to one.</param>
    internal DropTestItem(ItemDefinition definition, byte level, bool isExcellent, ItemSetGroup? ancientSet)
    {
        this.Definition = definition;
        this.Level = level;
        this.IsExcellent = isExcellent;
        this.AncientSet = ancientSet;
    }

    /// <summary>Gets the definition of the item.</summary>
    public ItemDefinition Definition { get; }

    /// <summary>Gets the level of the item.</summary>
    public byte Level { get; }

    /// <summary>Gets a value indicating whether the item is excellent.</summary>
    public bool IsExcellent { get; }

    /// <summary>Gets the ancient set of the item, if it belongs to one.</summary>
    public ItemSetGroup? AncientSet { get; }

    /// <summary>Gets how often it dropped.</summary>
    public int Count { get; private set; }

    /// <summary>Gets how many of them had a skill.</summary>
    public int WithSkill { get; private set; }

    /// <summary>Gets how many of them had luck.</summary>
    public int WithLuck { get; private set; }

    /// <summary>Gets how many of them had the normal additional option.</summary>
    public int WithOption { get; private set; }

    /// <summary>Gets how many of them had sockets.</summary>
    public int WithSockets { get; private set; }

    /// <summary>Gets the excellent options and how often each of them appeared, the most frequent first.</summary>
    public IReadOnlyList<(IncreasableItemOption Option, int Count)> ExcellentOptions
        => this._excellentOptions.OrderByDescending(entry => entry.Value).ThenBy(entry => entry.Key.Number).Select(entry => (entry.Key, entry.Value)).ToList();

    /// <summary>
    /// Counts a dropped item.
    /// </summary>
    /// <param name="item">The item.</param>
    internal void Add(Item item)
    {
        this.Count++;
        this.WithSkill += item.HasSkill ? 1 : 0;
        this.WithSockets += item.SocketCount > 0 ? 1 : 0;
        this.WithLuck += HasOption(item, ItemOptionTypes.Luck) ? 1 : 0;
        this.WithOption += HasOption(item, ItemOptionTypes.Option) ? 1 : 0;
        foreach (var link in item.ItemOptions)
        {
            if (link.ItemOption is { } option && object.Equals(option.OptionType, ItemOptionTypes.Excellent))
            {
                this._excellentOptions[option] = this._excellentOptions.GetValueOrDefault(option) + 1;
            }
        }
    }

    private static bool HasOption(Item item, ItemOptionType type)
        => item.ItemOptions.Any(link => object.Equals(link.ItemOption?.OptionType, type));
}
