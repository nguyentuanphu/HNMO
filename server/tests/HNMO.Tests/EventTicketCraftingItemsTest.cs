// <copyright file="EventTicketCraftingItemsTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Craftings;
using HNMO.GameLogic.Views.NPC;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// The mix of an event ticket takes exactly one piece of its three items, also of a stack, and nothing else may be in the machine.
/// </summary>
[TestFixture]
public class EventTicketCraftingItemsTest
{
    /// <summary>One piece of each item can be mixed.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OnePieceOfEachItemIsAcceptedAsync()
    {
        var player = await CreatePlayerWithMixItemsAsync(1, 1, 1).ConfigureAwait(false);

        var result = new DevilSquareTicketCrafting().TryGetRequiredItems(player, out var itemLinks, out _);

        Assert.That(result, Is.Null);
        Assert.That(itemLinks, Has.Count.EqualTo(3));
    }

    /// <summary>A stack is accepted, and the mix takes one piece of it, whether it succeeds or not.</summary>
    /// <param name="eyes">The pieces of the first item.</param>
    /// <param name="keys">The pieces of the second item.</param>
    /// <param name="jewels">The pieces of the jewel.</param>
    /// <returns>The task.</returns>
    [TestCase(2, 1, 1)]
    [TestCase(1, 2, 1)]
    [TestCase(3, 4, 5)]
    public async Task OnePieceIsTakenOfAStackAsync(int eyes, int keys, int jewels)
    {
        var player = await CreatePlayerWithMixItemsAsync(eyes, keys, jewels).ConfigureAwait(false);
        player.GameContext.Configuration.MaximumInventoryMoney = int.MaxValue;
        Assert.That(player.TryAddMoney(10_000_000), Is.True);
        var ingredients = player.TemporaryStorage!.Items.ToList();

        var (result, _) = await new DevilSquareTicketCrafting().DoMixAsync(player, 0).ConfigureAwait(false);

        Assert.That(result, Is.AnyOf(CraftingResult.Success, CraftingResult.Failed), "the mix is made");

        foreach (var (item, pieces) in ingredients.Zip([eyes, keys, jewels]))
        {
            var isLeft = player.TemporaryStorage.Items.Contains(item);
            Assert.That(isLeft, Is.EqualTo(pieces > 1), item.Definition!.Name.ToString());
            Assert.That(isLeft ? item.Durability : 0, Is.EqualTo(pieces - 1), item.Definition.Name.ToString());
        }
    }

    /// <summary>An additional item, also a second one of the same kind, is refused.</summary>
    /// <param name="sameKind">Whether the additional item is another jewel of the mix.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task AnAdditionalItemIsRefusedAsync(bool sameKind)
    {
        var player = await CreatePlayerWithMixItemsAsync(1, 1, 1).ConfigureAwait(false);
        var definition = sameKind
            ? player.TemporaryStorage!.GetItem(2)!.Definition!
            : CreateDefinition(14, 500, "Another item");
        Assert.That(new DevilSquareTicketCrafting().TryGetRequiredItems(player, out _, out _), Is.Null, "without the additional item");
        await AddAsync(player, 3, definition, 1).ConfigureAwait(false);

        Assert.That(new DevilSquareTicketCrafting().TryGetRequiredItems(player, out _, out _), Is.EqualTo(CraftingResult.IncorrectMixItems));
    }

    /// <summary>Talismans of Luck add one percent for each piece, at most ten, and only what the mix can use is taken.</summary>
    /// <param name="pieces">The pieces in the machine.</param>
    /// <param name="isIllusionTemple">Whether it's the ticket whose chance is limited to 80 %.</param>
    /// <param name="taken">The pieces which are taken.</param>
    /// <returns>The task.</returns>
    [TestCase(4, false, 4)]
    [TestCase(25, false, 10)]
    [TestCase(10, true, 10)]
    public async Task TalismansOfLuckRaiseTheChanceAsync(int pieces, bool isIllusionTemple, int taken)
    {
        var player = isIllusionTemple
            ? await CreatePlayerWithIllusionTempleItemsAsync().ConfigureAwait(false)
            : await CreatePlayerWithMixItemsAsync(1, 1, 1).ConfigureAwait(false);
        BaseEventTicketCrafting crafting = isIllusionTemple ? new IllusionTempleTicketCrafting() : new DevilSquareTicketCrafting();
        Assert.That(crafting.TryGetRequiredItems(player, out _, out var rateWithout), Is.Null);
        var talisman = CreateDefinition(14, 53, "Talisman of Luck");
        talisman.Durability = 50;
        await AddAsync(player, 3, talisman, pieces).ConfigureAwait(false);

        Assert.That(crafting.TryGetRequiredItems(player, out var links, out var rate), Is.Null);

        Assert.That(rate - rateWithout, Is.EqualTo(taken));
        Assert.That(links.Last().GetTakenPieces().Single().Pieces, Is.EqualTo(taken));
    }

    private static async ValueTask<Player> CreatePlayerWithIllusionTempleItemsAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.GameContext.Configuration.Items.Add(CreateDefinition(13, 51, "Scroll of Blood"));
        await AddAsync(player, 0, CreateDefinition(13, 49, "Old Scroll"), 1).ConfigureAwait(false);
        var covenant = CreateDefinition(13, 50, "Illusion Sorcerer Covenant");
        player.GameContext.Configuration.Items.Add(covenant);
        await AddAsync(player, 1, covenant, 1).ConfigureAwait(false);
        await AddAsync(player, 2, CreateDefinition(12, 15, "Jewel of Chaos"), 1).ConfigureAwait(false);
        return player;
    }

    private static async ValueTask<Player> CreatePlayerWithMixItemsAsync(int eyes, int keys, int jewels)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.GameContext.Configuration.Items.Add(CreateDefinition(14, 19, "Devil's Invitation"));
        await AddAsync(player, 0, CreateDefinition(14, 17, "Devil's Eye"), eyes).ConfigureAwait(false);
        await AddAsync(player, 1, CreateDefinition(14, 18, "Devil's Key"), keys).ConfigureAwait(false);
        await AddAsync(player, 2, CreateDefinition(12, 15, "Jewel of Chaos"), jewels).ConfigureAwait(false);
        return player;
    }

    private static BasicModel.ItemDefinition CreateDefinition(byte group, short number, string name) =>
        new() { Group = group, Number = number, Name = name, Width = 1, Height = 1, Durability = 10, IsActive = true };

    private static async ValueTask AddAsync(Player player, byte slot, ItemDefinition definition, int pieces)
    {
        var item = player.PersistenceContext.CreateNew<Item>();
        item.Definition = definition;
        item.Level = 1;
        item.Durability = pieces;
        Assert.That(await player.TemporaryStorage!.AddItemAsync(slot, item).ConfigureAwait(false), Is.True);
    }
}
