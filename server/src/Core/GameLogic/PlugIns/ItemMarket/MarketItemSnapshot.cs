// <copyright file="MarketItemSnapshot.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ItemMarket;

using HNMO.DataModel;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.Persistence;

/// <summary>Serializable snapshot preserving all options, sets, durability, serial, expiry, and pentagram data of a listed <see cref="Item"/>.</summary>
public sealed class MarketItemSnapshot
{
    /// <summary>Gets or sets the item group.</summary>
    public byte Group { get; set; }

    /// <summary>Gets or sets the item number.</summary>
    public short Number { get; set; }

    /// <summary>Gets or sets the item definition identifier.</summary>
    public Guid? DefinitionId { get; set; }

    /// <summary>Gets or sets the item level.</summary>
    public byte Level { get; set; }

    /// <summary>Gets or sets the item durability or stack piece count.</summary>
    public double Durability { get; set; }

    /// <summary>Gets or sets a value indicating whether the item has a skill.</summary>
    public bool HasSkill { get; set; }

    /// <summary>Gets or sets the number of sockets.</summary>
    public int SocketCount { get; set; }

    /// <summary>Gets or sets the pet experience.</summary>
    public int PetExperience { get; set; }

    /// <summary>Gets or sets the item serial number.</summary>
    public Guid? Serial { get; set; }

    /// <summary>Gets or sets the UTC expiration time for timed items.</summary>
    public DateTime? ExpiresAtUtc { get; set; }

    /// <summary>Gets or sets the pentagram element byte.</summary>
    public byte PentagramElement { get; set; }

    /// <summary>Gets or sets the serialized pentagram errtels text.</summary>
    public string? PentagramErrtels { get; set; }

    /// <summary>Gets or sets the captured item option links (Luck, Excellent, Harmony, 380, Sockets, etc.).</summary>
    public List<MarketItemOptionSnapshot> Options { get; set; } = [];

    /// <summary>Gets or sets the captured ancient/item-set group links.</summary>
    public List<MarketItemSetSnapshot> ItemSets { get; set; } = [];

    /// <summary>Captures a complete serializable snapshot from a live <see cref="Item"/>.</summary>
    /// <param name="item">The item to snapshot.</param>
    /// <returns>The captured snapshot.</returns>
    public static MarketItemSnapshot Capture(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var def = item.Definition;
        var snapshot = new MarketItemSnapshot
        {
            Group = def?.Group ?? 0,
            Number = def?.Number ?? 0,
            DefinitionId = def?.GetId(),
            Level = item.Level,
            Durability = item.Durability,
            HasSkill = item.HasSkill,
            SocketCount = item.SocketCount,
            PetExperience = item.PetExperience,
            Serial = item.Serial,
            ExpiresAtUtc = item.ExpiresAtUtc,
            PentagramElement = item.PentagramElement,
            PentagramErrtels = item.PentagramErrtels,
        };

        if (item.ItemOptions is { Count: > 0 } options)
        {
            foreach (var link in options)
            {
                var opt = link.ItemOption;
                snapshot.Options.Add(new MarketItemOptionSnapshot
                {
                    OptionId = opt?.GetId(),
                    OptionTypeId = opt?.OptionType?.Id,
                    Number = opt?.Number ?? 0,
                    Level = link.Level,
                    Index = link.Index,
                });
            }
        }

        if (item.ItemSetGroups is { Count: > 0 } sets)
        {
            foreach (var set in sets)
            {
                snapshot.ItemSets.Add(new MarketItemSetSnapshot
                {
                    ItemSetGroupId = set.ItemSetGroup?.GetId(),
                    AncientSetDiscriminator = set.AncientSetDiscriminator,
                });
            }
        }

        return snapshot;
    }

    /// <summary>Restores the captured snapshot onto a freshly allocated <paramref name="target"/> item.</summary>
    /// <param name="target">The newly created target item.</param>
    /// <param name="definition">The resolved item definition.</param>
    /// <param name="persistence">The owning persistence context used to allocate option links.</param>
    public void Restore(Item target, ItemDefinition definition, IPlayerContext persistence)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(persistence);

        target.Definition = definition;
        target.Level = this.Level;
        target.Durability = this.Durability;
        target.HasSkill = this.HasSkill;
        target.SocketCount = this.SocketCount;
        target.PetExperience = this.PetExperience;
        target.Serial = this.Serial;
        target.ExpiresAtUtc = this.ExpiresAtUtc;
        target.PentagramElement = this.PentagramElement;
        target.PentagramErrtels = this.PentagramErrtels;

        if (this.Options.Count > 0 && definition.PossibleItemOptions is { Count: > 0 } optionDefs)
        {
            var allPossible = optionDefs.SelectMany(d => d.PossibleOptions).ToList();
            foreach (var optSnap in this.Options)
            {
                var resolved = (optSnap.OptionId is { } optId && optId != Guid.Empty
                        ? allPossible.FirstOrDefault(o => o.GetId() == optId)
                        : null)
                    ?? allPossible.FirstOrDefault(o =>
                        o.OptionType?.Id == optSnap.OptionTypeId
                        && o.Number == optSnap.Number);
                if (resolved is null)
                {
                    continue;
                }

                var link = persistence.CreateNew<ItemOptionLink>();
                link.ItemOption = resolved;
                link.Level = optSnap.Level;
                link.Index = optSnap.Index;
                target.ItemOptions.Add(link);
            }
        }

        if (this.ItemSets.Count > 0 && definition.PossibleItemSetGroups is { Count: > 0 } setGroups)
        {
            var allSetItems = setGroups.SelectMany(g => g.Items).ToList();
            foreach (var setSnap in this.ItemSets)
            {
                var resolved = allSetItems.FirstOrDefault(s =>
                    (setSnap.ItemSetGroupId is null || setSnap.ItemSetGroupId == Guid.Empty || s.ItemSetGroup?.GetId() == setSnap.ItemSetGroupId)
                    && s.AncientSetDiscriminator == setSnap.AncientSetDiscriminator);
                if (resolved is not null)
                {
                    target.ItemSetGroups.Add(resolved);
                }
            }
        }
    }

    /// <summary>Resolves the matching <see cref="ItemDefinition"/> from <paramref name="context"/>.</summary>
    /// <param name="context">The game context.</param>
    /// <returns>The item definition, or <c>null</c> if missing.</returns>
    public ItemDefinition? FindDefinition(IGameContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return (this.DefinitionId is { } id && id != Guid.Empty
                ? context.Configuration.Items.FirstOrDefault(i => i.GetId() == id)
                : null)
            ?? context.Configuration.Items.FirstOrDefault(i => i.Group == this.Group && i.Number == this.Number);
    }

    /// <summary>Serialized snapshot of a single <see cref="ItemOptionLink"/>.</summary>
    public sealed class MarketItemOptionSnapshot
    {
        /// <summary>Gets or sets the option definition identifier.</summary>
        public Guid? OptionId { get; set; }

        /// <summary>Gets or sets the option type identifier.</summary>
        public Guid? OptionTypeId { get; set; }

        /// <summary>Gets or sets the option number within its type.</summary>
        public int Number { get; set; }

        /// <summary>Gets or sets the option level.</summary>
        public int Level { get; set; }

        /// <summary>Gets or sets the option index.</summary>
        public int Index { get; set; }
    }

    /// <summary>Serialized snapshot of a single <see cref="ItemOfItemSet"/> reference.</summary>
    public sealed class MarketItemSetSnapshot
    {
        /// <summary>Gets or sets the item set group identifier.</summary>
        public Guid? ItemSetGroupId { get; set; }

        /// <summary>Gets or sets the ancient set discriminator.</summary>
        public int AncientSetDiscriminator { get; set; }
    }
}
