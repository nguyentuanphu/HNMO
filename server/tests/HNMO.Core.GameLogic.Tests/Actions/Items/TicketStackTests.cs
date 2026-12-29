// <copyright file="TicketStackTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions.Items;

using HNMO.DataModel;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlugIns;

/// <summary>Tests for tickets which are made of a stack.</summary>
[TestFixture]
internal sealed class TicketStackTests : ActionTestBase
{
    /// <summary>Registers the plug-ins.</summary>
    [SetUp]
    public void RegisterPlugIns()
    {
        foreach (var plugIn in new IItemStackedPlugIn[] { new SymbolOfKundunStackedPlugIn(), new SuspiciousScrapOfPaperStackedPlugIn(), new SignOfDimensionsStackedPlugIn() })
        {
            this.World.PlugInManager.RegisterPlugInAtPlugInPoint(plugIn);
        }
    }

    /// <summary>Five parts become the ticket of the same level.</summary>
    /// <param name="part">The number of the part.</param>
    /// <param name="ticket">The number of the ticket.</param>
    /// <param name="moved">How many parts are put on three others.</param>
    /// <param name="result">The number of the item afterwards.</param>
    /// <param name="amount">Its amount.</param>
    [TestCase(29, 28, 2, 28, 1)]
    [TestCase(29, 28, 1, 29, 4)]
    [TestCase(101, 102, 2, 102, 1)]
    [TestCase(110, 111, 2, 111, 1)]
    [TestCase(110, 0, 2, 110, 5)]
    [TestCase(50, 28, 2, 50, 5)]
    public async Task StackAsync(short part, short ticket, int moved, short result, int amount)
    {
        var (kind, other) = (this.Kind(), this.Kind());
        (kind.Group, kind.Number, kind.Durability) = (14, part, 5);
        (other.Group, other.Number) = (14, ticket);
        this.World.Configuration.Items.Add(other);
        var target = await this.AddAsync(20, kind, 3).ConfigureAwait(false);
        var source = await this.AddAsync(21, kind, moved).ConfigureAwait(false);
        (target.Level, source.Level) = (4, 4);
        await new MoveItemAction().MoveItemAsync(this.Player, 21, Storages.Inventory, 20, Storages.Inventory).ConfigureAwait(false);
        Assert.That((this.Player.Inventory!.Items.Single(), target.Definition!.Number, target.Level, target.Durability), Is.EqualTo((target, result, (byte)4, (double)amount)));
        Assert.That(this.Views.TakeLog().Contains("upgraded 20 +4"), Is.EqualTo(result != part));
    }

    /// <summary>A ticket which the host has switched off isn't made.</summary>
    [Test]
    public async Task InactiveTicketAsync()
    {
        var (kind, ticket) = (this.Kind(), this.Kind());
        (kind.Group, kind.Number, kind.Durability) = (14, 29, 5);
        (ticket.Group, ticket.Number, ticket.IsActive) = (14, 28, false);
        this.World.Configuration.Items.Add(ticket);
        var target = await this.AddAsync(20, kind, 3).ConfigureAwait(false);
        await this.AddAsync(21, kind, 2).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(this.Player, 21, Storages.Inventory, 20, Storages.Inventory).ConfigureAwait(false);
        Assert.That((target.Definition, target.Durability), Is.EqualTo((kind, 5.0)));
    }

    /// <summary>Transforming ticket parts (14/29, 14/101, 14/110) keep their own limit even with ItemStacksPlugIn enabled.</summary>
    /// <param name="part">The item number in group 14.</param>
    /// <param name="ticket">The transformed ticket number in group 14.</param>
    [TestCase((short)29, (short)28)]
    [TestCase((short)101, (short)102)]
    [TestCase((short)110, (short)111)]
    public async Task TransformingTicketPartsKeepOwnLimitWithItemStacksPlugInAsync(short part, short ticket)
    {
        var plugIn = new ItemStacksPlugIn { Configuration = new ItemStacksConfiguration { Enabled = true } };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(plugIn);

        var (kind, resultKind) = (this.Kind(), this.Kind());
        (kind.Group, kind.Number, kind.Durability) = (14, part, 5);
        (resultKind.Group, resultKind.Number) = (14, ticket);
        this.World.Configuration.Items.Add(resultKind);

        var target = await this.AddAsync(20, kind, 3).ConfigureAwait(false);
        await this.AddAsync(21, kind, 2).ConfigureAwait(false);

        Assert.That(plugIn.GetEffectiveLimit(this.Player.Account, target), Is.Null);
        Assert.That(target.MaximumStackSize(plugIn.GetEffectiveLimit(this.Player.Account, target)), Is.EqualTo(5));

        await new MoveItemAction().MoveItemAsync(this.Player, 21, Storages.Inventory, 20, Storages.Inventory).ConfigureAwait(false);
        Assert.That((target.Definition!.Number, target.Durability), Is.EqualTo((ticket, 1.0)));
    }

    /// <summary>Effective stack limit is never below own durability, and existing stacks (&gt; 1) keep kind limit even when locked or without account.</summary>
    [Test]
    public async Task ItemStacksRulesEnforceFloorAndExistingStackLimitAsync()
    {
        var plugIn = new ItemStacksPlugIn
        {
            Configuration = new ItemStacksConfiguration
            {
                Enabled = true,
                Kinds =
                [
                    new ItemStackKind { Key = "jewels", Free = false, Limit = 200, Items = ["14:13"] },
                    new ItemStackKind { Key = "low", Free = true, Limit = 5, Items = ["14:14"] },
                ],
            },
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(plugIn);

        var jewel = this.Kind();
        (jewel.Group, jewel.Number, jewel.Durability) = (14, 13, 1);
        var lowKind = this.Kind();
        (lowKind.Group, lowKind.Number, lowKind.Durability) = (14, 14, 15);

        var singleJewel = new Item { Definition = jewel, Durability = 1 };
        var existingStack = await this.AddAsync(20, jewel, 2).ConfigureAwait(false);
        await this.AddAsync(21, jewel, 1).ConfigureAwait(false);
        var lowItem = new Item { Definition = lowKind, Durability = 1 };

        // Floor rule: never lower than definition.Durability.
        Assert.That(plugIn.GetEffectiveLimit(this.Player.Account, lowItem), Is.EqualTo(15));

        // Locked paid kind: single piece gets null, existing stack (>1) keeps kind limit even with null account.
        Assert.That(plugIn.GetEffectiveLimit(this.Player.Account, singleJewel), Is.Null);
        Assert.That(plugIn.GetEffectiveLimit(null, singleJewel), Is.Null);
        Assert.That(plugIn.GetEffectiveLimit(this.Player.Account, existingStack), Is.EqualTo(200));
        Assert.That(plugIn.GetEffectiveLimit(null, existingStack), Is.EqualTo(200));

        // MoveItemAction stacks onto existing stack (>1) even without unlock.
        await new MoveItemAction().MoveItemAsync(this.Player, 21, Storages.Inventory, 20, Storages.Inventory).ConfigureAwait(false);
        Assert.That(existingStack.Durability, Is.EqualTo(3.0));

        // PickupItemAction stacks a single dropped piece onto existing stack (>1) even without unlock.
        var dropped = this.Player.PersistenceContext.CreateNew<Item>();
        (dropped.Definition, dropped.Durability) = (jewel, 1);
        var drop = new DroppedItem(dropped, this.Player.Position, this.Player.CurrentMap!, TimeSpan.FromMinutes(1));
        await this.Player.CurrentMap!.AddAsync(drop).ConfigureAwait(false);
        await new PickupItemAction().PickupItemAsync(this.Player, drop.Id).ConfigureAwait(false);
        Assert.That(existingStack.Durability, Is.EqualTo(4.0));
    }

    /// <summary>Uncovered items (rules off or kind removed) with own limit 1 and Durability &gt; 1 keep held count, take no more, and ItemStacking returns None.</summary>
    [Test]
    public async Task UncoveredExistingStackKeepsPiecesAndTakesNoMoreAsync()
    {
        var plugIn = new ItemStacksPlugIn
        {
            Configuration = new ItemStacksConfiguration { Enabled = false, Kinds = [] },
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(plugIn);

        var def = this.Kind();
        (def.Group, def.Number, def.Durability) = (14, 13, 1);

        var existing = await this.AddAsync(20, def, 5).ConfigureAwait(false);
        await this.AddAsync(21, def, 1).ConfigureAwait(false);

        Assert.That(plugIn.GetEffectiveLimit(this.Player.Account, existing), Is.Null);
        Assert.That(existing.MaximumStackSize(null), Is.EqualTo(5));
        Assert.That(existing.MaximumStackSize(null) - (int)existing.Durability, Is.Zero);
        Assert.That(ItemStacking.Merge(1, 5, existing.MaximumStackSize(null), false).Kind, Is.EqualTo(StackKind.None));

        await new MoveItemAction().MoveItemAsync(this.Player, 21, Storages.Inventory, 20, Storages.Inventory).ConfigureAwait(false);
        Assert.That(existing.Durability, Is.EqualTo(5.0));

        var dropped = this.Player.PersistenceContext.CreateNew<Item>();
        (dropped.Definition, dropped.Durability) = (def, 1);
        var drop = new DroppedItem(dropped, this.Player.Position, this.Player.CurrentMap!, TimeSpan.FromMinutes(1));
        await this.Player.CurrentMap!.AddAsync(drop).ConfigureAwait(false);
        await new PickupItemAction().PickupItemAsync(this.Player, drop.Id).ConfigureAwait(false);
        Assert.That(existing.Durability, Is.EqualTo(5.0));
    }

    /// <summary>Item 13/70 never stacks in ItemStacksPlugIn, MoveItemAction, or PickupItemAction even when configured in a stack kind.</summary>
    [Test]
    public async Task Item13_70NeverStacksInGameLogicAsync()
    {
        var plugIn = new ItemStacksPlugIn
        {
            Configuration = new ItemStacksConfiguration
            {
                Enabled = true,
                Kinds = [new ItemStackKind { Key = "special", Free = true, Limit = 200, Items = ["13:70"] }],
            },
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(plugIn);

        var def = this.Kind();
        (def.Group, def.Number, def.Durability) = (13, 70, 10);

        var existing = await this.AddAsync(20, def, 5).ConfigureAwait(false);
        await this.AddAsync(21, def, 2).ConfigureAwait(false);

        Assert.That(plugIn.GetEffectiveLimit(this.Player.Account, existing), Is.Null);
        Assert.That(plugIn.GetEffectiveLimit(null, existing), Is.Null);
        Assert.That(existing.MaximumStackSize(200), Is.EqualTo(1));
        Assert.That(existing.IsStackable(200), Is.False);

        await new MoveItemAction().MoveItemAsync(this.Player, 21, Storages.Inventory, 20, Storages.Inventory).ConfigureAwait(false);
        Assert.That(existing.Durability, Is.EqualTo(5.0));

        var dropped = this.Player.PersistenceContext.CreateNew<Item>();
        (dropped.Definition, dropped.Durability) = (def, 1);
        var drop = new DroppedItem(dropped, this.Player.Position, this.Player.CurrentMap!, TimeSpan.FromMinutes(1));
        await this.Player.CurrentMap!.AddAsync(drop).ConfigureAwait(false);
        await new PickupItemAction().PickupItemAsync(this.Player, drop.Id).ConfigureAwait(false);
        Assert.That(existing.Durability, Is.EqualTo(5.0));
    }
}
