// <copyright file="TimeLimitedItemTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel;
using HNMO.DataModel.Attributes;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlayerActions.CashShop;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlugIns.CombiningLeftovers;
using HNMO.GameLogic.PlugIns.GremoryCase;
using HNMO.GameLogic.PlugIns.MountChain;
using HNMO.GameLogic.PlugIns.S6Events;
using HNMO.GameLogic.Views.CashShop;
using HNMO.GameServer.RemoteView.Inventory;
using HNMO.Persistence;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Tests for cash shop products which are bought for a time: items with an end, and boosts.
/// </summary>
[TestFixture]
public class TimeLimitedItemTests
{
    private const int TimedPetPrice = 10;
    private const int PermanentPetPrice = 20;
    private const int TimedSealPrice = 30;
    private const int OtherTimedSealPrice = 40;
    private const byte BagSlot = 20;
    private const byte PetSlot = 8;
    private const short SealEffect = 40;
    private const short OtherSealEffect = 41;
    private const byte SealSubType = 9;

    private readonly CashShopActions _actions = new();

    /// <summary>The item stays until the second before its end and is gone at its end, worn or in the bag.</summary>
    /// <param name="slot">The slot of the item.</param>
    /// <param name="updateClient">Whether the player is in the world.</param>
    [TestCase(BagSlot, true)]
    [TestCase(BagSlot, false)]
    [TestCase(PetSlot, true)]
    [TestCase(PetSlot, false)]
    public async Task ItemIsRemovedAtItsEndAsync(byte slot, bool updateClient)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var end = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var item = await AddItemAsync(player, slot, end).ConfigureAwait(false);
        var permanent = await AddItemAsync(player, BagSlot + 1, null).ConfigureAwait(false);

        var before = await ItemExpiration.RemoveExpiredItemsAsync(player, end.AddSeconds(-1), updateClient).ConfigureAwait(false);
        Assert.That(before, Is.Empty);
        Assert.That(player.Inventory!.Items, Is.EquivalentTo(new[] { item, permanent }));

        var after = await ItemExpiration.RemoveExpiredItemsAsync(player, end, updateClient).ConfigureAwait(false);
        Assert.That(after, Is.EqualTo(new[] { item }));
        Assert.That(player.Inventory.Items, Is.EqualTo(new[] { permanent }));
    }

    /// <summary>An item whose end the database returned as local time ends at the same instant.</summary>
    [Test]
    public void LocalTimeOfTheDatabaseIsTheSameInstant()
    {
        var end = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var item = new Item { ExpiresAtUtc = end.ToLocalTime() };
        Assert.That(item.IsExpired(end.AddSeconds(-1)), Is.False);
        Assert.That(item.IsExpired(end), Is.True);
        Assert.That(item.GetExpiryUtc(), Is.EqualTo(end));
    }

    /// <summary>The check of the game context, which runs each second, removes the item and saves the player.</summary>
    [Test]
    public async Task PeriodicCheckRemovesEndedItemsAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        await player.GameContext.AddPlayerAsync(player).ConfigureAwait(false);
        await AddItemAsync(player, BagSlot, DateTime.UtcNow.AddSeconds(-1)).ConfigureAwait(false);
        var valid = await AddItemAsync(player, BagSlot + 1, DateTime.UtcNow.AddMinutes(5)).ConfigureAwait(false);

        await ItemExpiration.RemoveExpiredItemsAsync(player.GameContext, DateTime.UtcNow).ConfigureAwait(false);

        Assert.That(player.Inventory!.Items, Is.EqualTo(new[] { valid }));
    }

    /// <summary>An item which ends during a trade doesn't come back when the trade is cancelled.</summary>
    [Test]
    public async Task EndedItemDoesNotComeBackFromTheBackupAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var item = await AddItemAsync(player, BagSlot, DateTime.UtcNow.AddSeconds(-1)).ConfigureAwait(false);
        var backup = new BackupItemStorage(player.Inventory!.ItemStorage);
        Assert.That(backup.Items, Does.Contain(item));
        var offer = new Storage(32, new BasicModel.ItemStorage());
        var offered = await AddItemAsync(player, BagSlot + 1, null).ConfigureAwait(false);
        await player.Inventory.RemoveItemAsync(offered).ConfigureAwait(false);
        Assert.That(await offer.AddItemAsync(0, offered).ConfigureAwait(false), Is.True);

        await ItemExpiration.RemoveExpiredItemsAsync(player, DateTime.UtcNow, true).ConfigureAwait(false);
        await BackupItemStorage.ReturnOfferAsync(player.Inventory, offer, backup, player.Logger, "owner").ConfigureAwait(false);

        Assert.That(player.Inventory.Items, Is.EqualTo(new[] { offered }));
    }

    /// <summary>A copy of the item (a drop, a trade, the Gremory Case) keeps the end.</summary>
    [Test]
    public async Task CopiesKeepTheEndAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var end = DateTime.UtcNow.AddDays(7);
        var item = await AddItemAsync(player, BagSlot, end).ConfigureAwait(false);

        var copy = new TemporaryItem();
        copy.AssignValues(item);
        Assert.That(copy.ExpiresAtUtc, Is.EqualTo(end));
        Assert.That(GremoryCaseItem.From(item).ExpiresAtUtc, Is.EqualTo(end));
    }

    /// <summary>A time-limited item isn't a material: what comes out would have no end.</summary>
    [Test]
    public async Task TimeLimitedItemsAreNoMaterialsAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var timed = await AddItemAsync(player, BagSlot, DateTime.UtcNow.AddDays(7)).ConfigureAwait(false);
        var permanent = await AddItemAsync(player, BagSlot + 1, null).ConfigureAwait(false);

        Assert.That(CombiningLeftoversStateWriter.ReadBag(player).Select(b => b.Slot), Is.EqualTo(new[] { permanent.ItemSlot }));
        Assert.That(MountChainStateWriter.ReadBag(player).Select(b => b.Slot), Is.EqualTo(new[] { permanent.ItemSlot }));
        Assert.That(S6EventsEngine.CountUnboundStackedItems(player.Inventory, 13, 0), Is.EqualTo(1));
        Assert.That(await S6EventsEngine.TryConsumeStackedItemsAsync(player, 13, 0, 2).ConfigureAwait(false), Is.False);
        Assert.That(player.Inventory!.Items, Does.Contain(timed));
        Assert.That(timed.IsStackable(), Is.False);
    }

    /// <summary>Pieces without an end are never put on a time-limited item, because they would vanish with it.</summary>
    [Test]
    public void PermanentPiecesDoNotStackOnATimeLimitedItem()
    {
        var definition = new BasicModel.ItemDefinition { Group = 14, Number = 13, Name = "Jewel", Width = 1, Height = 1, Durability = 10 };
        var permanent = new BasicModel.Item { Definition = definition, Durability = 2 };
        var other = new BasicModel.Item { Definition = definition, Durability = 3 };
        Assert.That((permanent.CanCompletelyStackOn(other), permanent.CanPartiallyStackOn(other)), Is.EqualTo((true, true)));

        other.ExpiresAtUtc = DateTime.UtcNow.AddDays(7);

        Assert.That((permanent.CanCompletelyStackOn(other), permanent.CanPartiallyStackOn(other)), Is.EqualTo((false, false)));
        Assert.That((other.CanCompletelyStackOn(permanent), other.CanPartiallyStackOn(permanent)), Is.EqualTo((false, false)));
    }

    /// <summary>A time-limited item can be moved in the bag, but neither into the vault, a trade nor the store.</summary>
    /// <param name="target">The target storage.</param>
    [TestCase(Storages.Vault)]
    [TestCase(Storages.Trade)]
    [TestCase(Storages.PersonalStore)]
    [TestCase(Storages.ChaosMachine)]
    public async Task TimeLimitedItemStaysInTheBagAsync(Storages target)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Vault = new Storage(120, new BasicModel.ItemStorage());
        var item = await AddItemAsync(player, BagSlot, DateTime.UtcNow.AddDays(7)).ConfigureAwait(false);
        var action = new MoveItemAction();

        await action.MoveItemAsync(player, BagSlot, Storages.Inventory, target == Storages.PersonalStore ? InventoryConstants.FirstStoreItemSlotIndex : (byte)0, target).ConfigureAwait(false);
        Assert.That(item.ItemSlot, Is.EqualTo(BagSlot));
        Assert.That(player.Inventory!.Items, Does.Contain(item));
        Assert.That(player.Vault.Items, Is.Empty);

        await action.MoveItemAsync(player, BagSlot, Storages.Inventory, BagSlot + 3, Storages.Inventory).ConfigureAwait(false);
        Assert.That(item.ItemSlot, Is.EqualTo(BagSlot + 3));
    }

    /// <summary>A time-limited item can't be dropped.</summary>
    [Test]
    public async Task TimeLimitedItemCannotBeDroppedAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var item = await AddItemAsync(player, BagSlot, DateTime.UtcNow.AddDays(7)).ConfigureAwait(false);

        await new DropItemAction().DropItemAsync(player, BagSlot, player.Position).ConfigureAwait(false);

        Assert.That(player.Inventory!.Items, Does.Contain(item));
    }

    /// <summary>The delivered item gets its end from the time of the product; a permanent one gets none.</summary>
    [Test]
    public async Task DeliveredItemHasItsEndAsync()
    {
        var player = await this.CreateShopPlayerAsync().ConfigureAwait(false);
        await this.UseProductAsync(player, TimedPetPrice).ConfigureAwait(false);
        await this.UseProductAsync(player, PermanentPetPrice).ConfigureAwait(false);

        var items = player.Inventory!.Items.ToList();
        Assert.That(items, Has.Count.EqualTo(2));
        Assert.That(items.Single(i => i.Definition!.Number == 0).ExpiresAtUtc, Is.EqualTo(DateTime.UtcNow.AddDays(7)).Within(TimeSpan.FromMinutes(1)));
        Assert.That(items.Single(i => i.Definition!.Number == 1).ExpiresAtUtc, Is.Null);
    }

    /// <summary>A failed save after the use delivers a time-limited item or boost only once, with the same end.</summary>
    [TestCase(TimedPetPrice)]
    [TestCase(TimedSealPrice)]
    public async Task FailedSaveDeliversOnlyOnceAsync(int priceSequence)
    {
        var player = await this.CreateShopPlayerAsync().ConfigureAwait(false);
        var storageItem = player.PersistenceContext.CreateNew<CashShopStorageItem>();
        storageItem.AccountId = player.Account!.GetId();
        storageItem.ProductSequence = priceSequence;
        storageItem.PriceSequence = priceSequence;
        await player.PersistenceContext.SaveChangesAsync().ConfigureAwait(false);
        var saveFails = true;
        CashShopActionsTest.SaveFailingContext.Install(player, () => saveFails);

        await this._actions.UseStorageItemAsync(player, 0, priceSequence).ConfigureAwait(false);
        await this._actions.UseStorageItemAsync(player, 0, priceSequence).ConfigureAwait(false);
        saveFails = false;
        await player.SaveProgressAsync().ConfigureAwait(false);
        await this._actions.UseStorageItemAsync(player, 0, priceSequence).ConfigureAwait(false);

        Assert.That(await player.PersistenceContext.GetCashShopStorageItemsAsync(player.Account!.GetId()).ConfigureAwait(false), Is.Empty);
        var left = priceSequence == TimedPetPrice
            ? player.Inventory!.Items.Single().ExpiresAtUtc!.Value - DateTime.UtcNow
            : player.MagicEffectList.GetActiveEffectsSnapshot().Single().TimeLeft;
        Assert.That(left, Is.EqualTo(TimeSpan.FromDays(7)).Within(TimeSpan.FromMinutes(1)));
    }

    /// <summary>
    /// A purchase of a time-limited product which surely wasn't saved takes no coins and leaves nothing to use. When it's
    /// unknown whether it was saved, the coins stay taken and the product waits in the storage: never both, never none.
    /// </summary>
    [TestCase(TimedPetPrice, true)]
    [TestCase(TimedSealPrice, true)]
    [TestCase(TimedPetPrice, false)]
    [TestCase(TimedSealPrice, false)]
    public async Task FailedPurchaseLeavesNoItemAndNoBoostAsync(int priceSequence, bool surelyNotSaved)
    {
        var player = await this.CreateShopPlayerAsync().ConfigureAwait(false);
        player.Account!.WCoinC = 1000;
        var saveFails = true;
        Exception error = new InvalidOperationException("The save failed.");
        if (surelyNotSaved)
        {
            error = new PersistenceConflictException(error);
        }

        CoinConcurrencyD5BatchATests.SaveOutcomeProxy.Install(player, onSave: () => saveFails ? ValueTask.FromException<bool>(error) : null);

        async Task BuyAsync() => await this._actions.BuyAsync(player, priceSequence, priceSequence, CashShopCoinType.WCoinC).ConfigureAwait(false);
        if (surelyNotSaved)
        {
            await BuyAsync().ConfigureAwait(false);
        }
        else
        {
            Assert.ThrowsAsync<InvalidOperationException>(BuyAsync);
        }

        saveFails = false;
        await player.SaveProgressAsync().ConfigureAwait(false);

        var stored = await player.PersistenceContext.GetCashShopStorageItemsAsync(player.Account.GetId()).ConfigureAwait(false);
        Assert.That(player.Account.WCoinC, surelyNotSaved ? Is.EqualTo(1000) : Is.LessThan(1000));
        Assert.That(stored, Has.Count.EqualTo(surelyNotSaved ? 0 : 1));
        Assert.That(player.Inventory!.Items, Is.Empty);
        Assert.That(player.MagicEffectList.GetActiveEffectsSnapshot(), Is.Empty);
    }

    /// <summary>A boost starts at once instead of an item, the same one again adds its time.</summary>
    [Test]
    public async Task SameBoostAddsItsTimeAsync()
    {
        var player = await this.CreateShopPlayerAsync().ConfigureAwait(false);
        await this.UseProductAsync(player, TimedSealPrice).ConfigureAwait(false);
        await this.UseProductAsync(player, TimedSealPrice).ConfigureAwait(false);

        Assert.That(player.Inventory!.Items, Is.Empty);
        Assert.That(player.MagicEffectList.TryGetEffect(SealEffect, out var effect), Is.True);
        Assert.That(effect!.IsPurchased, Is.True);
        Assert.That(effect.KeepsAcrossLogout, Is.True);
        Assert.That(effect.TimeLeft, Is.EqualTo(TimeSpan.FromDays(14)).Within(TimeSpan.FromMinutes(1)));
        Assert.That(player.MagicEffectList.GetActiveEffectsSnapshot(), Has.Count.EqualTo(1));
    }

    /// <summary>Another bought boost of the same kind is refused and stays in the storage.</summary>
    [Test]
    public async Task OtherBoostOfTheKindStaysInTheStorageAsync()
    {
        var player = await this.CreateShopPlayerAsync().ConfigureAwait(false);
        await this.UseProductAsync(player, TimedSealPrice).ConfigureAwait(false);
        await this.UseProductAsync(player, OtherTimedSealPrice).ConfigureAwait(false);

        Assert.That(player.MagicEffectList.ContainsEffect(SealEffect), Is.True);
        Assert.That(player.MagicEffectList.ContainsEffect(OtherSealEffect), Is.False);
        var left = await player.PersistenceContext.GetCashShopStorageItemsAsync(player.Account!.GetId()).ConfigureAwait(false);
        Assert.That(left.Select(i => i.PriceSequence), Is.EqualTo(new[] { OtherTimedSealPrice }));
    }

    /// <summary>A bought boost replaces a consumed one of its kind, and survives the death of the character.</summary>
    [Test]
    public async Task BoughtBoostReplacesAConsumedOneAndSurvivesDeathAsync()
    {
        var player = await this.CreateShopPlayerAsync().ConfigureAwait(false);
        var consumed = CreateEffect(OtherSealEffect);
        await player.MagicEffectList.AddEffectAsync(new MagicEffect(TimeSpan.FromMinutes(30), consumed, new MagicEffect.ElementWithTarget(new ConstantElement(1), Stats.TotalStrength)) { KeepsAcrossLogout = true }).ConfigureAwait(false);

        await this.UseProductAsync(player, TimedSealPrice).ConfigureAwait(false);
        Assert.That(player.MagicEffectList.ContainsEffect(OtherSealEffect), Is.False);
        Assert.That(player.MagicEffectList.ContainsEffect(SealEffect), Is.True);

        await player.MagicEffectList.ClearEffectsAfterDeathAsync().ConfigureAwait(false);
        Assert.That(player.MagicEffectList.ContainsEffect(SealEffect), Is.True);
    }

    /// <summary>Which time-limited products can be delivered: single items and boosts, but no stack of pieces.</summary>
    [Test]
    public void SupportedProducts()
    {
        static BasicModel.CashShopProduct Product(ItemDefinition definition, int days) => new() { ItemDefinition = definition, Duration = TimeSpan.FromDays(days), Quantity = 1 };
        var pet = new BasicModel.ItemDefinition { Group = 13, IsActive = true, Durability = 255, ItemSlot = new BasicModel.ItemSlotType() };
        var charm = new BasicModel.ItemDefinition { Group = 13, IsActive = true, Durability = 1 };
        var stack = new BasicModel.ItemDefinition { Group = 14, IsActive = true, Durability = 255 };
        var seal = new BasicModel.ItemDefinition { Group = 13, IsActive = true, Durability = 10, ConsumeEffect = CreateEffect(SealEffect) };
        Assert.Multiple(() =>
        {
            Assert.That(Product(pet, 7).CanBeDelivered(), Is.True);
            Assert.That(Product(charm, 7).CanBeDelivered(), Is.True);
            Assert.That(Product(seal, 7).CanBeDelivered(), Is.True);
            Assert.That(Product(stack, 7).CanBeDelivered(), Is.False);
            Assert.That(Product(stack, 0).CanBeDelivered(), Is.True);
            Assert.That(Product(pet, 7).CanBeDeliveredPermanently(), Is.False);
            Assert.That(Product(pet, 0).CanBeDeliveredPermanently(), Is.True);
        });
    }

    /// <summary>Potion of Bless (Level 0) and Potion of Soul (Level 1) keep their remaining time after logging out and restore from Configuration.MagicEffects.</summary>
    [TestCase("Season 6.3", 400)]
    [TestCase("Season 9", 400)]
    [TestCase("Arena", 400)]
    [TestCase("Classic 0.97d", 350)]
    public async Task SiegePotionsKeepTheirTimeAcrossLogoutAsync(string realm, int maxLevel)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.GameContext.Configuration.MaximumLevel = (short)maxLevel;
        player.GameContext.PlugInManager.RegisterPlugIn<HNMO.GameLogic.PlayerActions.ItemConsumeActions.IItemConsumeHandlerPlugIn, HNMO.GameLogic.PlayerActions.ItemConsumeActions.SiegePotionConsumeHandlerPlugIn>();

        var config = new HNMO.GameLogic.PlayerActions.ItemConsumeActions.SiegePotionConsumeHandlerConfiguration();
        var blessDef = CreateEffect(config.BlessEffectNumber);
        blessDef.SubType = 10;
        blessDef.Duration = new BasicModel.PowerUpDefinitionValue();
        blessDef.Duration.ConstantValue.Value = 120;
        var soulDef = CreateEffect(config.SoulEffectNumber);
        soulDef.SubType = 11;
        soulDef.Duration = new BasicModel.PowerUpDefinitionValue();
        soulDef.Duration.ConstantValue.Value = 180;
        Moq.Mock.Get(player.GameContext.Configuration).Setup(c => c.MagicEffects).Returns(new List<MagicEffectDefinition> { blessDef, soulDef });

        var siegePotionDef = player.PersistenceContext.CreateNew<BasicModel.ItemDefinition>();
        siegePotionDef.Group = ItemConstants.SiegePotion.Group;
        siegePotionDef.Number = ItemConstants.SiegePotion.Number!.Value;
        siegePotionDef.Name = "Siege Potion";
        siegePotionDef.Width = 1;
        siegePotionDef.Height = 1;
        siegePotionDef.Durability = 1;

        var blessItem = player.PersistenceContext.CreateNew<BasicModel.Item>();
        blessItem.Definition = siegePotionDef;
        blessItem.Level = 0;
        blessItem.Durability = 1;
        blessItem.ItemSlot = (byte)(InventoryConstants.FirstEquippableItemSlotIndex + 12);
        await player.Inventory!.AddItemAsync(blessItem.ItemSlot, blessItem).ConfigureAwait(false);

        var soulItem = player.PersistenceContext.CreateNew<BasicModel.Item>();
        soulItem.Definition = siegePotionDef;
        soulItem.Level = 1;
        soulItem.Durability = 1;
        soulItem.ItemSlot = (byte)(InventoryConstants.FirstEquippableItemSlotIndex + 13);
        await player.Inventory.AddItemAsync(soulItem.ItemSlot, soulItem).ConfigureAwait(false);

        var consumeAction = new HNMO.GameLogic.PlayerActions.ItemConsumeActions.ItemConsumeAction();
        await consumeAction.HandleConsumeRequestAsync(player, blessItem.ItemSlot, byte.MaxValue, HNMO.GameLogic.PlayerActions.ItemConsumeActions.FruitUsage.Undefined).ConfigureAwait(false);
        await consumeAction.HandleConsumeRequestAsync(player, soulItem.ItemSlot, byte.MaxValue, HNMO.GameLogic.PlayerActions.ItemConsumeActions.FruitUsage.Undefined).ConfigureAwait(false);

        var logoutUtc = DateTime.UtcNow;
        var character = player.PersistenceContext.CreateNew<BasicModel.Character>();
        await TimedEffectPersistence.CaptureAsync(player, character, logoutUtc).ConfigureAwait(false);
        Assert.That(character.TimedEffects.Select(e => e.EffectNumber), Is.EquivalentTo(new[] { config.BlessEffectNumber, config.SoulEffectNumber }), $"[{realm}] Both Bless and Soul potion effects should be captured on logout.");

        foreach (var active in player.MagicEffectList.GetActiveEffectsSnapshot())
        {
            await active.DisposeAsync().ConfigureAwait(false);
        }

        await TimedEffectPersistence.RestoreAsync(player, character, logoutUtc.AddSeconds(30)).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.MagicEffectList.TryGetEffect(config.BlessEffectNumber, out var restoredBless), Is.True, $"[{realm}] Potion of Bless should restore after logout.");
            Assert.That(restoredBless!.TimeLeft, Is.EqualTo(TimeSpan.FromSeconds(90)).Within(TimeSpan.FromSeconds(5)));
            Assert.That(player.MagicEffectList.TryGetEffect(config.SoulEffectNumber, out var restoredSoul), Is.True, $"[{realm}] Potion of Soul should restore after logout.");
            Assert.That(restoredSoul!.TimeLeft, Is.EqualTo(TimeSpan.FromSeconds(150)).Within(TimeSpan.FromSeconds(5)));
        });
    }

    /// <summary>The client gets the end of the item after the item, with the slot it moved to; none for a permanent item.</summary>
    [Test]
    public async Task ClientGetsTheEndAsync()
    {
        var (player, output) = CastleSiegeRemoteViewTestHelper.CreatePlayer();
        var end = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var seconds = BitConverter.GetBytes((uint)new DateTimeOffset(end).ToUnixTimeSeconds());
        var item = new Item { ItemSlot = BagSlot, ExpiresAtUtc = end };

        await player.Connection!.SendItemExpiryAsync(item).ConfigureAwait(false);
        await player.Connection!.SendItemExpiryAsync(item, 30).ConfigureAwait(false);
        await player.Connection!.SendItemExpiryAsync(new Item { ItemSlot = 21 }).ConfigureAwait(false);

        var sent = output.ToArray();
        sent[4] = sent[5] = sent[16] = sent[17] = 0; // not used by the packet
        Assert.That(sent, Is.EqualTo(new byte[]
        {
            0xC1, 12, 0xD2, 0x12, 0, 0, BagSlot, 0, seconds[0], seconds[1], seconds[2], seconds[3],
            0xC1, 12, 0xD2, 0x12, 0, 0, 30, 0, seconds[0], seconds[1], seconds[2], seconds[3],
        }));
    }

    private static async ValueTask<Item> AddItemAsync(Player player, byte slot, DateTime? end)
    {
        var item = player.PersistenceContext.CreateNew<Item>();
        item.Definition = new BasicModel.ItemDefinition { Group = 13, Number = 0, Name = "Guardian Angel", Width = 1, Height = 1, Durability = 1, IsActive = true };
        item.Durability = 1;
        item.ExpiresAtUtc = end;
        Assert.That(await player.Inventory!.AddItemAsync(slot, item).ConfigureAwait(false), Is.True);
        return item;
    }

    private static MagicEffectDefinition CreateEffect(short number)
    {
        var effect = new BasicModel.MagicEffectDefinition { Number = number, SubType = SealSubType, Name = "Seal" };
        effect.PowerUpDefinitions.Add(new BasicModel.PowerUpDefinition
        {
            TargetAttribute = Stats.TotalStrength,
            Boost = new BasicModel.PowerUpDefinitionValue { ConstantValue = { Value = 5 } },
        });
        return effect;
    }

    private static CashShopPackage CreatePackage(int sequence, ItemDefinition item, int days)
    {
        var package = new BasicModel.CashShopPackage { PackageSequence = sequence, CoinType = CashShopCoinType.WCoinC, IsForSale = true };
        package.Products.Add(new BasicModel.CashShopProduct
        {
            ProductSequence = sequence,
            PriceSequence = sequence,
            Price = sequence,
            Quantity = 1,
            Duration = TimeSpan.FromDays(days),
            ItemDefinition = item,
        });
        return package;
    }

    private async ValueTask UseProductAsync(Player player, int priceSequence)
    {
        var storageItem = player.PersistenceContext.CreateNew<CashShopStorageItem>();
        storageItem.AccountId = player.Account!.GetId();
        storageItem.ProductSequence = priceSequence;
        storageItem.PriceSequence = priceSequence;
        storageItem.AddedAt = DateTime.UtcNow;
        await player.PersistenceContext.SaveChangesAsync().ConfigureAwait(false);
        await this._actions.UseStorageItemAsync(player, 0, priceSequence).ConfigureAwait(false);
    }

    private async ValueTask<Player> CreateShopPlayerAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.GameContext.FeaturePlugIns.AddPlugIn(new CashShopFeaturePlugIn(), true);
        var configuration = new BasicModel.CashShopConfiguration();
        static ItemDefinition Pet(short number) => new BasicModel.ItemDefinition() { Group = 13, Number = number, Name = "Pet", Width = 1, Height = 1, Durability = 1, IsActive = true };
        configuration.Packages.Add(CreatePackage(TimedPetPrice, Pet(0), 7));
        configuration.Packages.Add(CreatePackage(PermanentPetPrice, Pet(1), 0));
        configuration.Packages.Add(CreatePackage(TimedSealPrice, new BasicModel.ItemDefinition { Group = 13, Number = 43, Name = "Seal", Width = 1, Height = 1, Durability = 1, IsActive = true, ConsumeEffect = CreateEffect(SealEffect) }, 7));
        configuration.Packages.Add(CreatePackage(OtherTimedSealPrice, new BasicModel.ItemDefinition { Group = 13, Number = 44, Name = "Other", Width = 1, Height = 1, Durability = 1, IsActive = true, ConsumeEffect = CreateEffect(OtherSealEffect) }, 7));
        player.GameContext.Configuration.CashShopConfiguration = configuration;
        await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        player.CurrentMap!.Terrain.SafezoneMap[player.Position.X, player.Position.Y] = true;
        await this._actions.OpenAsync(player).ConfigureAwait(false);
        return player;
    }
}
