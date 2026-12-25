// <copyright file="FruitConsumeHandlerPlugInTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using Moq;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameLogic.Views.Character;

/// <summary>
/// Tests the <see cref="FruitConsumeHandlerPlugIn"/>.
/// </summary>
[TestFixture]
public class FruitConsumeHandlerPlugInTest
{
    private const byte FruitSlot = 12;

    /// <summary>
    /// The item level of the fruit of strength.
    /// </summary>
    private const byte StrengthFruitLevel = 3;

    /// <summary>
    /// Tests that the points which a fruit removes are returned as level up points, like the client shows it.
    /// The first ten removed points always succeed.
    /// </summary>
    [Test]
    public async Task RemovedPointsAreReturnedAsLevelUpPointsAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Attributes![Stats.Level] = 100;
        player.Attributes[Stats.BaseStrength] = 100;
        var fruit = new Item
        {
            Definition = new ItemDefinition { Group = 13, Number = 15, Width = 1, Height = 1, Durability = 1 },
            Durability = 1,
            Level = StrengthFruitLevel,
            ItemSlot = FruitSlot,
        };
        await player.Inventory!.AddItemAsync(FruitSlot, fruit).ConfigureAwait(false);

        var consumed = await new FruitConsumeHandlerPlugIn().ConsumeItemAsync(player, fruit, null, FruitUsage.RemovePoints).ConfigureAwait(false);

        var removedPoints = 100 - (int)player.Attributes[Stats.BaseStrength];
        Assert.That(consumed, Is.True);
        Assert.That(removedPoints, Is.InRange(1, 9));
        Assert.That(player.SelectedCharacter!.UsedNegFruitPoints, Is.EqualTo(removedPoints));
        Assert.That(player.SelectedCharacter.LevelUpPoints, Is.EqualTo(removedPoints));
    }

    /// <summary>
    /// Tests that a fruit isn't used up when the stat is at the maximum which is set for it.
    /// </summary>
    [Test]
    public async Task FruitIsNotUsedUpAtTheMaximumOfTheStatAsync()
    {
        var (player, fruit) = await CreatePlayerWithStrengthFruitAsync(100, 100).ConfigureAwait(false);

        var consumed = await new FruitConsumeHandlerPlugIn().ConsumeItemAsync(player, fruit, null, FruitUsage.AddPoints).ConfigureAwait(false);

        Assert.That(consumed, Is.False);
        Assert.That(player.Inventory!.GetItem(FruitSlot), Is.SameAs(fruit));
        Assert.That(player.SelectedCharacter!.UsedFruitPoints, Is.Zero);
        Mock.Get(player.ViewPlugIns.GetPlugIn<IFruitConsumptionResponsePlugIn>()!).Verify(p => p.ShowResponseAsync(FruitConsumptionResult.PlusPreventedByMaximum, 0, Stats.BaseStrength), Times.Once);
    }

    /// <summary>
    /// Tests that a fruit only adds (and charges) the points which are left up to the maximum of the stat.
    /// It's repeated because the number of points is random.
    /// </summary>
    [Test]
    public async Task FruitAddsOnlyThePointsUpToTheMaximumOfTheStatAsync()
    {
        for (var i = 0; i < 30; i++)
        {
            var (player, fruit) = await CreatePlayerWithStrengthFruitAsync(99, 100).ConfigureAwait(false);

            var consumed = await new FruitConsumeHandlerPlugIn().ConsumeItemAsync(player, fruit, null, FruitUsage.AddPoints).ConfigureAwait(false);

            Assert.That(consumed, Is.True);
            Assert.That(player.Attributes![Stats.BaseStrength], Is.EqualTo(100));
            Assert.That(player.SelectedCharacter!.UsedFruitPoints, Is.EqualTo(1));
        }
    }

    private static async ValueTask<(Player Player, Item Fruit)> CreatePlayerWithStrengthFruitAsync(int strength, int maximumStrength)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Attributes![Stats.Level] = 100;
        player.Attributes[Stats.BaseStrength] = strength;
        var statDefinition = player.SelectedCharacter!.CharacterClass!.StatAttributes.First(s => s.Attribute == Stats.BaseStrength);
        statDefinition.Attribute = new AttributeDefinition(Stats.BaseStrength.Id, "Strength", "Base Strength") { MaximumValue = maximumStrength };
        var fruit = new Item
        {
            Definition = new ItemDefinition { Group = 13, Number = 15, Width = 1, Height = 1, Durability = 1 },
            Durability = 1,
            Level = StrengthFruitLevel,
            ItemSlot = FruitSlot,
        };
        await player.Inventory!.AddItemAsync(FruitSlot, fruit).ConfigureAwait(false);
        return (player, fruit);
    }
}
