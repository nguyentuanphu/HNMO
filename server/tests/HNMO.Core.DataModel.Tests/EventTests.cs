// <copyright file="EventTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Tests;

using System.Globalization;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;

/// <summary>
/// Tests the summaries of mini games, duels, the castle siege and the cash shop.
/// </summary>
[TestFixture]
internal class EventTests
{
    private static readonly Guid GuildId = new("00000000-0000-0000-0000-000000000007");

    [Test]
    [SetCulture("vi-VN")]
    [SetUICulture("en-US")]
    public void MiniGamesShowTheirNames()
    {
        Assert.That(new MiniGameDefinition { Name = "Game A||vi=Trò chơi A" }.ToString(), Is.EqualTo("Trò chơi A"));
        Assert.That(new MiniGameDefinition().ToString(), Is.Empty);
        Assert.That(new MiniGameChangeEvent { Index = 1234, Description = "Event A||vi=Sự kiện A" }.ToString(), Is.EqualTo("1234: Sự kiện A"));
        Assert.That(new MiniGameChangeEvent().ToString(), Is.EqualTo("0: "));
    }

    /// <summary>The optional parts are left out one by one.</summary>
    /// <param name="rank">The rank.</param>
    /// <param name="success">The required success.</param>
    /// <param name="hasItem">Whether the reward has a drop group.</param>
    /// <param name="expected">The expected text.</param>
    [TestCase(null, MiniGameSuccessFlags.None, false, "Money 1234")]
    [TestCase(7, MiniGameSuccessFlags.None, false, "Rank 7: Money 1234")]
    [TestCase(0, MiniGameSuccessFlags.None, false, "Rank 0: Money 1234")]
    [TestCase(null, MiniGameSuccessFlags.Winner, false, "Winner: Money 1234")]
    [TestCase(null, MiniGameSuccessFlags.Loser | MiniGameSuccessFlags.Alive, false, "Loser, Alive: Money 1234")]
    [TestCase(null, (MiniGameSuccessFlags)(-7), false, "Money 1234")]
    [TestCase(null, MiniGameSuccessFlags.None, true, "Money 1234 Nhóm A")]
    [TestCase(7, MiniGameSuccessFlags.WinnerNotExists, true, "Rank 7: WinnerNotExists: Money 1234 Nhóm A")]
    [SetCulture("vi-VN")]
    [SetUICulture("en-US")]
    public void RewardShowsItsParts(int? rank, MiniGameSuccessFlags success, bool hasItem, string expected)
    {
        var reward = new MiniGameReward { Rank = rank, RequiredSuccess = success, RewardType = MiniGameRewardType.Money, RewardAmount = 1234 };
        reward.ItemReward = hasItem ? new() { Description = "Group A||vi=Nhóm A" } : null;
        Assert.That(reward.ToString(), Is.EqualTo(expected));
    }

    /// <summary>The text does not say what a drop group without a description adds. The space is unconfirmed.</summary>
    [Test]
    public void RewardWithoutValuesShowsItsType()
    {
        Assert.That(new MiniGameReward().ToString(), Is.EqualTo("Undefined 0"));
        Assert.That(new MiniGameReward { ItemReward = new() }.ToString(), Is.EqualTo("Undefined 0 "));
    }

    [Test]
    public void RewardShowsTheDescriptionOfItsGroup()
    {
        var reward = new MiniGameReward { ItemReward = new OtherGroup { Description = "Group A" } };
        Assert.That(reward.ToString(), Is.EqualTo("Undefined 0 Group A"));
    }

    [Test]
    public void RewardDoesNotShowTheRequiredKill()
    {
        var monster = new MonsterDefinition { Designation = "Monster A", Number = 9 };
        Assert.That(new MiniGameReward { Rank = 7, RequiredKill = monster }.ToString(), Is.EqualTo("Rank 7: Undefined 0"));
    }

    [Test]
    public void DuelAreaShowsTheGatesOfThePlayers()
    {
        var area = new DuelArea { Index = 1234, FirstPlayerGate = new() { X2 = 1 }, SecondPlayerGate = new() { X2 = 2 }, SpectatorsGate = new() { X2 = 3 } };
        Assert.That(area.ToString(), Is.EqualTo("1234 -  @ (0, 0) - (1, 0) -  @ (0, 0) - (2, 0)"));
        Assert.That(new DuelArea().ToString(), Is.EqualTo("0 -  - "));
    }

    /// <summary>In contrast to the other names, this one follows the culture of the user interface.</summary>
    /// <param name="culture">The current culture.</param>
    /// <param name="uiCulture">The current culture of the user interface.</param>
    /// <param name="expected">The expected text.</param>
    [TestCase("en-US", "vi-VN", "1234: Gói A")]
    [TestCase("vi-VN", "en-US", "1234: Package A")]
    public void PackageFollowsTheCultureOfTheUserInterface(string culture, string uiCulture, string expected)
    {
        var before = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        try
        {
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = (new(culture), new(uiCulture));
            Assert.That(new CashShopPackage { PackageSequence = 1234, Name = "Package A||vi=Gói A" }.ToString(), Is.EqualTo(expected));
            Assert.That(new CashShopPackage().ToString(), Is.EqualTo("0: "));
        }
        finally
        {
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = before;
        }
    }

    [Test]
    [SetCulture("vi-VN")]
    public void ProductShowsItsItemOrItsNumber()
    {
        var item = new ItemDefinition { Name = "Item A||vi=Vật phẩm A", Group = 7, Number = 1234, Width = 5, Height = 6 };
        Assert.That(new CashShopProduct { PriceSequence = 8, ProductSequence = 9, ItemDefinition = item }.ToString(), Is.EqualTo("8: Vật phẩm A (7, 1234) [5x6]"));
        Assert.That(new CashShopProduct { PriceSequence = 8, ProductSequence = 1234 }.ToString(), Is.EqualTo("8: 1234"));
    }

    [Test]
    public void ProductDoesNotShowTheLevelOfItsItem()
    {
        var item = new ItemDefinition { Name = "Item A", Group = 7, Number = 1234, Width = 5, Height = 6 };
        Assert.That(new CashShopProduct { PriceSequence = 8, ItemDefinition = item, ItemLevel = 9, Quantity = 3 }.ToString(), Is.EqualTo("8: Item A (7, 1234) [5x6]"));
        Assert.That(new CashShopProduct { PriceSequence = 8, ProductSequence = 1234, ItemLevel = 9, Quantity = 3 }.ToString(), Is.EqualTo("8: 1234"));
    }

    [Test]
    public void CastleShowsItsOwner()
    {
        Assert.That(new CastleSiegeData { IsOccupied = true, OwnerGuildId = GuildId }.ToString(), Is.EqualTo($"Castle owned by guild {GuildId}"));
        Assert.That(new CastleSiegeData { IsOccupied = true }.ToString(), Is.EqualTo("Castle owned by guild "));
        Assert.That(new CastleSiegeData { OwnerGuildId = GuildId }.ToString(), Is.EqualTo("Castle unoccupied"));
    }

    [Test]
    public void PartsOfTheSiegeShowTheirNumbers()
    {
        var registration = new CastleSiegeGuildRegistration { GuildName = "Guild A", Marks = 1234, RegistrationOrder = 5 };
        Assert.That(registration.ToString(), Is.EqualTo("Guild A (Marks=1234, Order=5)"));
        Assert.That(new CastleSiegeGuildRegistration().ToString(), Is.EqualTo(" (Marks=0, Order=0)"));

        var state = new CastleSiegeNpcState { MonsterNumber = 2345, InstanceId = 6, CurrentHp = 1234567, DefenseLevel = 1, RegenLevel = 2, LifeLevel = 3 };
        Assert.That(state.ToString(), Is.EqualTo("NPC 2345 #6 (HP=1234567)"));
    }

    private class OtherGroup : DropItemGroup
    {
        /// <inheritdoc />
        public override string ToString() => "Other text";
    }
}
