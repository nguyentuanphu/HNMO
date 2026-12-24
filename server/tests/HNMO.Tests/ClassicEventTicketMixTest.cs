// <copyright file="ClassicEventTicketMixTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerActions.Craftings;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Views.NPC;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Classic mixes only tickets for events which are open there. The other seasons mix all of them.
/// </summary>
[TestFixture]
[NonParallelizable]
public class ClassicEventTicketMixTest
{
    /// <summary>Takes back the override.</summary>
    [TearDown]
    public void TearDown() => ClassicRules.ActiveOverride = null;

    /// <summary>The mix is refused, before anything is taken, when no gate takes the ticket.</summary>
    /// <param name="isClassic">Whether the season is Classic.</param>
    /// <param name="isDevilSquare">Whether the ticket is for the Devil Square, otherwise for the Blood Castle.</param>
    /// <param name="level">The level of the event.</param>
    /// <param name="isAccepted">Whether the mix is accepted.</param>
    /// <returns>The task.</returns>
    [TestCase(true, true, 4, true)]
    [TestCase(true, true, 5, false)]
    [TestCase(true, true, 7, false)]
    [TestCase(true, false, 6, true)]
    [TestCase(true, false, 7, false)]
    [TestCase(true, false, 8, false)]
    [TestCase(false, true, 7, true)]
    [TestCase(false, false, 8, true)]
    public async Task OnlyTicketsOfOpenEventsAsync(bool isClassic, bool isDevilSquare, int level, bool isAccepted)
    {
        ClassicRules.ActiveOverride = isClassic;
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        string[] names = isDevilSquare
            ? ["Devil's Invitation", "Devil's Eye", "Devil's Key"]
            : ["Invisibility Cloak", "Scroll of Archangel", "Blood Bone"];
        player.GameContext.Configuration.Items.Add(CreateDefinition(names[0]));
        foreach (var (name, itemLevel, slot) in new[] { (names[1], level, 0), (names[2], level, 1), ("Jewel of Chaos", 0, 2) })
        {
            var item = player.PersistenceContext.CreateNew<Item>();
            item.Definition = CreateDefinition(name);
            item.Level = (byte)itemLevel;
            item.Durability = 1;
            Assert.That(await player.TemporaryStorage!.AddItemAsync((byte)slot, item).ConfigureAwait(false), Is.True);
        }

        BaseEventTicketCrafting crafting = isDevilSquare ? new DevilSquareTicketCrafting() : new BloodCastleTicketCrafting();
        var result = crafting.TryGetRequiredItems(player, out var itemLinks, out _);

        var refusal = isDevilSquare ? CraftingResult.IncorrectMixItems : CraftingResult.IncorrectBloodCastleItems;
        Assert.That(result, isAccepted ? Is.Null : Is.EqualTo(refusal));
        Assert.That(itemLinks, Has.Count.EqualTo(isAccepted ? 3 : 0));
        Assert.That(player.TemporaryStorage!.Items.Count(), Is.EqualTo(3));
    }

    private static ItemDefinition CreateDefinition(string name) =>
        new BasicModel.ItemDefinition { Name = name, Width = 1, Height = 1, Durability = 1, IsActive = true };
}
