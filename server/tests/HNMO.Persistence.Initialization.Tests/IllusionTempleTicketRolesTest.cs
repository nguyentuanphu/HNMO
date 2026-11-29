// <copyright file="IllusionTempleTicketRolesTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using Microsoft.Extensions.Logging.Abstractions;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.InMemory;
using IIdentifiable = HNMO.Persistence.IIdentifiable;

/// <summary>
/// The move of the Illusion Temple items (13-50 Covenant 1x2, 13-51 Scroll of Blood 2x2): which state it recognizes,
/// that it stops before changing anything when an item would not fit its grid any more or the data is customized, that
/// it repairs the temples' ticket in every state, and that the version marker is only written when it was done.
/// </summary>
[TestFixture]
internal class IllusionTempleTicketRolesTest
{
    private const byte Row = 8;

    /// <summary>The grids and the item positions which the 2x2 Scroll of Blood can collide with.</summary>
    /// <remarks>
    /// Each case: where the old ticket (1x2) lies, which 1x1 items lie around it, and what a full check says. The slots of the
    /// main inventory start at 12 (row 0, column 0), an extension of 4 rows starts at 76, the personal store at 204, the
    /// vault and the shops at 0.
    /// </remarks>
    public static IEnumerable<TestCaseData> GridCases()
    {
        // kind, ticket slot, 1x1 neighbours, extensions of the character, expected displaced slots (default policy), can they all be moved
        // The ticket is 1 wide and 2 tall now and 2x2 after the move: only its width (and the cells right of it) matter.
        var allButOne = Enumerable.Range(13, 63).Where(slot => slot != 20).ToArray();
        yield return new TestCaseData("inventory", (byte)12, Array.Empty<int>(), 0, Array.Empty<int>(), true).SetName("inventory: the ticket fits, nothing near it");
        yield return new TestCaseData("inventory", (byte)60, Array.Empty<int>(), 0, Array.Empty<int>(), true).SetName("inventory: second last row, column 0, fits");
        yield return new TestCaseData("inventory", (byte)12, new[] { 13 }, 0, new[] { 13 }, true).SetName("inventory: a neighbour right of it collides");
        yield return new TestCaseData("inventory", (byte)12, new[] { 21 }, 0, new[] { 21 }, true).SetName("inventory: a neighbour right of its second row collides");
        yield return new TestCaseData("inventory", (byte)12, new[] { 22 }, 0, Array.Empty<int>(), true).SetName("inventory: a neighbour two cells away is fine");
        yield return new TestCaseData("inventory", (byte)19, Array.Empty<int>(), 0, new[] { 19 }, true).SetName("inventory: last column, no room to the right");
        yield return new TestCaseData("inventory", (byte)67, Array.Empty<int>(), 0, new[] { 67 }, true).SetName("inventory: last column of the second last row");
        yield return new TestCaseData("extension", (byte)(76 + 16), Array.Empty<int>(), 1, Array.Empty<int>(), true).SetName("extension: the lower rows of an open extension fit");
        yield return new TestCaseData("extension", (byte)(76 + 23), Array.Empty<int>(), 1, new[] { 99 }, true).SetName("extension: last column of an open extension (boundary)");
        yield return new TestCaseData("extension", (byte)(76 + 23), Array.Empty<int>(), 0, Array.Empty<int>(), true).SetName("extension: the same slot in an extension which is not open is only noted");
        yield return new TestCaseData("inventory", (byte)12, allButOne, 0, new[] { 13, 21 }, false).SetName("inventory: full grid, no free cell for the displaced items");
        yield return new TestCaseData("store", (byte)(204 + 7), Array.Empty<int>(), 0, new[] { 211 }, true).SetName("personal store: last column");
        yield return new TestCaseData("store", (byte)(204 + 16), new[] { 204 + 17 }, 0, new[] { 221 }, true).SetName("personal store: neighbour collides");
        yield return new TestCaseData("vault", (byte)0, Array.Empty<int>(), 0, Array.Empty<int>(), true).SetName("vault: the first slot");
        yield return new TestCaseData("vault", (byte)(13 * Row), Array.Empty<int>(), 0, Array.Empty<int>(), true).SetName("vault: second last row fits");
        yield return new TestCaseData("vault", (byte)(13 * Row + 7), Array.Empty<int>(), 0, new[] { 111 }, true).SetName("vault: last column");
        yield return new TestCaseData("vault page", (byte)(13 * Row + 7), Array.Empty<int>(), 0, new[] { 111 }, true).SetName("vault page of unknown owner: last column");
        yield return new TestCaseData("held", (byte)0, Array.Empty<int>(), 0, Array.Empty<int>(), true).SetName("held by the market or escrow: one item at slot 0 fits");
    }

    /// <summary>Items which would be displaced stop the move before anything is changed; every other grid case lets it run.</summary>
    /// <param name="kind">Where the items lie.</param>
    /// <param name="ticketSlot">The slot of the old ticket (1x2).</param>
    /// <param name="neighbours">The slots of the 1x1 items around it.</param>
    /// <param name="extensions">The number of open extensions of the character.</param>
    /// <param name="displacedSlots">The slots of the items which the bigger Scroll of Blood displaces.</param>
    /// <param name="canBeMoved">Whether the server finds a free place for all of them.</param>
    /// <returns>The task.</returns>
    [TestCaseSource(nameof(GridCases))]
    public async Task LegacyRolesAreOnlyMovedWhenEveryGridHasRoomAsync(string kind, byte ticketSlot, int[] neighbours, int extensions, int[] displacedSlots, bool canBeMoved)
    {
        var fixture = await Fixture.CreateLegacyAsync(2).ConfigureAwait(false);
        var storage = fixture.AddStorage(kind, extensions, out var owned);
        var ticket = fixture.Put(storage, fixture.OldTicket, ticketSlot, 2);
        var fillers = neighbours.Select(slot => fixture.Put(storage, fixture.Filler, (byte)slot, 1)).ToList();
        var before = fixture.Snapshot();
        var itemRows = fixture.AllItems.Select(item => (item, item.ItemSlot, item.Definition, item.Level)).ToList();

        var blocked = displacedSlots.Length > 0;
        var update = new IllusionTempleDataUpdatePlugIn { AllowRelocation = false };
        if (blocked)
        {
            var ex = Assert.ThrowsAsync<ConfigurationUpdateBlockedException>(() => update.ApplyUpdateAsync(fixture.Context, fixture.Config).AsTask());
            Assert.Multiple(() =>
            {
                foreach (var slot in displacedSlots)
                {
                    Assert.That(ex!.Report, Does.Contain($"slot {slot}"), $"the report names slot {slot}");
                }

                Assert.That(ex!.Report, Does.Contain("item "), "the report names the item id");
                Assert.That(fixture.Marker.Version, Is.EqualTo(2), "the marker is not written");
                Assert.That(fixture.Snapshot(), Is.EqualTo(before), "nothing of the configuration is changed");
                Assert.That(fixture.AllItems.Select(item => (item, item.ItemSlot, item.Definition, item.Level)), Is.EqualTo(itemRows), "no item is touched, moved or removed");
            });

            // The host accepts that the server moves the items which have a free place: only those without any place stay a reason to stop.
            var lenient = new IllusionTempleDataUpdatePlugIn { AllowRelocation = true };
            if (canBeMoved)
            {
                await lenient.ApplyUpdateAsync(fixture.Context, fixture.Config).ConfigureAwait(false);
                Assert.That(fixture.Marker.Version, Is.EqualTo(4));
                Assert.That(fixture.OldTicket.Name.ValueInNeutralLanguage, Is.EqualTo("Scroll of Blood"));
                Assert.That(fixture.AllItems.Select(item => (item, item.ItemSlot, item.Definition, item.Level)), Is.EqualTo(itemRows), "the update itself moves no item");
            }
            else
            {
                Assert.ThrowsAsync<ConfigurationUpdateBlockedException>(() => lenient.ApplyUpdateAsync(fixture.Context, fixture.Config).AsTask());
                Assert.That(fixture.Marker.Version, Is.EqualTo(2));
                Assert.That(fixture.Snapshot(), Is.EqualTo(before));
            }
        }
        else
        {
            await update.ApplyUpdateAsync(fixture.Context, fixture.Config).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(fixture.Marker.Version, Is.EqualTo(4));
                Assert.That(fixture.OldTicket.Name.ValueInNeutralLanguage, Is.EqualTo("Scroll of Blood"));
                Assert.That((fixture.OldTicket.Width, fixture.OldTicket.Height), Is.EqualTo(((byte)2, (byte)2)));
                Assert.That(ticket.Definition, Is.SameAs(fixture.OldTicket));
                Assert.That(fixture.AllItems.Select(item => (item, item.ItemSlot, item.Definition, item.Level)), Is.EqualTo(itemRows));
            });
        }

        _ = owned;
        _ = fillers;
    }

    /// <summary>
    /// A shop item which the bigger Scroll of Blood displaces is configuration, not a player's property: the update gives it a
    /// free slot (only the slot changes) without the host's setting, and a second run changes nothing.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DisplacedShopItemsAreMovedToFreeSlotsByDefaultAsync()
    {
        var fixture = await Fixture.CreateLegacyAsync(2).ConfigureAwait(false);
        var storage = fixture.AddStorage("shop", 0, out _);
        fixture.Put(storage, fixture.OldTicket, 7, 2); // last column: 2 wide does not fit any more
        var neighbour = fixture.Put(storage, fixture.Filler, 15, 0); // a neighbour which stays where it is
        var itemsBefore = storage.Items.Select(item => (item, item.Definition, item.Level, item.Durability)).ToList();
        var slotsBefore = storage.Items.ToDictionary(item => item, item => item.ItemSlot);

        var update = new IllusionTempleDataUpdatePlugIn { AllowRelocation = false };
        await update.ApplyUpdateAsync(fixture.Context, fixture.Config).ConfigureAwait(false);

        var slots = storage.Items.Select(item => item.ItemSlot).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(fixture.Marker.Version, Is.EqualTo(4));
            Assert.That(storage.Items, Has.Count.EqualTo(2), "every shop item is still there");
            Assert.That(storage.Items.Select(item => (item, item.Definition, item.Level, item.Durability)), Is.EqualTo(itemsBefore), "only the slot may change");
            Assert.That(slots, Is.Unique);
            Assert.That(slots.All(slot => slot < 120), Is.True, "inside the shop");
            Assert.That(storage.Items.Any(item => item.ItemSlot != slotsBefore[item]), Is.True, "the displaced item got another slot");
            Assert.That(update.LastReport, Does.Contain("moves it to the free slot"));
            Assert.That(update.LastReport.Split("item " + ((IIdentifiable)storage.Items.First(item => item.Definition == fixture.OldTicket)).Id).Length, Is.EqualTo(2), "each conflict is listed once");
        });

        // Placed one by one the way the server builds the shop, nothing overlaps: the 2x2 ticket and the filler.
        var ticket = storage.Items.Single(item => item.Definition == fixture.OldTicket);
        var cells = new HashSet<int>();
        foreach (var item in storage.Items)
        {
            var width = item.Definition!.Width;
            var height = item.Definition.Height;
            if (item.Definition == fixture.OldTicket)
            {
                width = 2;
                height = 2;
            }

            for (var row = 0; row < height; row++)
            {
                for (var column = 0; column < width; column++)
                {
                    Assert.That((item.ItemSlot % 8) + column, Is.LessThan(8), "not over the edge");
                    Assert.That(cells.Add(((item.ItemSlot / 8) + row) * 8 + (item.ItemSlot % 8) + column), Is.True, "no overlap");
                }
            }
        }

        _ = ticket;
        _ = neighbour;

        // Again: nothing changes any more.
        var after = fixture.Snapshot();
        var slotsAfter = storage.Items.Select(item => item.ItemSlot).ToList();
        await update.ApplyUpdateAsync(fixture.Context, fixture.Config).ConfigureAwait(false);
        Assert.That(fixture.Snapshot(), Is.EqualTo(after));
        Assert.That(storage.Items.Select(item => item.ItemSlot), Is.EqualTo(slotsAfter));
    }

    /// <summary>
    /// The shop of Lumen of a default 1.0.1 database (the Scroll of Blood +6 at slot 58, an armor at slot 65 which then overlaps it)
    /// no longer stops the update: the armor gets a free slot, the shop keeps all its items, and a second run changes nothing.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LumensShopConflictOfADefaultLegacyDatabaseIsMovedAsync()
    {
        var fixture = await Fixture.CreateLegacyAsync(2).ConfigureAwait(false);
        var lumen = fixture.Config.Monsters.Single(monster => monster.Number == 255).MerchantStore!;
        var armor = fixture.Config.Items.Single(item => item is { Group: 13, Number: 29 });
        foreach (var seeded in lumen.Items.ToList())
        {
            lumen.Items.Remove(seeded); // the layout which makes the conflict of a default 1.0.1 database
        }

        fixture.Put(lumen, fixture.Filler, 59, 0); // keeps the old 2x2 Scroll of Blood from fitting at 58 before the move
        var scroll = fixture.Put(lumen, fixture.OldIngredient, 58, 6);
        var guardsman = fixture.Put(lumen, armor, 65, 0);
        var itemCount = lumen.Items.Count;
        var priced = lumen.Items.Select(item => (item, item.Definition, item.Level, item.Durability)).ToList();

        var update = new IllusionTempleDataUpdatePlugIn { AllowRelocation = false };
        await update.ApplyUpdateAsync(fixture.Context, fixture.Config).ConfigureAwait(false);

        var slots = lumen.Items.Select(item => item.ItemSlot).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(fixture.Marker.Version, Is.EqualTo(4));
            Assert.That(lumen.Items, Has.Count.EqualTo(itemCount), "every shop item is still there");
            Assert.That(guardsman.ItemSlot, Is.Not.EqualTo(65), "the displaced armor got a free slot");
            Assert.That(scroll.ItemSlot, Is.EqualTo(58), "the item which stays is not moved");
            Assert.That(slots, Is.Unique);
            Assert.That(priced.All(entry => entry.item.Level == entry.Level && entry.item.Durability == entry.Durability), Is.True);
        });

        var report = update.LastReport;
        var again = lumen.Items.Select(item => item.ItemSlot).ToList();
        await update.ApplyUpdateAsync(fixture.Context, fixture.Config).ConfigureAwait(false);
        Assert.That(lumen.Items.Select(item => item.ItemSlot), Is.EqualTo(again));
        _ = report;
    }

    /// <summary>The report lists each conflict once and names the ones which stop the update.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EachConflictIsReportedOnceAsync()
    {
        var fixture = await Fixture.CreateLegacyAsync(2).ConfigureAwait(false);
        var storage = fixture.AddStorage("inventory", 0, out _);
        var ticket = fixture.Put(storage, fixture.OldTicket, 19, 1);

        var ex = Assert.ThrowsAsync<ConfigurationUpdateBlockedException>(() => new IllusionTempleDataUpdatePlugIn().ApplyUpdateAsync(fixture.Context, fixture.Config).AsTask());

        var id = ((IIdentifiable)ticket).Id.ToString();
        Assert.That(ex!.Report.Split(id).Length - 1, Is.EqualTo(1), ex.Report);
        Assert.That(ex.Report, Does.Contain("[stops the update]"));
    }

    /// <summary>A shop without any free slot for the displaced item still stops the update, and nothing is changed.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AShopWithoutFreeSlotStillBlocksAsync()
    {
        var fixture = await Fixture.CreateLegacyAsync(2).ConfigureAwait(false);
        var storage = fixture.AddStorage("shop", 0, out _);
        fixture.Put(storage, fixture.OldTicket, 7, 1);
        for (var slot = 0; slot < 120; slot++)
        {
            if (slot != 7)
            {
                fixture.Put(storage, fixture.Filler, (byte)slot, 0);
            }
        }

        var before = fixture.Snapshot();
        var slotsBefore = storage.Items.Select(item => item.ItemSlot).ToList();

        var ex = Assert.ThrowsAsync<ConfigurationUpdateBlockedException>(() => new IllusionTempleDataUpdatePlugIn().ApplyUpdateAsync(fixture.Context, fixture.Config).AsTask());

        Assert.Multiple(() =>
        {
            Assert.That(ex!.Report, Does.Contain("no free place"));
            Assert.That(fixture.Marker.Version, Is.EqualTo(2));
            Assert.That(fixture.Snapshot(), Is.EqualTo(before));
            Assert.That(storage.Items.Select(item => item.ItemSlot), Is.EqualTo(slotsBefore));
        });
    }

    /// <summary>A player grid conflict still blocks by default, even when a shop conflict is moved automatically.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PlayerGridConflictStillBlocksWhileAShopIsMovedAsync()
    {
        var fixture = await Fixture.CreateLegacyAsync(2).ConfigureAwait(false);
        var shop = fixture.AddStorage("shop", 0, out _);
        fixture.Put(shop, fixture.OldTicket, 7, 2);
        var inventory = fixture.AddStorage("inventory", 0, out _);
        fixture.Put(inventory, fixture.OldTicket, 19, 1);
        var before = fixture.Snapshot();
        var shopSlots = shop.Items.Select(item => item.ItemSlot).ToList();

        Assert.ThrowsAsync<ConfigurationUpdateBlockedException>(() => new IllusionTempleDataUpdatePlugIn { AllowRelocation = false }.ApplyUpdateAsync(fixture.Context, fixture.Config).AsTask());

        Assert.Multiple(() =>
        {
            Assert.That(fixture.Marker.Version, Is.EqualTo(2));
            Assert.That(fixture.Snapshot(), Is.EqualTo(before));
            Assert.That(shop.Items.Select(item => item.ItemSlot), Is.EqualTo(shopSlots), "a blocked update moves nothing, not even a shop item");
        });
    }

    /// <summary>Two old tickets next to each other (1x2 each) can't both stay as 2x2.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TwoOverlappingTicketsStopTheMoveAsync()
    {
        var fixture = await Fixture.CreateLegacyAsync(2).ConfigureAwait(false);
        var storage = fixture.AddStorage("inventory", 0, out _);
        var first = fixture.Put(storage, fixture.OldTicket, 12, 1);
        var second = fixture.Put(storage, fixture.OldTicket, 13, 2);
        var before = fixture.Snapshot();

        var ex = Assert.ThrowsAsync<ConfigurationUpdateBlockedException>(() => new IllusionTempleDataUpdatePlugIn().ApplyUpdateAsync(fixture.Context, fixture.Config).AsTask());

        Assert.Multiple(() =>
        {
            Assert.That(ex!.Report, Does.Contain(((IIdentifiable)second).Id.ToString()), "the second ticket is the one which does not fit");
            Assert.That(ex.Report, Does.Contain("overlaps item " + ((IIdentifiable)first).Id));
            Assert.That(fixture.Marker.Version, Is.EqualTo(2));
            Assert.That(fixture.Snapshot(), Is.EqualTo(before));
            Assert.That(storage.Items, Has.Count.EqualTo(2));
        });
    }

    /// <summary>
    /// The old ingredient (2x2, becoming the 1x2 Covenant) only gets smaller: it never stops the move, wherever it lies.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TheShrinkingIngredientNeverStopsTheMoveAsync()
    {
        var fixture = await Fixture.CreateLegacyAsync(2).ConfigureAwait(false);
        var storage = fixture.AddStorage("inventory", 4, out _);
        fixture.Put(storage, fixture.OldIngredient, 12, 3);
        fixture.Put(storage, fixture.OldIngredient, 18, 4); // last column minus one: a 2x2 fits, a 1x2 too
        fixture.Put(storage, fixture.OldIngredient, 76 + 30, 1);

        await new IllusionTempleDataUpdatePlugIn().ApplyUpdateAsync(fixture.Context, fixture.Config).ConfigureAwait(false);

        Assert.That(fixture.Marker.Version, Is.EqualTo(4));
        Assert.That((fixture.OldIngredient.Name.ValueInNeutralLanguage, fixture.OldIngredient.Width, fixture.OldIngredient.Height), Is.EqualTo(("Illusion Sorcerer Covenant", (byte)1, (byte)2)));
    }

    /// <summary>
    /// A shop which the host made to sell the old ticket gets a bigger item; a shop which sells what Lumen sells (the Covenant) does not.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LumenKeepsSellingTheCovenantAndASharedStoreIsReportedAsync()
    {
        var fixture = await Fixture.CreateLegacyAsync(2).ConfigureAwait(false);
        var lumenStore = fixture.Config.Monsters.Single(monster => monster.Number == 255).MerchantStore!;
        var other = fixture.Config.Monsters.First(monster => monster.Number != 255 && monster.MerchantStore is not null && !ReferenceEquals(monster.MerchantStore, lumenStore));
        other.MerchantStore = lumenStore; // another NPC shares the shop of Lumen
        var lumenItems = lumenStore.Items.Where(item => ReferenceEquals(item.Definition, fixture.OldIngredient)).ToList();
        Assert.That(lumenItems, Is.Not.Empty, "the seeded shop of a database of the old roles sells the entity which becomes the Covenant");
        // A database from the version before the numbers were swapped: Lumen sold the entity which was named Covenant.
        foreach (var item in lumenItems)
        {
            item.Definition = fixture.OldTicket;
        }

        var update = new IllusionTempleDataUpdatePlugIn();
        await update.ApplyUpdateAsync(fixture.Context, fixture.Config).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(lumenStore.Items.Where(item => lumenItems.Contains(item)).Select(item => item.Definition), Has.All.SameAs(fixture.OldIngredient));
            Assert.That(fixture.OldIngredient.Name.ValueInNeutralLanguage, Is.EqualTo("Illusion Sorcerer Covenant"));
            Assert.That(update.LastReport, Does.Contain("shared"), "the shared shop is reported");
        });
    }

    /// <summary>
    /// Seeded Covenant drops follow the Covenant; a group of the host's own which names the old ticket, and any entry which
    /// names the old ingredient directly, stay as they are.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OnlySeededCovenantDropGroupsFollowTheCovenantAsync()
    {
        var fixture = await Fixture.CreateLegacyAsync(2).ConfigureAwait(false);
        var seeded = fixture.Config.DropItemGroups.Where(group => group.PossibleItems.Contains(fixture.OldTicket)).ToList();
        Assert.That(seeded, Has.Count.EqualTo(6));
        var custom = fixture.Context.CreateNew<DropItemGroup>();
        custom.Chance = 0.5;
        custom.ItemLevel = 9;
        custom.MinimumMonsterLevel = 10;
        custom.PossibleItems.Add(fixture.OldTicket); // the host wants tickets from here
        fixture.Config.DropItemGroups.Add(custom);
        var mixed = fixture.Context.CreateNew<DropItemGroup>();
        mixed.ItemLevel = 1;
        mixed.MinimumMonsterLevel = 70;
        mixed.PossibleItems.Add(fixture.OldTicket);
        mixed.PossibleItems.Add(fixture.Filler);
        fixture.Config.DropItemGroups.Add(mixed);
        var direct = fixture.Context.CreateNew<DropItemGroup>();
        direct.ItemLevel = 2;
        direct.MinimumMonsterLevel = 76;
        direct.PossibleItems.Add(fixture.OldIngredient); // names the 13-50 entity directly
        fixture.Config.DropItemGroups.Add(direct);

        var update = new IllusionTempleDataUpdatePlugIn();
        await update.ApplyUpdateAsync(fixture.Context, fixture.Config).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(seeded.Select(group => group.PossibleItems.Single()), Has.All.SameAs(fixture.OldIngredient), "the seeded Covenant drops follow the Covenant");
            Assert.That(custom.PossibleItems.Single(), Is.SameAs(fixture.OldTicket), "the host's group keeps the item which opens the temple");
            Assert.That(mixed.PossibleItems, Has.Count.EqualTo(2));
            Assert.That(mixed.PossibleItems, Does.Contain(fixture.OldTicket));
            Assert.That(direct.PossibleItems.Single(), Is.SameAs(fixture.OldIngredient));
            Assert.That(update.LastReport, Does.Contain("left as it is"));
        });
    }

    /// <summary>
    /// Every state of the temples' ticket: the default seeds which ask for the Covenant are repaired in any state (also when the
    /// definitions are right already, as on a database which ran the earlier draft), the host's own choices and the free ticket stay.
    /// </summary>
    /// <param name="installedVersion">The installed version of the update, or -1 for no marker, 0 for a marker of version 0.</param>
    /// <returns>The task.</returns>
    [TestCase(-1)]
    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    [TestCase(4)]
    public async Task DefaultTicketBindingsAreRepairedInEveryStateAndCustomOnesKeptAsync(int installedVersion)
    {
        var fixture = await Fixture.CreateCanonicalAsync().ConfigureAwait(false);
        var covenant = fixture.OldIngredient; // canonical: 13-50
        var scroll = fixture.OldTicket; // canonical: 13-51
        var temples = fixture.Temples.OrderBy(temple => temple.GameLevel).ToList();
        foreach (var temple in temples)
        {
            temple.TicketItem = covenant; // wrong: the Covenant is the ingredient
        }

        var customTicket = fixture.Config.Items.Single(item => item is { Group: 13, Number: 18 });
        temples[4].TicketItem = customTicket; // level 5: the host chose another ticket
        temples[3].TicketItemLevel = 9; // level 4: the host chose another ticket level
        ((IIdentifiable)temples[2]).Id = Guid.NewGuid(); // level 3: not the seeded definition any more
        temples[1].TicketItem = null; // level 2: the host removed the ticket
        var freeTickets = temples.Select(temple => temple.FreeTicketItem).ToList();
        var minimums = temples.Select(temple => (temple.MinimumPlayerCount, temple.MaximumPlayerCount, temple.EntranceFee)).ToList();
        await fixture.SetMarkerAsync(installedVersion).ConfigureAwait(false);

        var update = new IllusionTempleDataUpdatePlugIn();
        await update.ApplyUpdateAsync(fixture.Context, fixture.Config).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(temples[0].TicketItem, Is.SameAs(scroll), "level 1: default seed, repaired");
            Assert.That(temples[5].TicketItem, Is.SameAs(scroll), "level 6: default seed, repaired");
            Assert.That(temples[1].TicketItem, Is.Null, "level 2: no ticket stays");
            Assert.That(temples[2].TicketItem, Is.SameAs(covenant), "level 3: changed id stays");
            Assert.That(temples[3].TicketItem, Is.SameAs(covenant), "level 4: changed ticket level stays");
            Assert.That(temples[3].TicketItemLevel, Is.EqualTo(9));
            Assert.That(temples[4].TicketItem, Is.SameAs(customTicket), "level 5: own ticket stays");
            Assert.That(temples.Select(temple => temple.FreeTicketItem), Is.EqualTo(freeTickets), "the free ticket is never touched");
            Assert.That(temples.Select(temple => (temple.MinimumPlayerCount, temple.MaximumPlayerCount, temple.EntranceFee)), Is.EqualTo(minimums));
            Assert.That(fixture.Marker.Version, Is.EqualTo(4));
            Assert.That(update.LastReport, Does.Contain("kept as it is"));

            // The definitions were right already and are not changed.
            Assert.That((covenant.Number, covenant.Width, covenant.Height), Is.EqualTo(((short)50, (byte)1, (byte)2)));
            Assert.That((scroll.Number, scroll.Width, scroll.Height), Is.EqualTo(((short)51, (byte)2, (byte)2)));
        });

        // Again: nothing changes any more.
        var after = fixture.Snapshot();
        await update.ApplyUpdateAsync(fixture.Context, fixture.Config).ConfigureAwait(false);
        Assert.That(fixture.Snapshot(), Is.EqualTo(after));
    }

    /// <summary>The free ticket 13-61 of every temple is kept when the roles are moved.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TheFreeTicketSurvivesTheMoveAsync()
    {
        var fixture = await Fixture.CreateLegacyAsync(2).ConfigureAwait(false);
        var free = fixture.Config.Items.Single(item => item is { Group: 13, Number: 61 });
        Assert.That(fixture.Temples.Select(temple => temple.FreeTicketItem), Has.All.SameAs(free));

        await new IllusionTempleDataUpdatePlugIn().ApplyUpdateAsync(fixture.Context, fixture.Config).ConfigureAwait(false);

        Assert.That(fixture.Temples.Select(temple => temple.FreeTicketItem), Has.All.SameAs(free));
        Assert.That(fixture.Temples.Select(temple => temple.TicketItem), Has.All.SameAs(fixture.OldTicket));
    }

    /// <summary>
    /// From the version before the numbers were swapped (version 0: the Covenant was 13-50 and the ticket by its name, the temples
    /// ask for it) to the version now: the definitions have the client's numbers already, only what asks for them is wrong.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ADatabaseWithTheClientsNumbersButTheOldRolesGetsTheRightTicketAsync()
    {
        var fixture = await Fixture.CreateCanonicalAsync().ConfigureAwait(false);
        foreach (var temple in fixture.Temples)
        {
            temple.TicketItem = fixture.OldIngredient;
        }

        var owned = fixture.AddStorage("inventory", 0, out _);
        var oldTickets = fixture.Put(owned, fixture.OldIngredient, 12, 3); // a player's Covenant which opened the temple before
        await fixture.SetMarkerAsync(-1).ConfigureAwait(false);

        var update = new IllusionTempleDataUpdatePlugIn();
        await update.ApplyUpdateAsync(fixture.Context, fixture.Config).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(fixture.Temples.Select(temple => temple.TicketItem), Has.All.SameAs(fixture.OldTicket), "the temples ask for the Scroll of Blood");
            Assert.That(oldTickets.Definition, Is.SameAs(fixture.OldIngredient), "the player's item is not converted: it is a Covenant (the ingredient) as the client names it");
            Assert.That(oldTickets.Level, Is.EqualTo(3));
            Assert.That(fixture.Marker.Version, Is.EqualTo(4));
        });
    }

    /// <summary>Customized or unknown items are left alone and the update stays pending (no marker).</summary>
    /// <param name="customization">What the host changed.</param>
    /// <returns>The task.</returns>
    [TestCase("covenant-renamed")]
    [TestCase("scroll-missing")]
    [TestCase("two-covenants")]
    [TestCase("covenant-bigger")]
    [TestCase("scroll-other-number")]
    public async Task CustomizedItemsAreLeftAloneAndTheMarkerIsNotWrittenAsync(string customization)
    {
        var fixture = await Fixture.CreateLegacyAsync(2).ConfigureAwait(false);
        switch (customization)
        {
            case "covenant-renamed":
                fixture.OldTicket.Name = fixture.Filler.Name;
                break;
            case "scroll-missing":
                fixture.Config.Items.Remove(fixture.OldIngredient);
                break;
            case "two-covenants":
                var copy = fixture.Context.CreateNew<ItemDefinition>();
                copy.Group = 13;
                copy.Number = 99;
                copy.Name = fixture.OldTicket.Name;
                fixture.Config.Items.Add(copy);
                break;
            case "covenant-bigger":
                fixture.OldTicket.Width = 2;
                break;
            case "scroll-other-number":
                fixture.OldIngredient.Number = 77;
                break;
        }

        var before = fixture.Snapshot();
        var update = new IllusionTempleDataUpdatePlugIn();
        var ex = Assert.ThrowsAsync<ConfigurationUpdateBlockedException>(() => update.ApplyUpdateAsync(fixture.Context, fixture.Config).AsTask());

        Assert.Multiple(() =>
        {
            Assert.That(ex!.Report, Does.Contain("state of 13-50 / 13-51"));
            Assert.That(fixture.Marker.Version, Is.EqualTo(2));
            Assert.That(fixture.Snapshot(), Is.EqualTo(before));
        });
    }

    /// <summary>The service skips a blocked update, goes on, and keeps the update pending.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TheUpdateServiceKeepsABlockedUpdatePendingAndAppliesTheOthersAsync()
    {
        var fixture = await Fixture.CreateLegacyAsync(2).ConfigureAwait(false);
        var storage = fixture.AddStorage("inventory", 0, out _);
        fixture.Put(storage, fixture.OldTicket, 19, 1); // last column
        var update = new IllusionTempleDataUpdatePlugIn();
        var other = new ZenLossBagOnlyUpdatePlugIn();
        var otherMarker = fixture.Context.GetAsync<ConfigurationUpdate>().AsTask().Result.SingleOrDefault(entry => entry.Key == other.Key);
        if (otherMarker is not null)
        {
            otherMarker.Version = 0;
        }

        var service = new DataUpdateService(fixture.Provider, new HNMO.PlugIns.PlugInManager(null, new NullLoggerFactory(), null, null));
        var progress = new List<(Guid, bool)>();
        await service.ApplyUpdatesAsync([update, other], new Progress<(Guid, bool)>(progress.Add)).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(service.BlockedUpdates, Has.Count.EqualTo(1));
            Assert.That(service.BlockedUpdates[0].UpdateName, Is.EqualTo(IllusionTempleDataUpdatePlugIn.PlugInName));
            Assert.That(service.BlockedUpdates[0].Report, Does.Contain("slot 19"));
        });

        // A new context sees what was saved: the Illusion Temple marker is still 2 (pending), nothing of it was written.
        using var reread = fixture.Provider.CreateNewContext();
        var markers = (await reread.GetAsync<ConfigurationUpdate>().ConfigureAwait(false)).ToList();
        Assert.That(markers.Single(entry => entry.Key == update.Key).Version, Is.EqualTo(2));
        Assert.That(markers.Single(entry => entry.Key == other.Key).Version, Is.EqualTo(other.Version));
    }

    /// <summary>
    /// The numbers of both items stay as they are, so everything that names an item by group and number (stored market and escrow
    /// snapshots, gift codes, the state files) finds the same definition, with the same function, before and after.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LookupsByGroupAndNumberFindTheSameDefinitionBeforeAndAfterAsync()
    {
        var fixture = await Fixture.CreateLegacyAsync(2).ConfigureAwait(false);
        var before = new[] { 50, 51 }.Select(number => fixture.Config.Items.Single(item => item.Group == 13 && item.Number == number)).Select(item => (item, ((IIdentifiable)item).Id)).ToList();

        await new IllusionTempleDataUpdatePlugIn().ApplyUpdateAsync(fixture.Context, fixture.Config).ConfigureAwait(false);

        var after = new[] { 50, 51 }.Select(number => fixture.Config.Items.Single(item => item.Group == 13 && item.Number == number)).Select(item => (item, ((IIdentifiable)item).Id)).ToList();
        Assert.That(after, Is.EqualTo(before));

        // The old ticket (13-51, named Covenant) is the Scroll of Blood which opens the temple; 13-50 is the ingredient of the mix.
        Assert.That(fixture.Config.Items.Single(item => item is { Group: 13, Number: 51 }).Name.ValueInNeutralLanguage, Is.EqualTo("Scroll of Blood"));
        Assert.That(fixture.Temples.Select(temple => temple.TicketItem?.Number), Has.All.EqualTo((short)51));
    }

    /// <summary>
    /// The moved definitions are the same, property by property, as those of a new database: what the move leaves behind is
    /// what a new installation has.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MovedDefinitionsEqualTheDefinitionsOfANewDatabaseAsync()
    {
        var fixture = await Fixture.CreateLegacyAsync(2).ConfigureAwait(false);
        var fresh = await Fixture.CreateCanonicalAsync().ConfigureAwait(false);

        await new IllusionTempleDataUpdatePlugIn().ApplyUpdateAsync(fixture.Context, fixture.Config).ConfigureAwait(false);

        foreach (var number in new short[] { 50, 51 })
        {
            var moved = fixture.Config.Items.Single(item => item is { Group: 13 } && item.Number == number);
            var created = fresh.Config.Items.Single(item => item is { Group: 13 } && item.Number == number);
            Assert.Multiple(() =>
            {
                Assert.That(moved.Name.ValueInNeutralLanguage, Is.EqualTo(created.Name.ValueInNeutralLanguage), $"13-{number} name");
                Assert.That((moved.Width, moved.Height, moved.DropsFromMonsters, moved.DropLevel, moved.MaximumItemLevel, moved.Durability, moved.Value), Is.EqualTo((created.Width, created.Height, created.DropsFromMonsters, created.DropLevel, created.MaximumItemLevel, created.Durability, created.Value)), $"13-{number} properties");
                Assert.That(((IIdentifiable)moved).Id, Is.EqualTo(((IIdentifiable)created).Id), $"13-{number} id");
            });
        }

        // The seeded drop groups too: Covenant +1..+6 from the same monster levels.
        var covenant = fixture.Config.Items.Single(item => item is { Group: 13, Number: 50 });
        var freshCovenant = fresh.Config.Items.Single(item => item is { Group: 13, Number: 50 });
        Assert.That(
            fixture.Config.DropItemGroups.Where(group => group.PossibleItems.Contains(covenant)).Select(group => (group.ItemLevel, group.MinimumMonsterLevel)).OrderBy(x => x.ItemLevel),
            Is.EqualTo(fresh.Config.DropItemGroups.Where(group => group.PossibleItems.Contains(freshCovenant)).Select(group => (group.ItemLevel, group.MinimumMonsterLevel)).OrderBy(x => x.ItemLevel)));
    }

    /// <summary>One state, one fixture: a database in memory, the update's marker, and helpers to put items into storages.</summary>
    private sealed class Fixture
    {
        private readonly List<ItemStorage> _storages = [];

        private int _accounts;

        private Fixture(InMemoryPersistenceContextProvider provider, IContext context, GameConfiguration config)
        {
            this.Provider = provider;
            this.Context = context;
            this.Config = config;
            this.OldTicket = config.Items.Single(item => item is { Group: 13, Number: 51 });
            this.OldIngredient = config.Items.Single(item => item is { Group: 13, Number: 50 });
            this.Filler = config.Items.First(item => item.Width == 1 && item.Height == 1 && item.Group == 14);
        }

        public InMemoryPersistenceContextProvider Provider { get; }

        public IContext Context { get; }

        public GameConfiguration Config { get; }

        /// <summary>Gets the definition at 13-51 (the ticket in the new roles, the 1x2 "Covenant" in the old ones).</summary>
        public ItemDefinition OldTicket { get; }

        /// <summary>Gets the definition at 13-50 (the Covenant in the new roles, the 2x2 "Scroll of Blood" in the old ones).</summary>
        public ItemDefinition OldIngredient { get; }

        public ItemDefinition Filler { get; }

        public ConfigurationUpdate Marker => this.Context.GetAsync<ConfigurationUpdate>().AsTask().Result.Single(entry => entry.Key == new IllusionTempleDataUpdatePlugIn().Key);

        public IEnumerable<Item> AllItems => this._storages.SelectMany(storage => storage.Items);

        public IEnumerable<MiniGameDefinition> Temples => this.Config.MiniGameDefinitions.Where(definition => definition.Type == MiniGameType.IllusionTemple);

        public static async Task<Fixture> CreateCanonicalAsync()
        {
            var provider = new InMemoryPersistenceContextProvider();
            await new VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory()).CreateInitialDataAsync(1, true).ConfigureAwait(false);
            var context = provider.CreateNewContext();
            var config = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
            return new Fixture(provider, context, config);
        }

        /// <summary>Creates a database of the roles of before (as the initializer of the previous version made it).</summary>
        /// <param name="installedVersion">The installed version of the update.</param>
        /// <returns>The fixture.</returns>
        public static async Task<Fixture> CreateLegacyAsync(int installedVersion)
        {
            var fixture = await CreateCanonicalAsync().ConfigureAwait(false);

            // 13-51 was the 1x2 "Covenant" (the ticket), 13-50 the 2x2 "Scroll of Blood" (the ingredient).
            (fixture.OldIngredient.Width, fixture.OldTicket.Width) = (fixture.OldTicket.Width, fixture.OldIngredient.Width);
            (fixture.OldIngredient.Height, fixture.OldTicket.Height) = (fixture.OldTicket.Height, fixture.OldIngredient.Height);
            (fixture.OldIngredient.Name, fixture.OldTicket.Name) = (fixture.OldTicket.Name, fixture.OldIngredient.Name);

            // The seeded drops of the Covenant were attached to the entity which was named so (13-51 then).
            foreach (var group in fixture.Config.DropItemGroups.Where(group => group.PossibleItems.Contains(fixture.OldIngredient) && group.PossibleItems.Count == 1).ToList())
            {
                group.PossibleItems.Remove(fixture.OldIngredient);
                group.PossibleItems.Add(fixture.OldTicket);
            }

            await fixture.SetMarkerAsync(installedVersion).ConfigureAwait(false);
            return fixture;
        }

        public async Task SetMarkerAsync(int version)
        {
            if (version < 0)
            {
                await this.Context.DeleteAsync(this.Marker).ConfigureAwait(false);
            }
            else
            {
                this.Marker.Version = version;
            }
        }

        /// <summary>Adds a storage of the kind and returns it (and the account or character which owns it).</summary>
        /// <param name="kind">inventory, extension, store, vault, vault page, held or shop.</param>
        /// <param name="extensions">The open extensions of the character.</param>
        /// <param name="owner">The owner's description.</param>
        /// <returns>The item storage.</returns>
        public ItemStorage AddStorage(string kind, int extensions, out string owner)
        {
            owner = kind;
            ItemStorage storage;
            switch (kind)
            {
                case "inventory":
                case "extension":
                case "store":
                {
                    var account = this.NewAccount();
                    var character = this.Context.CreateNew<Character>();
                    character.Name = "Fake" + this._accounts;
                    character.InventoryExtensions = extensions;
                    storage = this.Context.CreateNew<ItemStorage>();
                    character.Inventory = storage;
                    account.Characters.Add(character);
                    break;
                }

                case "vault":
                {
                    var account = this.NewAccount();
                    storage = this.Context.CreateNew<ItemStorage>();
                    account.Vault = storage;
                    break;
                }

                case "shop":
                {
                    var monster = this.Config.Monsters.First(candidate => candidate.Number != 255 && candidate.MerchantStore is null);
                    storage = this.Context.CreateNew<ItemStorage>();
                    monster.MerchantStore = storage;
                    break;
                }

                default: // vault page, held
                    storage = this.Context.CreateNew<ItemStorage>();
                    break;
            }

            this._storages.Add(storage);
            return storage;
        }

        public Item Put(ItemStorage storage, ItemDefinition definition, byte slot, byte level)
        {
            var item = this.Context.CreateNew<Item>();
            item.Definition = definition;
            item.Level = level;
            item.ItemSlot = slot;
            item.Durability = 1;
            storage.Items.Add(item);
            if (!this._storages.Contains(storage))
            {
                this._storages.Add(storage);
            }

            return item;
        }

        /// <summary>Takes the state of everything the move can change.</summary>
        /// <returns>A value which can be compared.</returns>
        public string Snapshot()
        {
            string Describe(ItemDefinition? definition) => definition is null ? "-" : $"{((IIdentifiable)definition).Id}/{definition.Number}/{definition.Name.ValueInNeutralLanguage}/{definition.Width}x{definition.Height}/{definition.DropsFromMonsters}/{definition.DropLevel}";
            var lumen = this.Config.Monsters.Single(monster => monster.Number == 255).MerchantStore!;
            return string.Join(
                ";",
                new[] { 50, 51 }.Select(number => Describe(this.Config.Items.FirstOrDefault(item => item.Group == 13 && item.Number == number)))
                    .Concat(this.Config.DropItemGroups.Where(group => group.PossibleItems.Any(item => item.Group == 13 && item.Number is 50 or 51)).Select(group => $"{group.ItemLevel}:{string.Join(",", group.PossibleItems.Select(Describe))}"))
                    .Concat(lumen.Items.Select(item => $"{item.ItemSlot}:{Describe(item.Definition)}"))
                    .Concat(this.Temples.OrderBy(temple => temple.GameLevel).Select(temple => $"{temple.GameLevel}:{((IIdentifiable)temple).Id}:{Describe(temple.TicketItem)}:{temple.TicketItemLevel}:{Describe(temple.FreeTicketItem)}")));
        }

        private Account NewAccount()
        {
            this._accounts++;
            var account = this.Context.CreateNew<Account>();
            account.LoginName = "fake" + this._accounts;
            return account;
        }
    }
}
