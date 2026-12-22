// <copyright file="GeneratedItem.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// A new item, as a drop creates it.
/// </summary>
public sealed class GeneratedItem : IDurableItem
{
    private readonly List<GeneratedOption> _options = [];

    /// <summary>
    /// Initializes a new instance of the <see cref="GeneratedItem"/> class.
    /// </summary>
    /// <param name="definition">The kind of the item.</param>
    internal GeneratedItem(DropItemDefinition definition)
    {
        this.Definition = definition;
    }

    /// <summary>Gets the kind of the item.</summary>
    public DropItemDefinition Definition { get; }

    /// <summary>Gets the level.</summary>
    public int Level { get; internal set; }

    /// <summary>Gets the durability.</summary>
    public int Durability { get; internal set; }

    /// <summary>Gets a value indicating whether the item has its skill.</summary>
    public bool HasSkill { get; internal set; }

    /// <summary>Gets the number of sockets.</summary>
    public int SocketCount { get; internal set; }

    /// <summary>Gets the options, in the order in which they were added.</summary>
    public IReadOnlyList<GeneratedOption> Options => this._options;

    /// <summary>Gets the ancient set of the item, if it is an ancient one.</summary>
    public ItemSetMembership? AncientSet { get; internal set; }

    /// <inheritdoc />
    public bool IsAncient => this.AncientSet is not null;

    /// <inheritdoc />
    public bool IsExcellent => this._options.Exists(link => link.Option.Kind == ItemOptionKind.Excellent);

    /// <inheritdoc />
    int IDurableItem.BaseDurability => this.Definition.Durability;

    /// <inheritdoc />
    bool IDurableItem.IsWearable => this.Definition.IsWearable;

    /// <inheritdoc />
    bool IDurableItem.IsTrainablePet => this.Definition.IsTrainablePet;

    /// <summary>Adds an option.</summary>
    /// <param name="option">The option.</param>
    /// <param name="level">The level of the option.</param>
    internal void Add(DropOption option, int level) => this._options.Add(new GeneratedOption(option, level));
}
