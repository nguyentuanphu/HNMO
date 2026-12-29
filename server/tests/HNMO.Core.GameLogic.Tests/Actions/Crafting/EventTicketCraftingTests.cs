// <copyright file="EventTicketCraftingTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions.Crafting;

using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.PlayerActions.Craftings;
using HNMO.GameLogic.PlayerActions.Items;

/// <summary>Tests for making tickets for events.</summary>
[TestFixture]
internal sealed class EventTicketCraftingTests : CraftingTestBase
{
    private static readonly Dictionary<string, (Type Handler, (byte Group, short Number)[] Kinds)> Events = new()
    {
        ["BC"] = (typeof(BloodCastleTicketCrafting), [(13, 16), (13, 17), (12, 15), (13, 18)]),
        ["DS"] = (typeof(DevilSquareTicketCrafting), [(14, 17), (14, 18), (12, 15), (14, 19)]),
        ["IT"] = (typeof(IllusionTempleTicketCrafting), [(13, 49), (13, 50), (12, 15), (13, 51)]),
    };

    /// <summary>The chance and the price depend on the event and the level.</summary>
    /// <param name="name">The event.</param>
    /// <param name="level">The level.</param>
    /// <param name="talismans">The Talismans of Luck.</param>
    /// <param name="bonus">What the Crywolf event adds.</param>
    /// <param name="expected">What the client is told.</param>
    [TestCase("BC", 1, 0, 0, "preview 3 80% 50000")]
    [TestCase("BC", 8, 5, 0, "preview 3 85% 1050000")]
    [TestCase("BC", 9, 0, 0, "preview - 0% 0")]
    [TestCase("BC", 0, 0, 0, "preview - 0% 0")]
    [TestCase("DS", 4, 0, 0, "preview 3 80% 700000")]
    [TestCase("DS", 7, 0, 15, "preview 3 85% 2000000")]
    [TestCase("DS", 8, 0, 0, "preview - 0% 0")]
    [TestCase("IT", 6, 10, 15, "preview 3 80% 13000000")]
    [TestCase("IT", 7, 0, 0, "preview - 0% 0")]
    public async Task ChanceAsync(string name, byte level, int talismans, int bonus, string expected)
    {
        this.World.RateTuning = new TestRateTuning { TicketBonus = bonus };
        await this.PutAllAsync(name, level, talismans).ConfigureAwait(false);
        Assert.That(await this.PreviewAsync().ConfigureAwait(false), Is.EqualTo(expected));
    }

    /// <summary>CRAFT-TICKET-BC-001: with the talisman and a won Crywolf event it's certain.</summary>
    [Test]
    public async Task CertainTicketAsync()
    {
        this.World.RateTuning = new TestRateTuning { TicketBonus = 15 };
        var ticket = await this.PutAllAsync("BC", 7, 10).ConfigureAwait(false);
        this.Money = 1_000_000;
        Assert.That(await this.MixAsync().ConfigureAwait(false), Is.EqualTo(new[] { "money 150000", "mix Success 0 +7", "money 150000" }));
        Assert.That((this.Left.Single().Definition, this.Random.Draws.Count), Is.EqualTo(((ItemDefinition)ticket, 0)));
    }

    /// <summary>After a failure everything is gone.</summary>
    [Test]
    public async Task FailsAsync()
    {
        await this.PutAllAsync("DS", 5, 3, 74).ConfigureAwait(false);
        this.Money = 1_100_000;
        Assert.That(await this.MixAsync().ConfigureAwait(false), Is.EqualTo(new[] { "money 0", "mix Failed", "money 0" }));
        Assert.That(this.Left, Is.Empty);
    }

    /// <summary>BUG-ACTIONS-09: nothing else may lie there, and no stacks.</summary>
    /// <param name="reason">What is wrong.</param>
    /// <param name="result">The result.</param>
    [TestCase("other item", "mix IncorrectMixItems")]
    [TestCase("twice", "mix TooManyItems")]
    [TestCase("missing", "mix LackingMixItems")]
    [TestCase("other level", "mix IncorrectMixItems")]
    [TestCase("no ticket", "mix IncorrectMixItems")]
    [TestCase("money", "mix NotEnoughMoney")]
    public async Task RefusedAsync(string reason, string result)
    {
        var ticket = await this.PutAllAsync("BC", 3, 1).ConfigureAwait(false);
        this.Money = reason == "money" ? 149_999 : 1_000_000;
        var bone = this.Left[1];
        switch (reason)
        {
            case "other item":
                await this.PutAsync(9, this.Kind(14, 0)).ConfigureAwait(false);
                break;
            case "stack":
                this.Left[2].Durability = 2;
                break;
            case "twice":
                await this.PutAsync(9, bone.Definition!, 3).ConfigureAwait(false);
                break;
            case "missing":
                await this.Window.RemoveItemAsync(bone).ConfigureAwait(false);
                break;
            case "other level":
                bone.Level = 4;
                break;
            case "no ticket":
                ticket.IsActive = false;
                break;
        }

        var (before, money) = (this.Left, this.Player.Money);
        Assert.That(await this.MixAsync().ConfigureAwait(false), Is.EqualTo(new[] { result }));
        Assert.That((this.Player.Money, this.Random.Draws.Count), Is.EqualTo((money, 0)));
        Assert.That(this.Left, Is.EqualTo(before));
    }

    /// <summary>Event ticket crafting consumes 1 piece from a larger ingredient stack and leaves the remaining pieces.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LargerStackConsumesOnePieceAndLeavesRestAsync()
    {
        this.World.RateTuning = new TestRateTuning { TicketBonus = 15 };
        var ticket = await this.PutAllAsync("BC", 7, 10).ConfigureAwait(false);
        this.Left[2].Durability = 5;
        this.Money = 1_000_000;

        Assert.That(await this.MixAsync().ConfigureAwait(false), Contains.Item("mix Success 0 +7"));
        Assert.Multiple(() =>
        {
            Assert.That(this.Left.Any(x => x.Definition == ticket), Is.True);
            Assert.That(this.Left.Single(x => x.Definition?.Group == 12 && x.Definition?.Number == 15).Durability, Is.EqualTo(4));
        });
    }

    private async Task<ItemDefinition> PutAllAsync(string name, byte level, int talismans, params double[] script)
    {
        var (handler, kinds) = Events[name];
        (this.Recipe.ItemCraftingHandlerClassName, this.Recipe.SimpleCraftingSettings) = (handler.FullName!, null);
        await this.OpenAsync(script).ConfigureAwait(false);
        for (byte i = 0; i < 3; i++)
        {
            await this.PutAsync(i, this.Kind(kinds[i].Group, kinds[i].Number), (byte)(i == 2 ? 0 : level)).ConfigureAwait(false);
        }

        if (talismans > 0)
        {
            await this.PutAsync(3, this.Kind(14, 53), durability: talismans).ConfigureAwait(false);
        }

        return this.Known(kinds[3].Group, kinds[3].Number);
    }
}
