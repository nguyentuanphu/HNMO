// <copyright file="IllusionTempleTicketRoles.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Text;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;

/// <summary>
/// The state of the two Illusion Temple items (13-50 Illusion Sorcerer Covenant, 13-51 Scroll of Blood).
/// </summary>
internal enum TicketRoleState
{
    /// <summary>One of the two items does not exist (or exists more than once): nothing to move.</summary>
    Missing,

    /// <summary>13-50 is the 1x2 Covenant and 13-51 the 2x2 Scroll of Blood, as in the client (new database, or already moved).</summary>
    Canonical,

    /// <summary>13-51 is the 1x2 Covenant and 13-50 the 2x2 Scroll of Blood: the roles of before, which are swapped.</summary>
    LegacySwapped,

    /// <summary>Anything else: customized or unknown, nothing is changed.</summary>
    Custom,
}

/// <summary>
/// An item which would no longer fit into its grid with the new size of the Scroll of Blood (2x2).
/// </summary>
/// <param name="Owner">The owner: account and character, or the shop, or "unowned storage".</param>
/// <param name="Grid">The grid (main inventory, extension n, personal store, vault, shop).</param>
/// <param name="ItemId">The id of the item row.</param>
/// <param name="Item">The item (name and level).</param>
/// <param name="Slot">The item slot.</param>
/// <param name="Reason">Why it does not fit.</param>
/// <param name="RuntimeOutcome">What the server would do with it when it builds the grid (moves it to a free slot, or fails).</param>
/// <param name="CanBeMoved">Whether the server finds a free slot for it by itself.</param>
/// <param name="Blocks">Whether this conflict stops the update.</param>
internal sealed record TicketGridConflict(string Owner, string Grid, Guid ItemId, string Item, byte Slot, string Reason, string RuntimeOutcome, bool CanBeMoved, bool Blocks = true);

/// <summary>
/// An item of an NPC shop which the update moves to a free slot, because the bigger Scroll of Blood displaces it.
/// Shop items are configuration, not player property: only the slot changes.
/// </summary>
/// <param name="ItemId">The id of the item row.</param>
/// <param name="FromSlot">The slot before.</param>
/// <param name="ToSlot">The free slot.</param>
internal sealed record ShopItemRelocation(Guid ItemId, byte FromSlot, byte ToSlot);

/// <summary>
/// The result of looking at the data before the Illusion Temple items are moved. It changes nothing.
/// </summary>
internal sealed class TicketRolesAnalysis
{
    /// <summary>Gets or sets the state of the two item definitions.</summary>
    public TicketRoleState State { get; set; }

    /// <summary>Gets or sets the definition named Covenant.</summary>
    public ItemDefinition? Covenant { get; set; }

    /// <summary>Gets or sets the definition named Scroll of Blood.</summary>
    public ItemDefinition? ScrollOfBlood { get; set; }

    /// <summary>Gets the reasons why the update must not run.</summary>
    public List<string> BlockReasons { get; } = [];

    /// <summary>Gets the items which would not fit any more.</summary>
    public List<TicketGridConflict> Conflicts { get; } = [];

    /// <summary>Gets the shop items which the update moves to a free slot.</summary>
    public List<ShopItemRelocation> ShopRelocations { get; } = [];

    /// <summary>Gets the things found which are not a problem but which the host should know.</summary>
    public List<string> Notes { get; } = [];

    /// <summary>Gets a value indicating whether the update must not run.</summary>
    public bool IsBlocked => this.BlockReasons.Count > 0 || this.Conflicts.Any(conflict => conflict.Blocks);

    /// <summary>Builds the readable report.</summary>
    /// <returns>The report.</returns>
    public string BuildReport()
    {
        var text = new StringBuilder();
        text.Append("state of 13-50 / 13-51: ").Append(this.State).Append('.');
        foreach (var reason in this.BlockReasons)
        {
            text.AppendLine().Append("  - ").Append(reason);
        }

        foreach (var conflict in this.Conflicts)
        {
            text.AppendLine().Append("  - ").Append(conflict.Owner).Append(" / ").Append(conflict.Grid)
                .Append(" / item ").Append(conflict.ItemId).Append(" (").Append(conflict.Item).Append(") / slot ").Append(conflict.Slot)
                .Append(": ").Append(conflict.Reason).Append("; ").Append(conflict.RuntimeOutcome);
            if (conflict.Blocks)
            {
                text.Append(" [stops the update]");
            }
        }

        foreach (var note in this.Notes)
        {
            text.AppendLine().Append("  * ").Append(note);
        }

        return text.ToString();
    }
}

/// <summary>
/// Looks at the data before the Illusion Temple items are moved to the roles the client has, and finds out whether
/// the move can be done without risking an item. Everything here only reads.
/// </summary>
internal static class IllusionTempleTicketRoles
{
    /// <summary>The number of the Illusion Sorcerer Covenant (the ingredient, 1x2).</summary>
    internal const short CovenantNumber = 50;

    /// <summary>The number of the Scroll of Blood (the ticket, 2x2).</summary>
    internal const short ScrollOfBloodNumber = 51;

    /// <summary>The number of the NPC Lumen, whose shop sells the Covenant.</summary>
    internal const short LumenNpcNumber = 255;

    internal const string CovenantName = "Illusion Sorcerer Covenant";

    internal const string ScrollOfBloodName = "Scroll of Blood";

    /// <summary>The monster levels at which the seeded Covenant (+1 to +6) drops.</summary>
    private static readonly byte[] SeededCovenantDropLevels = [70, 76, 82, 88, 94, 100];

    /// <summary>
    /// Finds the two definitions and determines their state.
    /// </summary>
    /// <param name="gameConfiguration">The game configuration.</param>
    /// <param name="analysis">The analysis which receives the state.</param>
    internal static void Classify(GameConfiguration gameConfiguration, TicketRolesAnalysis analysis)
    {
        // The names are matched in the neutral language: item names became a LocalizedString, whose
        // serialized value carries the translations and the resource metadata, so comparing it to a
        // plain string would never match on a database which has been localized.
        var covenants = gameConfiguration.Items.Where(item => item.Group == 13 && item.Name.ValueInNeutralLanguage == CovenantName).ToList();
        var scrolls = gameConfiguration.Items.Where(item => item.Group == 13 && item.Name.ValueInNeutralLanguage == ScrollOfBloodName).ToList();
        if (covenants.Count != 1 || scrolls.Count != 1)
        {
            analysis.State = covenants.Count == 0 || scrolls.Count == 0 ? TicketRoleState.Missing : TicketRoleState.Custom;
            analysis.BlockReasons.Add($"Found {covenants.Count} item(s) named '{CovenantName}' and {scrolls.Count} named '{ScrollOfBloodName}' in group 13; exactly one of each is needed to tell which is which.");
            return;
        }

        var covenant = covenants[0];
        var scroll = scrolls[0];
        analysis.Covenant = covenant;
        analysis.ScrollOfBlood = scroll;
        if (covenant is { Number: CovenantNumber, Width: 1, Height: 2 } && scroll is { Number: ScrollOfBloodNumber, Width: 2, Height: 2 })
        {
            analysis.State = TicketRoleState.Canonical;
        }
        else if (covenant is { Number: ScrollOfBloodNumber, Width: 1, Height: 2 } && scroll is { Number: CovenantNumber, Width: 2, Height: 2 })
        {
            analysis.State = TicketRoleState.LegacySwapped;
        }
        else
        {
            analysis.State = TicketRoleState.Custom;
            analysis.BlockReasons.Add(
                $"'{CovenantName}' is 13-{covenant.Number} {covenant.Width}x{covenant.Height} and '{ScrollOfBloodName}' is 13-{scroll.Number} {scroll.Width}x{scroll.Height}; "
                + "expected 13-50 1x2 and 13-51 2x2 (or the two swapped). The items were changed by hand, so they are left as they are.");
        }
    }

    /// <summary>
    /// Whether a drop group is the seeded one of the Covenant (one item, level 1 to 6, the seeded monster level):
    /// those follow the Covenant, any other group which names the old ticket is the host's own and stays.
    /// </summary>
    /// <param name="group">The drop group.</param>
    /// <param name="oldTicket">The definition which is the ticket before the move.</param>
    /// <returns>Whether it is a seeded one.</returns>
    internal static bool IsSeededCovenantDropGroup(DropItemGroup group, ItemDefinition oldTicket)
    {
        return group.PossibleItems.Count == 1
            && ReferenceEquals(group.PossibleItems.First(), oldTicket)
            && group.ItemLevel is >= 1 and <= 6
            && group.MinimumMonsterLevel == SeededCovenantDropLevels[group.ItemLevel.Value - 1];
    }

    /// <summary>
    /// For a database in the old roles: finds every item which would no longer fit into its grid when the old ticket
    /// (1x2) becomes the 2x2 Scroll of Blood, with the rules of the server's own storage
    /// (<c>HNMO.GameLogic.Storage</c>). The old ingredient (2x2 to 1x2) only gets smaller.
    /// </summary>
    /// <param name="context">The context.</param>
    /// <param name="gameConfiguration">The game configuration.</param>
    /// <param name="analysis">The analysis; its conflicts and notes are filled.</param>
    /// <param name="allowRelocation">Whether items which the server moves to a free slot by itself are no reason to block.</param>
    /// <returns>The task.</returns>
    internal static async ValueTask CheckGridsAsync(IContext context, GameConfiguration gameConfiguration, TicketRolesAnalysis analysis, bool allowRelocation)
    {
        // Before the move: covenant (the entity named so) is the old ticket, scroll the old ingredient.
        var oldTicket = analysis.Covenant!;
        var oldIngredient = analysis.ScrollOfBlood!;
        var lumenStore = gameConfiguration.Monsters.FirstOrDefault(monster => monster.Number == LumenNpcNumber)?.MerchantStore;

        (int Width, int Height) NewSize(Item item)
        {
            var definition = item.Definition!;
            if (ReferenceEquals(item.Definition, oldTicket))
            {
                return (oldIngredient.Width, oldIngredient.Height);
            }

            if (ReferenceEquals(item.Definition, oldIngredient))
            {
                return (oldTicket.Width, oldTicket.Height);
            }

            return (definition.Width, definition.Height);
        }

        (int Width, int Height) NewSizeInLumen(Item item) => ReferenceEquals(item.Definition, oldTicket) ? (oldTicket.Width, oldTicket.Height) : NewSize(item);

        bool IsAffected(Item item) => item.Definition is { } definition && (ReferenceEquals(definition, oldTicket) || ReferenceEquals(definition, oldIngredient));

        var handled = new HashSet<ItemStorage>(ReferenceEqualityComparer.Instance);
        foreach (var account in await context.GetAsync<Account>().ConfigureAwait(false))
        {
            var accountName = account.LoginName;
            foreach (var character in account.Characters)
            {
                if (character.Inventory is { } inventory && handled.Add(inventory) && inventory.Items.Any(IsAffected))
                {
                    var owner = $"account '{accountName}', character '{character.Name}'";
                    var grids = new List<GridSpec>
                    {
                        new("main inventory", 0, InventoryConstants.EquippableSlotsCount, InventoryConstants.GetInventorySize(0), true),
                    };
                    for (var extension = 0; extension < InventoryConstants.MaximumNumberOfExtensions; extension++)
                    {
                        var size = InventoryConstants.RowsOfOneExtension * InventoryConstants.RowSize;
                        grids.Add(new($"extension {extension + 1}", InventoryConstants.FirstExtensionItemSlotIndex + (extension * size), 0, size, extension < character.InventoryExtensions));
                    }

                    grids.Add(new("personal store", InventoryConstants.FirstStoreItemSlotIndex, 0, InventoryConstants.StoreSize, true));
                    CheckStorage(analysis, inventory, owner, grids, NewSize, allowRelocation);
                }
            }

            if (account.Vault is { } vault && handled.Add(vault) && vault.Items.Any(IsAffected))
            {
                var rows = account.IsVaultExtended ? InventoryConstants.WarehouseSize * 2 : InventoryConstants.WarehouseSize;
                CheckStorage(analysis, vault, $"account '{accountName}'", [new("vault", 0, 0, rows, true)], NewSize, allowRelocation);
            }
        }

        foreach (var shop in gameConfiguration.Monsters.Select(monster => monster.MerchantStore).OfType<ItemStorage>())
        {
            handled.Add(shop);
        }

        // Storages which belong to nobody a game server knows: vault pages which are not the one in use, items held by
        // the market or by an escrow contract (one item at slot 0).
        foreach (var storage in await context.GetAsync<ItemStorage>().ConfigureAwait(false))
        {
            if (handled.Contains(storage) || !storage.Items.Any(IsAffected))
            {
                continue;
            }

            // The owner is not known, so the smaller vault is assumed unless an item proves the extended one.
            var extended = storage.Items.Any(item => item.ItemSlot >= InventoryConstants.WarehouseSize);
            var size = extended ? InventoryConstants.WarehouseSize * 2 : InventoryConstants.WarehouseSize;
            CheckStorage(analysis, storage, "unowned storage (vault page, market or escrow)", [new("vault", 0, 0, size, true)], NewSize, allowRelocation);
        }

        // The shops: a shop which sells the old ticket gets a bigger item, too. What Lumen sells under the old ticket
        // becomes the Covenant (same size as before), see the move.
        var shops = new List<(ItemStorage Store, List<string> Names)>();
        foreach (var monster in gameConfiguration.Monsters.Where(monster => monster.MerchantStore is not null))
        {
            var existing = shops.FirstOrDefault(shop => ReferenceEquals(shop.Store, monster.MerchantStore));
            if (existing.Store is null)
            {
                shops.Add((monster.MerchantStore!, [$"{monster.Designation.ValueInNeutralLanguage} ({monster.Number})"]));
            }
            else
            {
                existing.Names.Add($"{monster.Designation.ValueInNeutralLanguage} ({monster.Number})");
            }
        }

        foreach (var (store, names) in shops)
        {
            if (!store.Items.Any(IsAffected))
            {
                continue;
            }

            if (names.Count > 1)
            {
                analysis.Notes.Add($"The shop store used by {string.Join(", ", names)} is shared; a change of one is a change of all of them.");
            }

            var isLumen = ReferenceEquals(store, lumenStore);
            CheckStorage(analysis, store, $"shop {string.Join(" / ", names)}", [new("shop", 0, 0, InventoryConstants.WarehouseRows * InventoryConstants.RowSize, true)], isLumen ? NewSizeInLumen : NewSize, allowRelocation, isShop: true);
        }
    }

    /// <summary>
    /// Describes what happens to the items which the Scroll of Blood displaces.
    /// </summary>
    /// <param name="analysis">The analysis.</param>
    /// <param name="allowRelocation">Whether the host accepted that the server moves items to a free slot.</param>
    /// <returns>The text.</returns>
    internal static string DescribeConflictPolicy(TicketRolesAnalysis analysis, bool allowRelocation)
    {
        return allowRelocation
            ? "Items which the server moves to a free slot by itself are allowed (HNMO_ILLUSION_TICKET_ALLOW_RELOCATION=1); items without room are not."
            : "Free some space (or set HNMO_ILLUSION_TICKET_ALLOW_RELOCATION=1 to let the server move items which have a free slot); nothing was deleted or changed.";
    }

    private static void CheckStorage(TicketRolesAnalysis analysis, ItemStorage storage, string owner, IReadOnlyList<GridSpec> grids, Func<Item, (int Width, int Height)> newSize, bool allowRelocation, bool isShop = false)
    {
        foreach (var grid in grids)
        {
            var items = storage.Items
                .Where(item => item.Definition is not null && item.ItemSlot >= grid.SlotOffset && item.ItemSlot < grid.SlotOffset + grid.NumberOfSlots)
                .ToList();
            if (!items.Any(item => newSize(item) != (item.Definition!.Width, item.Definition.Height)))
            {
                continue;
            }

            var before = Simulate(grid, items, item => (item.Definition!.Width, item.Definition.Height));
            var after = Simulate(grid, items, newSize);
            foreach (var displaced in after.Where(entry => !before.Any(old => ReferenceEquals(old.Item, entry.Item))))
            {
                var item = displaced.Item;
                var description = $"{item.Definition!.Name.ValueInNeutralLanguage} +{item.Level}";
                var gridName = grid.IsOpen ? grid.Name : grid.Name + " (not open yet)";
                if (!grid.IsOpen)
                {
                    analysis.Notes.Add($"{owner} / {gridName} / item {Id(item)} ({description}) / slot {item.ItemSlot}: {displaced.Reason}; the extension is not open, so nothing happens until it is.");
                    continue;
                }

                if (isShop && displaced.MovedTo is { } shopSlot)
                {
                    // A shop is configuration: its item gets the free slot (only the slot changes), whatever the host's setting.
                    analysis.Conflicts.Add(new TicketGridConflict(owner, gridName, Id(item), description, item.ItemSlot, displaced.Reason, $"the update moves it to the free slot {shopSlot}", true, Blocks: false));
                    analysis.ShopRelocations.Add(new ShopItemRelocation(Id(item), item.ItemSlot, (byte)shopSlot));
                    continue;
                }

                var blocks = !(displaced.MovedTo is not null && allowRelocation);
                analysis.Conflicts.Add(new TicketGridConflict(owner, gridName, Id(item), description, item.ItemSlot, displaced.Reason, displaced.Outcome, displaced.MovedTo is not null, blocks));
            }
        }
    }

    private static Guid Id(Item item) => item is HNMO.Persistence.IIdentifiable identifiable ? identifiable.Id : Guid.Empty;

    /// <summary>
    /// Places the items the way <c>HNMO.GameLogic.Storage</c> does when it is created, and returns those which do not fit
    /// at their own slot, with what that constructor does with them (it searches the first free place, top to bottom,
    /// left to right, going through the items which did not fit from the last to the first).
    /// </summary>
    private static List<Displaced> Simulate(GridSpec grid, IReadOnlyList<Item> items, Func<Item, (int Width, int Height)> sizeOf)
    {
        var rowSize = InventoryConstants.RowSize;
        var rows = (grid.NumberOfSlots - grid.BoxOffset) / rowSize;
        var cells = new Item?[rows, rowSize];
        var slots = new Item?[grid.NumberOfSlots];
        var unfitting = new List<(Item Item, string Reason)>();

        string? Occupant(int row, int column, int width, int height)
        {
            if (row + height > rows || column + width > rowSize)
            {
                return "extends over the edge of the grid";
            }

            for (var r = row; r < row + height; r++)
            {
                for (var c = column; c < column + width; c++)
                {
                    if (cells[r, c] is { } other)
                    {
                        return $"overlaps item {Id(other)} ({other.Definition!.Name.ValueInNeutralLanguage} +{other.Level}, slot {other.ItemSlot})";
                    }
                }
            }

            return null;
        }

        void Mark(Item item, int row, int column, int width, int height)
        {
            for (var r = row; r < row + height && r < rows; r++)
            {
                for (var c = column; c < column + width && c < rowSize; c++)
                {
                    cells[r, c] = item;
                }
            }
        }

        foreach (var item in items)
        {
            var index = item.ItemSlot - grid.SlotOffset;
            if (slots[index] is { } taker)
            {
                unfitting.Add((item, $"the slot is used by item {Id(taker)}"));
                continue;
            }

            if (index < grid.BoxOffset)
            {
                slots[index] = item;
                continue;
            }

            var (width, height) = sizeOf(item);
            var column = (index - grid.BoxOffset) % rowSize;
            var row = (index - grid.BoxOffset) / rowSize;
            if (Occupant(row, column, width, height) is { } reason)
            {
                unfitting.Add((item, reason));
                continue;
            }

            slots[index] = item;
            Mark(item, row, column, width, height);
        }

        var result = new List<Displaced>();
        for (var index = unfitting.Count - 1; index >= 0; index--)
        {
            var (item, reason) = unfitting[index];
            var (width, height) = sizeOf(item);
            int? movedTo = null;
            for (var row = 0; row < rows && movedTo is null; row++)
            {
                for (var column = 0; column < rowSize && movedTo is null; column++)
                {
                    if (Occupant(row, column, width, height) is null)
                    {
                        movedTo = (row * rowSize) + column + grid.BoxOffset + grid.SlotOffset;
                        slots[movedTo.Value - grid.SlotOffset] = item;
                        Mark(item, row, column, width, height);
                    }
                }
            }

            result.Add(new Displaced(
                item,
                reason,
                movedTo is null ? "no free place in the grid: the server could not build the storage and the player could not open it" : $"the server would move it to slot {movedTo} when the storage is built",
                movedTo));
        }

        result.Reverse();
        return result;
    }

    private sealed record GridSpec(string Name, int SlotOffset, int BoxOffset, int NumberOfSlots, bool IsOpen);

    private sealed record Displaced(Item Item, string Reason, string Outcome, int? MovedTo);
}
