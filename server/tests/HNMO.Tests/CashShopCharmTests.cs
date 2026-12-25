// <copyright file="CashShopCharmTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameLogic.PlayerActions.MiniGames;
using HNMO.GameLogic.Views.CashShop;
using HNMO.Pathfinding;
using HNMO.Persistence;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Tests for the charms, the talismans, the Varka ticket and the Goblin Points of the cash shop.
/// </summary>
[TestFixture]
public class CashShopCharmTests
{
    private const byte BagSlot = 20;
    private const short CharmNumber = 128;
    private const short OtherCharmNumber = 129;
    private const float CharmBonus = 10;

    private static readonly Point Place = new(100, 120);
    private static readonly Point OtherPlace = new(50, 60);

    /// <summary>A charm gives its bonus once while it's in the bag, also after a second one of the kind was added or removed.</summary>
    [Test]
    public async Task OneCharmOfAKindCountsAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var before = player.Attributes![Stats.CriticalDamageBonus];
        var definition = CreateCharm(CharmNumber);
        var first = await AddAsync(player, definition, BagSlot).ConfigureAwait(false);
        Assert.That(player.Attributes[Stats.CriticalDamageBonus] - before, Is.EqualTo(CharmBonus));

        var second = await AddAsync(player, definition, BagSlot + 1).ConfigureAwait(false);
        Assert.That(player.Attributes[Stats.CriticalDamageBonus] - before, Is.EqualTo(CharmBonus));

        var other = await AddAsync(player, CreateCharm(OtherCharmNumber), BagSlot + 2).ConfigureAwait(false);
        Assert.That(player.Attributes[Stats.CriticalDamageBonus] - before, Is.EqualTo(2 * CharmBonus));

        await player.Inventory!.RemoveItemAsync(first).ConfigureAwait(false);
        Assert.That(player.Attributes[Stats.CriticalDamageBonus] - before, Is.EqualTo(2 * CharmBonus));

        await player.Inventory.RemoveItemAsync(second).ConfigureAwait(false);
        await player.Inventory.RemoveItemAsync(other).ConfigureAwait(false);
        Assert.That(player.Attributes[Stats.CriticalDamageBonus], Is.EqualTo(before));
    }

    /// <summary>A charm which ends takes its bonus with it.</summary>
    [Test]
    public async Task EndedCharmGivesNothingAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var before = player.Attributes![Stats.CriticalDamageBonus];
        var charm = await AddAsync(player, CreateCharm(CharmNumber), BagSlot).ConfigureAwait(false);
        charm.ExpiresAtUtc = DateTime.UtcNow;

        await ItemExpiration.RemoveExpiredItemsAsync(player, DateTime.UtcNow, true).ConfigureAwait(false);

        Assert.That(player.Attributes[Stats.CriticalDamageBonus], Is.EqualTo(before));
    }

    /// <summary>A charm which is in the bag when the character enters the game gives its bonus.</summary>
    [Test]
    public async Task CharmCountsAfterLoginAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var character = PlayerTestHelper.CreateCharacter(gameContext);
        character.Inventory!.Items.Add(new Item { Definition = CreateCharm(CharmNumber), Durability = 1, ItemSlot = BagSlot });
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext, character).ConfigureAwait(false);

        Assert.That(player.Attributes![Stats.CriticalDamageBonus], Is.EqualTo(CharmBonus));
    }

    /// <summary>The first use saves the place, the second one returns to it and uses the talisman up.</summary>
    [Test]
    public async Task MobilityTalismanReturnsToTheSavedPlaceAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var handler = new TalismanOfMobilityConsumeHandlerPlugIn();
        var talisman = await AddTalismanAsync(player, 70, 2).ConfigureAwait(false);
        player.Position = Place;

        Assert.That(await handler.ConsumeItemAsync(player, talisman, null, FruitUsage.Undefined).ConfigureAwait(false), Is.True);
        Assert.That(talisman.Durability, Is.EqualTo(1));
        Assert.That(player.Position, Is.EqualTo(Place));

        player.Position = OtherPlace;
        Assert.That(await handler.ConsumeItemAsync(player, talisman, null, FruitUsage.Undefined).ConfigureAwait(false), Is.True);
        Assert.That(talisman.Durability, Is.Zero);
        AssertCharacterIsAt(player, Place);
    }

    /// <summary>After a new login the place is forgotten: a used talisman saves a new one and doesn't wear out.</summary>
    [Test]
    public async Task MobilityTalismanSavesAgainAfterLoginAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var handler = new TalismanOfMobilityConsumeHandlerPlugIn();
        var talisman = await AddTalismanAsync(player, 70, 1).ConfigureAwait(false);
        player.Position = Place;

        await handler.ConsumeItemAsync(player, talisman, null, FruitUsage.Undefined).ConfigureAwait(false);

        Assert.That(talisman.Durability, Is.EqualTo(1));
        Assert.That(player.Position, Is.EqualTo(Place));
    }

    /// <summary>A second talisman doesn't replace the place of the one which is in use.</summary>
    [Test]
    public async Task SecondMobilityTalismanIsRefusedAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var handler = new TalismanOfMobilityConsumeHandlerPlugIn();
        var first = await AddTalismanAsync(player, 70, 2).ConfigureAwait(false);
        var second = await AddTalismanAsync(player, 70, 2, BagSlot + 1).ConfigureAwait(false);

        await handler.ConsumeItemAsync(player, first, null, FruitUsage.Undefined).ConfigureAwait(false);

        Assert.That(await handler.ConsumeItemAsync(player, second, null, FruitUsage.Undefined).ConfigureAwait(false), Is.False);
        Assert.That(second.Durability, Is.EqualTo(2));
    }

    /// <summary>The durability of the Talisman of Mobility is no number of pieces, so it doesn't stack.</summary>
    [Test]
    public async Task MobilityTalismanIsNoStackAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var talisman = await AddTalismanAsync(player, 70, 2).ConfigureAwait(false);
        Assert.That(talisman.IsStackable(), Is.False);
    }

    /// <summary>The Talisman of Resurrection returns to the place of the last death, once.</summary>
    [Test]
    public async Task ResurrectionTalismanReturnsToThePlaceOfDeathAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var handler = new TalismanOfResurrectionConsumeHandlerPlugIn();
        var talisman = await AddTalismanAsync(player, 69, 1).ConfigureAwait(false);

        Assert.That(await handler.ConsumeItemAsync(player, talisman, null, FruitUsage.Undefined).ConfigureAwait(false), Is.False);
        Assert.That(talisman.Durability, Is.EqualTo(1));

        player.Position = Place;
        await handler.AttackableGotKilledAsync(player, null).ConfigureAwait(false);
        player.Position = OtherPlace;

        Assert.That(await handler.ConsumeItemAsync(player, talisman, null, FruitUsage.Undefined).ConfigureAwait(false), Is.True);
        Assert.That(talisman.Durability, Is.Zero);
        AssertCharacterIsAt(player, Place);
    }

    /// <summary>
    /// After a change of the character on the same connection, the next one doesn't get to a place of the first one. The
    /// first one still has its own place.
    /// </summary>
    [Test]
    public async Task PlacesBelongToTheCharacterAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var first = player.SelectedCharacter!;
        var resurrection = new TalismanOfResurrectionConsumeHandlerPlugIn();
        var mobility = new TalismanOfMobilityConsumeHandlerPlugIn();
        var resurrectionTalisman = await AddTalismanAsync(player, 69, 1).ConfigureAwait(false);
        var mobilityTalisman = await AddTalismanAsync(player, 70, 2, BagSlot + 1).ConfigureAwait(false);
        player.Position = Place;
        await resurrection.AttackableGotKilledAsync(player, null).ConfigureAwait(false);
        await mobility.ConsumeItemAsync(player, mobilityTalisman, null, FruitUsage.Undefined).ConfigureAwait(false);

        SelectCharacter(player, new BasicModel.Character { Id = Guid.NewGuid(), Name = "Second", CharacterClass = first.CharacterClass, CurrentMap = first.CurrentMap });
        player.Position = OtherPlace;
        Assert.That(await resurrection.ConsumeItemAsync(player, resurrectionTalisman, null, FruitUsage.Undefined).ConfigureAwait(false), Is.False);
        Assert.That(resurrectionTalisman.Durability, Is.EqualTo(1));
        await mobility.ConsumeItemAsync(player, mobilityTalisman, null, FruitUsage.Undefined).ConfigureAwait(false);
        Assert.That(mobilityTalisman.Durability, Is.EqualTo(1), "it saves the own place of this character");
        AssertCharacterIsAt(player, OtherPlace);

        SelectCharacter(player, first);
        player.Position = OtherPlace;
        Assert.That(await resurrection.ConsumeItemAsync(player, resurrectionTalisman, null, FruitUsage.Undefined).ConfigureAwait(false), Is.True);
        AssertCharacterIsAt(player, Place);
    }

    /// <summary>On other maps, e.g. of an event, the talismans are refused and stay.</summary>
    /// <param name="number">The item number of the talisman.</param>
    /// <param name="durability">The durability.</param>
    [TestCase(69, 1)]
    [TestCase(70, 2)]
    public async Task TalismansAreRefusedOnOtherMapsAsync(short number, byte durability)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var resurrection = new TalismanOfResurrectionConsumeHandlerPlugIn();
        BaseConsumeHandlerPlugIn handler = number == 69 ? resurrection : new TalismanOfMobilityConsumeHandlerPlugIn();
        var talisman = await AddTalismanAsync(player, number, durability).ConfigureAwait(false);
        await resurrection.AttackableGotKilledAsync(player, null).ConfigureAwait(false);
        player.CurrentMap!.Definition.Number = 9;

        Assert.That(await handler.ConsumeItemAsync(player, talisman, null, FruitUsage.Undefined).ConfigureAwait(false), Is.False);
        Assert.That(talisman.Durability, Is.EqualTo(durability));
    }

    /// <summary>The Open Access Ticket opens the Sunday map only, and the Complete Secromicon is used first.</summary>
    [Test]
    public async Task VarkaTicketOpensSundayAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var ticket = await AddAsync(player, CreateDefinition(13, 127, 10), BagSlot).ConfigureAwait(false);
        Assert.That(EnterImperialGuardianAction.FindTicket(player, 7), Is.SameAs(ticket));
        Assert.That(EnterImperialGuardianAction.FindTicket(player, 1), Is.Null);

        var secromicon = await AddAsync(player, CreateDefinition(14, 109, 1), BagSlot + 1).ConfigureAwait(false);
        Assert.That(EnterImperialGuardianAction.FindTicket(player, 7), Is.SameAs(secromicon));
    }

    /// <summary>The Goblin Points of a package go to the account with a receipt, but never over the limit.</summary>
    [Test]
    public async Task GoblinPointsGoToTheAccountAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var delivery = new GoblinPointsDeliveryPlugIn();
        var product = new BasicModel.CashShopProduct { ItemDefinition = CreateDefinition(14, 120, 1), Quantity = 115 };
        player.Account!.GoblinPoints = 5;

        Assert.That(delivery.CanDeliver(product), Is.True);
        Assert.That(await delivery.DeliverAsync(player, product).ConfigureAwait(false), Is.EqualTo(CashShopUseResult.Success));
        Assert.That(player.Account.GoblinPoints, Is.EqualTo(120));
        Assert.That(player.Inventory!.Items, Is.Empty);

        player.Account.GoblinPoints = int.MaxValue - 1;
        Assert.That(await delivery.DeliverAsync(player, product).ConfigureAwait(false), Is.EqualTo(CashShopUseResult.CannotUse));
        Assert.That(player.Account.GoblinPoints, Is.EqualTo(int.MaxValue - 1));

        product.Duration = TimeSpan.FromDays(1);
        Assert.That(delivery.CanDeliver(product), Is.False);
    }

    private static void SelectCharacter(Player player, Character character)
        => typeof(Player).GetField("_selectedCharacter", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(player, character);

    private static void AssertCharacterIsAt(Player player, Point place)
    {
        Assert.That((player.SelectedCharacter!.PositionX, player.SelectedCharacter.PositionY), Is.EqualTo((place.X, place.Y)));
    }

    private static BasicModel.ItemDefinition CreateDefinition(byte group, short number, byte durability)
        => new() { Id = Guid.NewGuid(), Group = group, Number = number, Name = "Item", Width = 1, Height = 1, Durability = durability, IsActive = true };

    private static ItemDefinition CreateCharm(short number)
    {
        var definition = CreateDefinition(13, number, 1);
        definition.BasePowerUpAttributes.Add(new BasicModel.ItemBasePowerUpDefinition { TargetAttribute = Stats.CriticalDamageBonus, BaseValue = CharmBonus, AggregateType = AggregateType.AddRaw });
        return definition;
    }

    private static ValueTask<Item> AddTalismanAsync(Player player, short number, byte durability, byte slot = BagSlot)
        => AddAsync(player, CreateDefinition(13, number, (byte)(number == 70 ? 2 : 1)), slot, durability);

    private static async ValueTask<Item> AddAsync(Player player, ItemDefinition definition, byte slot, byte? durability = null)
    {
        var item = player.PersistenceContext.CreateNew<Item>();
        item.Definition = definition;
        item.Durability = durability ?? definition.Durability;
        Assert.That(await player.Inventory!.AddItemAsync(slot, item).ConfigureAwait(false), Is.True);
        return item;
    }
}
