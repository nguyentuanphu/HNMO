// <copyright file="GremoryCaseItem.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.GremoryCase;

using HNMO.DataModel.Configuration.Items;
using HNMO.Persistence;

/// <summary>
/// The item of a Gremory Case reward, kept as data until it is claimed: definition, level, durability, skill, the item's
/// options (normal option, luck, excellent, ancient bonus, harmony, sockets and so on, each by its configured option),
/// its ancient set and its socket count. The reference suite keeps the same fields in its table.
/// </summary>
public sealed class GremoryCaseItem
{
    /// <summary>Gets or sets the item group.</summary>
    public short Group { get; set; }

    /// <summary>Gets or sets the item number in its group.</summary>
    public short Number { get; set; }

    /// <summary>Gets or sets the item level.</summary>
    public byte Level { get; set; }

    /// <summary>Gets or sets the durability (for stackable items the stack size).</summary>
    public double Durability { get; set; }

    /// <summary>Gets or sets a value indicating whether the item has its skill.</summary>
    public bool Skill { get; set; }

    /// <summary>Gets or sets the number of sockets.</summary>
    public int SocketCount { get; set; }

    /// <summary>Gets or sets the pet experience.</summary>
    public int PetExperience { get; set; }

    /// <summary>Gets or sets the pentagram element.</summary>
    public byte PentagramElement { get; set; }

    /// <summary>Gets or sets the errtels of the pentagram (or the errtel's own data).</summary>
    public string? PentagramErrtels { get; set; }

    /// <summary>Gets or sets the point in time (UTC) at which the item ends; <c>null</c> for an item without an end.</summary>
    public DateTime? ExpiresAtUtc { get; set; }

    /// <summary>Gets or sets the options of the item.</summary>
    public List<GremoryCaseItemOption> Options { get; set; } = [];

    /// <summary>Gets or sets the ids of the ancient set entries (<see cref="ItemOfItemSet"/>) of the item.</summary>
    public List<Guid> Sets { get; set; } = [];

    /// <summary>Gets or sets the ancient set discriminator (0 = none), for the client's list.</summary>
    public int Ancient { get; set; }

    /// <summary>Takes the data of an item (e.g. a generated event reward).</summary>
    /// <param name="item">The item.</param>
    /// <returns>The data.</returns>
    public static GremoryCaseItem From(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var definition = item.Definition ?? throw new ArgumentException("The item has no definition.", nameof(item));
        return new GremoryCaseItem
        {
            Group = (short)definition.Group,
            Number = definition.Number,
            Level = item.Level,
            Durability = item.Durability,
            Skill = item.HasSkill,
            SocketCount = item.SocketCount,
            PetExperience = item.PetExperience,
            PentagramElement = item.PentagramElement,
            PentagramErrtels = item.PentagramErrtels,
            ExpiresAtUtc = item.ExpiresAtUtc,
            Options = item.ItemOptions
                .Where(link => link.ItemOption is not null)
                .Select(link => (Link: link, Option: link.ItemOption!))
                .Select(x => new GremoryCaseItemOption(
                    x.Option.GetId(),
                    x.Option.OptionType?.GetId() ?? Guid.Empty,
                    x.Option.Number,
                    x.Link.Level,
                    x.Link.Index))
                .ToList(),
            Sets = item.ItemSetGroups.Select(set => set.GetId()).Where(id => id != Guid.Empty).ToList(),
            Ancient = item.ItemSetGroups.Select(set => set.AncientSetDiscriminator).FirstOrDefault(),
        };
    }

    /// <summary>Gets the item definition of this data, or <c>null</c> when this server doesn't have it.</summary>
    /// <param name="configuration">The game configuration.</param>
    /// <returns>The definition.</returns>
    public ItemDefinition? FindDefinition(GameConfiguration configuration)
        => configuration.Items.FirstOrDefault(d => d.Group == this.Group && d.Number == this.Number);

    /// <summary>
    /// Creates the item again. An option or set entry which this server's configuration doesn't have is left out
    /// (and returned in <paramref name="missing"/>), so a changed configuration never blocks a claim.
    /// </summary>
    /// <param name="configuration">The game configuration.</param>
    /// <param name="missing">How many options or set entries couldn't be found.</param>
    /// <returns>The item, or <c>null</c> when the definition doesn't exist (any more).</returns>
    public TemporaryItem? CreateItem(GameConfiguration configuration, out int missing)
    {
        missing = 0;
        if (this.FindDefinition(configuration) is not { } definition)
        {
            return null;
        }

        var item = new TemporaryItem
        {
            Definition = definition,
            Level = Math.Min(this.Level, definition.MaximumItemLevel),
            HasSkill = this.Skill && definition.Skill is not null,
            SocketCount = Math.Clamp(this.SocketCount, 0, definition.MaximumSockets),
            PetExperience = this.PetExperience,
            PentagramElement = this.PentagramElement,
            PentagramErrtels = this.PentagramErrtels,
            ExpiresAtUtc = this.ExpiresAtUtc,
        };
        item.Durability = this.Durability > 0 ? this.Durability : (item.IsStackable() ? 1 : item.GetMaximumDurabilityOfOnePiece());

        var setEntries = definition.PossibleItemSetGroups.SelectMany(group => group.Items).Where(entry => entry.ItemDefinition == definition).ToList();
        var candidates = definition.PossibleItemOptions.SelectMany(o => o.PossibleOptions)
            .Concat(configuration.ItemOptions.SelectMany(o => o.PossibleOptions))
            .Concat(definition.PossibleItemSetGroups.SelectMany(g => g.Options?.PossibleOptions ?? []))
            .Concat(setEntries.Select(entry => entry.BonusOption).OfType<IncreasableItemOption>())
            .Distinct()
            .ToList();
        foreach (var option in this.Options)
        {
            var found = (option.Option != Guid.Empty ? candidates.FirstOrDefault(c => c.GetId() == option.Option) : null)
                        ?? candidates.FirstOrDefault(c => c.Number == option.Number && c.OptionType is { } type && type.GetId() == option.Type);
            if (found is null)
            {
                missing++;
                continue;
            }

            item.ItemOptions.Add(new ItemOptionLink { ItemOption = found, Level = option.Level, Index = option.Index });
        }

        foreach (var setId in this.Sets)
        {
            if (setEntries.FirstOrDefault(entry => entry.GetId() == setId) is { } entry)
            {
                item.ItemSetGroups.Add(entry);
            }
            else
            {
                missing++;
            }
        }

        return item;
    }

    /// <summary>Gets the level of the normal option (0 = none), for the client's list.</summary>
    /// <returns>The level.</returns>
    public int OptionLevel()
        => this.Options.Where(o => o.Type == ItemOptionTypes.Option.Id).Select(o => Math.Max(o.Level, 1)).FirstOrDefault();

    /// <summary>Gets a value indicating whether the item has luck, for the client's list.</summary>
    /// <returns><c>true</c> with luck.</returns>
    public bool HasLuck() => this.Options.Any(o => o.Type == ItemOptionTypes.Luck.Id);

    /// <summary>Gets the excellent options as bits (bit n-1 = option number n), for the client's list.</summary>
    /// <returns>The bits.</returns>
    public int ExcellentBits()
        => this.Options.Where(o => o.Type == ItemOptionTypes.Excellent.Id && o.Number is >= 1 and <= 8)
            .Aggregate(0, (bits, o) => bits | (1 << (o.Number - 1)));
}

/// <summary>One option of a <see cref="GremoryCaseItem"/>.</summary>
/// <param name="Option">The id of the configured option (<see cref="IncreasableItemOption"/>).</param>
/// <param name="Type">The id of its option type (luck, excellent, ...), to find it again when the id changed.</param>
/// <param name="Number">The option's number.</param>
/// <param name="Level">The option's level on this item.</param>
/// <param name="Index">The option's index (e.g. the socket).</param>
public sealed record GremoryCaseItemOption(Guid Option, Guid Type, int Number, int Level, int Index);
