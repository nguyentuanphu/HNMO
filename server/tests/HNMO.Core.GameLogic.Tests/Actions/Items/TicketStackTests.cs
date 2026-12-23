// <copyright file="TicketStackTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions.Items;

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
}
