// <copyright file="Batch26ShopAndHygieneTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlayerActions.Character;
using HNMO.GameLogic.PlayerActions.Messenger;
using HNMO.GameLogic.PlayerActions.PlayerStore;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views.Trade;
using HNMO.Interfaces;
using HNMO.Persistence;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Regression tests for Batch #26 Track 3: shop item-lock re-check, speed-up test-account isolation, bot letters + LetterReceivedEvent, trade withdrawal cooldown, and SaveKeyConfiguration validation.</summary>
[TestFixture]
internal sealed class Batch26ShopAndHygieneTests
{
    /// <summary>Personal Shop re-checks seller item locks at purchase time (not only when listing).</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ShopPurchaseRefusesItemLockedAfterListingAsync()
    {
        var world = new PlayerWorld();
        world.Configuration.MaximumInventoryMoney = 100_000;
        var itemDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 0, Number = 1, Name = "Sword", Width = 1, Height = 2, Durability = 20, IsActive = true };
        world.Configuration.Items.Add(itemDef);

        var safetyStore = new InMemoryStateStore();
        var safety = new AccountSafetyPlugIn
        {
            Configuration = new AccountSafetyConfiguration { ItemLockEnabled = true },
            StateStore = safetyStore,
        };
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(safety);

        var (seller, _) = await world.EnterAsync().ConfigureAwait(false);
        var (buyer, buyerViews) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            seller.Account!.LoginName = "sellerlock";
            buyer.Account!.LoginName = "buyerlock";
            Assert.That(buyer.TryAddMoney(10_000), Is.True);

            var sword = seller.PersistenceContext.CreateNew<Item>();
            sword.Definition = itemDef;
            sword.Durability = 20;
            sword.StorePrice = 100;
            sword.ItemSlot = 204;
            Assert.That(await seller.ShopStorage!.AddItemAsync(204, sword).ConfigureAwait(false), Is.True);
            seller.ShopStorage.StoreOpen = true;
            await new StoreItemListRequestAction().RequestStoreItemListAsync(buyer, seller).ConfigureAwait(false);

            // Lock the item AFTER it was already listed & shown to the buyer.
            safetyStore.Update<AccountSafetyState>(
                safety.Configuration.FileName,
                AccountSafetyPlugIn.SectionKey,
                _ =>
                {
                    var state = new AccountSafetyState();
                    state.Accounts["sellerlock"] = new AccountSafetyState.AccountRecord
                    {
                        LockedItems = [new AccountSafetyState.LockedItemEntry { Storage = "shop", Slot = 204, ItemId = sword.GetId() }],
                    };
                    return state;
                });

            await new BuyRequestAction().BuyItemAsync(buyer, seller, 204).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(seller.ShopStorage.GetItem(204), Is.SameAs(sword), "Locked item must stay in seller's shop.");
                Assert.That(buyer.Money, Is.EqualTo(10_000), "Buyer must not lose Zen.");
                Assert.That(buyerViews.TakeLog().Any(x => x.Contains("ItemBlock", StringComparison.Ordinal)), Is.True);
            });
        }
        finally
        {
            await buyer.DisposeAsync().ConfigureAwait(false);
            await seller.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Personal Shop refuses purchases between a speed-up test account and a normal player.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ShopPurchaseRefusesSpeedUpTestAccountAndNormalPlayerAsync()
    {
        CashShopTestSpeedUpTracker.ResetForTests();
        try
        {
            var world = new PlayerWorld();
            world.Configuration.MaximumInventoryMoney = 100_000;
            var itemDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 0, Number = 1, Name = "Sword", Width = 1, Height = 2, Durability = 20, IsActive = true };
            world.Configuration.Items.Add(itemDef);

            var (seller, _) = await world.EnterAsync().ConfigureAwait(false);
            var (buyer, buyerViews) = await world.EnterAsync().ConfigureAwait(false);
            try
            {
                seller.Account!.LoginName = "speedup";
                buyer.Account!.LoginName = "normal";
                Assert.That(buyer.TryAddMoney(10_000), Is.True);
                CashShopTestSpeedUpTracker.MarkUsed(seller.Account.GetId());

                var sword = seller.PersistenceContext.CreateNew<Item>();
                sword.Definition = itemDef;
                sword.Durability = 20;
                sword.StorePrice = 100;
                sword.ItemSlot = 204;
                Assert.That(await seller.ShopStorage!.AddItemAsync(204, sword).ConfigureAwait(false), Is.True);
                seller.ShopStorage.StoreOpen = true;
                await new StoreItemListRequestAction().RequestStoreItemListAsync(buyer, seller).ConfigureAwait(false);

                await new BuyRequestAction().BuyItemAsync(buyer, seller, 204).ConfigureAwait(false);

                Assert.Multiple(() =>
                {
                    Assert.That(seller.ShopStorage.GetItem(204), Is.SameAs(sword));
                    Assert.That(buyer.Money, Is.EqualTo(10_000));
                    Assert.That(buyerViews.TakeLog().Any(x => x.Contains("ItemBlock", StringComparison.Ordinal)), Is.True);
                });
            }
            finally
            {
                await buyer.DisposeAsync().ConfigureAwait(false);
                await seller.DisposeAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            CashShopTestSpeedUpTracker.ResetForTests();
        }
    }

    /// <summary>Letters addressed to bots are refused, and accepted letters emit <see cref="LetterReceivedEvent"/>.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LetterRefusesBotsAndPublishesLetterReceivedEventAsync()
    {
        var world = new PlayerWorld();
        world.Configuration.MaximumInventoryMoney = 100_000;
        GameEvent? published = null;
        world.Servers.Answers[nameof(IEventPublisher.GameEventAsync)] = args =>
        {
            published = (GameEvent)args[0]!;
            return null;
        };

        Guid humanId;
        using (var ctx = world.PersistenceContextProvider.CreateNewPlayerContext(world.Configuration))
        {
            var botAcc = ctx.CreateNew<Account>();
            botAcc.LoginName = "botacc";
            botAcc.IsBot = true;
            var botChar = ctx.CreateNew<Character>();
            botChar.Name = "BotChar";
            botChar.CharacterClass = world.Class;
            botAcc.Characters.Add(botChar);

            var humanAcc = ctx.CreateNew<Account>();
            humanAcc.LoginName = "humanacc";
            var humanChar = ctx.CreateNew<Character>();
            humanChar.Name = "HumanChar";
            humanChar.CharacterClass = world.Class;
            humanAcc.Characters.Add(humanChar);

            Assert.That(await ctx.SaveChangesAsync().ConfigureAwait(false), Is.True);
            humanId = humanChar.GetId();
        }

        var (sender, views) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            Assert.That(sender.TryAddMoney(10_000), Is.True);
            await new LetterSendAction().SendLetterAsync(sender, "BotChar", "hi", "sub", 0, 0, 1).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(views.TakeLog().Any(x => x.Contains("ReceiverNotExists", StringComparison.Ordinal)), Is.True);
                Assert.That(published, Is.Null);
            });

            await new LetterSendAction().SendLetterAsync(sender, "HumanChar", "hello", "Greetings", 0, 0, 2).ConfigureAwait(false);
            Assert.That(published, Is.InstanceOf<LetterReceivedEvent>());
            var evt = (LetterReceivedEvent)published!;
            Assert.Multiple(() =>
            {
                Assert.That(evt.ReceiverName, Is.EqualTo("HumanChar"));
                Assert.That(evt.ReceiverCharacterId, Is.EqualTo(humanId));
                Assert.That(evt.Subject, Is.EqualTo("Greetings"));
            });
        }
        finally
        {
            await sender.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Withdrawing trade confirmation starts the 2-second confirmation cooldown.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WithdrawingTradeConfirmationStartsTwoSecondCooldownAsync()
    {
        var world = new PlayerWorld();
        var (a, _) = await world.EnterAsync().ConfigureAwait(false);
        var (b, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            Assert.That(await new TradeRequestAction().RequestTradeAsync(a, b).ConfigureAwait(false), Is.True);
            await new TradeAcceptAction().HandleTradeAcceptAsync(b, true).ConfigureAwait(false);

            var button = new TradeButtonAction();
            await button.TradeButtonChangedAsync(a, TradeButtonState.Checked).ConfigureAwait(false);
            Assert.That(a.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeButtonPressed));

            await button.TradeButtonChangedAsync(a, TradeButtonState.Unchecked).ConfigureAwait(false);
            Assert.That(a.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeOpened));

            // Immediately re-checking within 2 seconds must be blocked.
            await button.TradeButtonChangedAsync(a, TradeButtonState.Checked).ConfigureAwait(false);
            Assert.That(a.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeOpened));

            // After 2 seconds, checking succeeds again.
            world.Clock.Advance(2000);
            await button.TradeButtonChangedAsync(a, TradeButtonState.Checked).ConfigureAwait(false);
            Assert.That(a.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeButtonPressed));
        }
        finally
        {
            await b.DisposeAsync().ConfigureAwait(false);
            await a.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>SaveKeyConfigurationAction returns quietly on null, empty, or oversized arrays.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SaveKeyConfigurationIgnoresInvalidArraysAsync()
    {
        var world = new PlayerWorld();
        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            player.SelectedCharacter!.KeyConfiguration = [1, 2, 3];
            var action = new SaveKeyConfigurationAction();
            action.SaveKeyConfiguration(player, null);
            action.SaveKeyConfiguration(player, []);
            action.SaveKeyConfiguration(player, new byte[SaveKeyConfigurationAction.MaxKeyConfigurationLength + 1]);
            Assert.That(player.SelectedCharacter.KeyConfiguration, Is.EqualTo(new byte[] { 1, 2, 3 }));
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    private sealed class InMemoryStateStore : IHnmoStateStore
    {
        private readonly Dictionary<string, string> _data = new(StringComparer.OrdinalIgnoreCase);

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
        {
            var key = $"{fileName}::{sectionKey}";
            return this._data.TryGetValue(key, out var json)
                ? System.Text.Json.JsonSerializer.Deserialize<T>(json)
                : null;
        }

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> mutator)
            where T : class
        {
            var key = $"{fileName}::{sectionKey}";
            var next = mutator(this.Read<T>(fileName, sectionKey));
            this._data[key] = System.Text.Json.JsonSerializer.Serialize(next);
            return next;
        }
    }
}
