// <copyright file="PentagramActions.Mixes.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.SeasonNineSystems;

using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Interfaces;

/// <summary>The pentagram mixes at the mix NPC, and the materials which mixes, level-ups and rank-ups take.</summary>
public static partial class PentagramActions
{
    private const int NpcRange = 6;

    /// <summary>
    /// Does a pentagram mix at the mix NPC (see <see cref="PentagramMixes.Mixes"/>). The materials and the Zen are taken either
    /// way, a success gives one of the results of the mix. All or nothing: everything is saved together, and without room
    /// for each possible result nothing is taken.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="mixNumber">The number of the mix.</param>
    /// <param name="pentagramSlot">The bag slot of the pentagram which is used up; it doesn't count for a mix without one.</param>
    /// <param name="expectedTerms">The terms token the window showed, or <c>null</c> for no check.</param>
    /// <returns>The outcome.</returns>
    public static ValueTask<PentagramActionResult> MixAsync(Player player, byte mixNumber, byte pentagramSlot, uint? expectedTerms = null)
        => RunAsync(player, async () =>
        {
            if (Configuration(player) is not { PentagramMaterialsEnabled: true } configuration)
            {
                return PentagramActionResult.Disabled;
            }

            if (PentagramMixes.Mixes(configuration).FirstOrDefault(m => m.Number == mixNumber) is not { } mix || player.Inventory is not { } inventory)
            {
                return PentagramActionResult.InvalidItem;
            }

            Item? pentagram = null;
            if (mix.PentagramNumber > 0)
            {
                pentagram = inventory.GetItem(pentagramSlot);
                if (pentagram is null || !ItemCosts.IsInBag(pentagram) || !Pentagram.IsPentagram(pentagram.Definition) || pentagram.Definition!.Number != mix.PentagramNumber)
                {
                    return PentagramActionResult.InvalidItem;
                }

                if (Pentagram.ReadSlots(pentagram).Any(errtel => errtel is not null))
                {
                    return PentagramActionResult.ErrtelsInside;
                }

                if (ItemCosts.IsLocked(player, pentagram))
                {
                    return PentagramActionResult.MissingMaterials;
                }
            }

            if (!AtMixNpc(player, configuration))
            {
                return PentagramActionResult.WrongPlace;
            }

            var terms = PentagramData.MixTerms(configuration, mix, pentagram?.ItemSlot ?? 0);
            if (expectedTerms is { } shown && shown != terms.Token)
            {
                return PentagramActionResult.TermsChanged;
            }

            if (player.Money < terms.Zen)
            {
                return PentagramActionResult.NotEnoughZen;
            }

            var results = mix.Results
                .Where(r => r.Chance > 0)
                .Select(r => (r.Chance, Definition: player.GameContext.Configuration.Items.FirstOrDefault(d => d.Group == 12 && d.Number == r.Number)))
                .ToList();
            if (results.Count == 0 || results.Any(r => r.Definition is null))
            {
                return PentagramActionResult.InvalidItem;
            }

            if (await TakeMaterialsAsync(player, mix.Materials).ConfigureAwait(false) is not { } taken)
            {
                return PentagramActionResult.MissingMaterials;
            }

            if (pentagram is not null)
            {
                await taken.TakeAsync([new ItemCostPieces(pentagram, 1)]).ConfigureAwait(false);
            }

            // Room for each result is needed before the roll, so a full bag doesn't tell what would have come out.
            if (results.Any(r => inventory.CheckInvSpace(new TemporaryItem { Definition = r.Definition, Durability = 1 }) is null))
            {
                await taken.GiveBackAsync().ConfigureAwait(false);
                return PentagramActionResult.BagFull;
            }

            Item? created = null;
            if (NextRandom(10000) < terms.SuccessRate)
            {
                var definition = results[PentagramMixes.PickIndex(results.Select(r => r.Chance).ToList(), NextRandom)].Definition!;
                created = await CreateAsync(player, definition, configuration, taken.Bound, "PentagramMix").ConfigureAwait(false);
                if (created is null)
                {
                    await taken.GiveBackAsync().ConfigureAwait(false);
                    return PentagramActionResult.BagFull;
                }
            }

            player.TryRemoveMoney(terms.Zen);
            if (!await SaveAsync(player).ConfigureAwait(false))
            {
                player.TryAddMoney(terms.Zen);
                await DiscardAsync(player, created).ConfigureAwait(false);
                await taken.GiveBackAsync().ConfigureAwait(false);
                return PentagramActionResult.SaveFailed;
            }

            await taken.ShowAsync().ConfigureAwait(false);
            await player.InvokeViewPlugInAsync<IUpdateMoneyPlugIn>(p => p.UpdateMoneyAsync()).ConfigureAwait(false);
            if (created is null)
            {
                return PentagramActionResult.Failed;
            }

            await ShowCreatedAsync(player, created, $"Pentagram mix {mix.Number}").ConfigureAwait(false);
            return PentagramActionResult.Ok;
        });

    /// <summary>Makes a bunch of each full stack of fragments in the bag, at the mix NPC. It costs nothing.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The outcome; <see cref="PentagramActionResult.Empty"/> without a full stack.</returns>
    public static ValueTask<PentagramActionResult> PackFragmentsAsync(Player player)
        => RunAsync(player, async () =>
        {
            if (Configuration(player) is not { PentagramMaterialsEnabled: true } configuration)
            {
                return PentagramActionResult.Disabled;
            }

            if (!AtMixNpc(player, configuration))
            {
                return PentagramActionResult.WrongPlace;
            }

            var created = new List<Item>();
            var taken = new TakenItems(player);
            foreach (var (fragment, bunch) in PentagramMixes.Bunches)
            {
                if (player.GameContext.Configuration.Items.FirstOrDefault(d => d.Group == 12 && d.Number == bunch) is not { } definition)
                {
                    continue;
                }

                while (ItemCosts.PickFromBag(player, i => ItemCosts.IsInBag(i) && Is(i, 12, fragment), PentagramMixes.FragmentsOfABunch) is { } cost)
                {
                    var ofThisBunch = new TakenItems(player);
                    await ofThisBunch.TakeAsync(cost).ConfigureAwait(false);
                    if (await CreateAsync(player, definition, configuration, ofThisBunch.Bound, "PentagramFragments").ConfigureAwait(false) is not { } item)
                    {
                        await ofThisBunch.GiveBackAsync().ConfigureAwait(false);
                        break;
                    }

                    taken.Add(ofThisBunch);
                    created.Add(item);
                }
            }

            if (created.Count == 0)
            {
                return PentagramActionResult.Empty;
            }

            if (!await SaveAsync(player).ConfigureAwait(false))
            {
                foreach (var item in created)
                {
                    await DiscardAsync(player, item).ConfigureAwait(false);
                }

                await taken.GiveBackAsync().ConfigureAwait(false);
                return PentagramActionResult.SaveFailed;
            }

            await taken.ShowAsync().ConfigureAwait(false);
            foreach (var item in created)
            {
                await ShowCreatedAsync(player, item, "Fragments made into a bunch").ConfigureAwait(false);
            }

            return PentagramActionResult.Ok;
        });

    /// <summary>Counts the pieces of a material in the bag which a mix could take.</summary>
    /// <param name="player">The player.</param>
    /// <param name="material">The material.</param>
    /// <returns>The pieces.</returns>
    internal static int CountMaterial(Player player, PentagramMaterial material)
        => ItemCosts.Count(player.Inventory?.Items ?? [], i => ItemCosts.IsInBag(i) && Is(i, material.Group, material.Number), i => ItemCosts.IsLocked(player, i));

    /// <summary>Gets the number of the NPC who does the pentagram mixes.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <returns>The number.</returns>
    internal static int MixNpcNumber(SeasonNineSystemsConfiguration configuration)
        => configuration.PentagramMixNpcNumber > 0 ? configuration.PentagramMixNpcNumber : PentagramMixes.DefaultNpcNumber;

    private static bool AtMixNpc(Player player, SeasonNineSystemsConfiguration configuration)
        => IsNearNpc(player, MixNpcNumber(configuration));

    private static bool IsNearNpc(Player player, int number)
        => player.CurrentMap?.GetNpcsInRange(player.Position, NpcRange).Any(npc => npc.Definition.Number == number) is true;

    private static bool Is(Item item, byte group, short number)
        => item.Definition is { } definition && definition.Group == group && definition.Number == number && item.Level == 0;

    // Takes the materials out of the bag, without telling the player yet; null, and nothing taken, when one is missing.
    private static async ValueTask<TakenItems?> TakeMaterialsAsync(Player player, IEnumerable<PentagramMaterial> materials)
    {
        var cost = new List<ItemCostPieces>();
        foreach (var material in materials.Where(m => m.Count > 0).GroupBy(m => (m.Group, m.Number)))
        {
            if (ItemCosts.PickFromBag(player, i => ItemCosts.IsInBag(i) && Is(i, material.Key.Group, material.Key.Number), material.Sum(m => m.Count)) is not { } pieces)
            {
                return null;
            }

            cost.AddRange(pieces);
        }

        var taken = new TakenItems(player);
        await taken.TakeAsync(cost).ConfigureAwait(false);
        return taken;
    }

    private static async ValueTask<Item?> CreateAsync(Player player, ItemDefinition definition, SeasonNineSystemsConfiguration configuration, GiftItemTag? bound, string channel)
    {
        var item = player.PersistenceContext.CreateNew<Item>();
        item.Definition = definition;
        item.Durability = 1;
        if (Pentagram.IsErrtel(definition))
        {
            PentagramDrops.WriteNewErrtel(item, configuration, NextRandom);
        }

        if (player.Inventory?.CheckInvSpace(item) is not { } slot || !await player.Inventory.AddItemAsync(slot, item).ConfigureAwait(false))
        {
            await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
            return null;
        }

        BoundItemInheritance.BindResults(bound, [item], channel);
        return item;
    }

    private static async ValueTask DiscardAsync(Player player, Item? item)
    {
        if (item is not null)
        {
            await player.Inventory!.RemoveItemAsync(item).ConfigureAwait(false);
            await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
        }
    }

    private static async ValueTask ShowCreatedAsync(Player player, Item item, string origin)
    {
        ItemTraceHelper.RecordOrigin(item, ItemOriginKinds.Pentagram, origin, player);
        await player.InvokeViewPlugInAsync<IItemAppearPlugIn>(p => p.ItemAppearAsync(item)).ConfigureAwait(false);
    }

    /// <summary>
    /// The items an action took out of the bag. They come back when the save fails; the player is told about them when it
    /// succeeded.
    /// </summary>
    private sealed class TakenItems(Player player)
    {
        private readonly List<(Item Item, byte Slot, double Durability, bool IsUsedUp)> _items = [];

        /// <summary>Gets the tag (K3) of a bound item among the taken ones.</summary>
        public GiftItemTag? Bound { get; private set; }

        /// <summary>Takes the picked pieces.</summary>
        /// <param name="cost">The picked pieces.</param>
        /// <returns>The task.</returns>
        public async ValueTask TakeAsync(IReadOnlyCollection<ItemCostPieces> cost)
        {
            this.Bound = BoundItemInheritance.FindBound(cost.Select(c => c.Item)) ?? this.Bound;
            foreach (var (item, pieces) in cost)
            {
                var isUsedUp = pieces >= ItemCosts.PiecesOf(item);
                this._items.Add((item, item.ItemSlot, item.Durability, isUsedUp));
                if (isUsedUp)
                {
                    await player.Inventory!.RemoveItemAsync(item).ConfigureAwait(false);
                    await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
                }
                else
                {
                    item.Durability -= pieces;
                }
            }
        }

        /// <summary>Adds what another action part took.</summary>
        /// <param name="other">The other items.</param>
        public void Add(TakenItems other) => this._items.AddRange(other._items);

        /// <summary>Puts everything back, last taken first.</summary>
        /// <returns>The task.</returns>
        public async ValueTask GiveBackAsync()
        {
            foreach (var (item, slot, durability, isUsedUp) in Enumerable.Reverse(this._items))
            {
                if (isUsedUp)
                {
                    player.PersistenceContext.RestoreDeleted(item);
                    await player.Inventory!.AddItemAsync(slot, item).ConfigureAwait(false);
                }

                item.Durability = durability;
            }

            this._items.Clear();
        }

        /// <summary>Tells the player what is gone.</summary>
        /// <returns>The task.</returns>
        public async ValueTask ShowAsync()
        {
            foreach (var (item, slot, _, isUsedUp) in this._items)
            {
                if (isUsedUp)
                {
                    ItemTraceHelper.RecordMove(item, ItemMoveKinds.Delete, player, details: "Used up at the pentagram window");
                    await player.InvokeViewPlugInAsync<IItemRemovedPlugIn>(p => p.RemoveItemAsync(slot)).ConfigureAwait(false);
                }
                else
                {
                    await player.InvokeViewPlugInAsync<IItemDurabilityChangedPlugIn>(p => p.ItemDurabilityChangedAsync(item, false)).ConfigureAwait(false);
                }
            }
        }
    }
}
