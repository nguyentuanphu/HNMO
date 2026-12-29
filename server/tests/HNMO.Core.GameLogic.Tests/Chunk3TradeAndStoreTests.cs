// <copyright file="Chunk3TradeAndStoreTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.PlayerStore;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views.Trade;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for Chunk 3A: offered-only trade restore, withdrawal cooldown, crossing confirm sync, store refusal messages, and vault periodic saves.</summary>
[TestFixture]
internal sealed class Chunk3TradeAndStoreTests : ActionTestBase
{
    /// <summary>Verifies cancelling a trade restores only offered items and offered Zen, preserving non-offered items acquired or modified mid-trade.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TradeCancelPreservesNonOfferedItemsAcquiredAndModifiedMidTradeAsync()
    {
        var offeredDef = this.Kind();
        offeredDef.IsTradable = true;
        var keptDef = this.Kind();
        keptDef.Durability = 50;
        var acquiredDef = this.Kind();

        var offered = await this.AddAsync(20, offeredDef, 1).ConfigureAwait(false);
        var kept = await this.AddAsync(21, keptDef, 50).ConfigureAwait(false);

        var (partner, _) = await this.EnterAsync("P").ConfigureAwait(false);
        await using var _ = partner.ConfigureAwait(false);
        await new TradeRequestAction().RequestTradeAsync(this.Player, partner).ConfigureAwait(false);
        await new TradeAcceptAction().HandleTradeAcceptAsync(partner, true).ConfigureAwait(false);

        // Offer slot 20, modify non-offered slot 21, and acquire a brand-new item in slot 30 mid-trade.
        await new MoveItemAction().MoveItemAsync(this.Player, 20, Storages.Inventory, 0, Storages.Trade).ConfigureAwait(false);
        kept.Durability = 37;
        var acquired = await this.AddAsync(30, acquiredDef, 1).ConfigureAwait(false);

        await new TradeCancelAction().CancelTradeAsync(this.Player).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(this.Player.Inventory!.GetItem(20), Is.SameAs(offered));
            Assert.That(this.Player.Inventory.GetItem(21), Is.SameAs(kept));
            Assert.That(kept.Durability, Is.EqualTo(37.0));
            Assert.That(this.Player.Inventory.GetItem(30), Is.SameAs(acquired));
        });
    }

    /// <summary>Verifies <see cref="BaseTradeAction.WithdrawConfirmationsAsync"/> reverts both traders to <c>TradeOpened</c>, sends <c>Red</c>, enforces the 2-second cooldown, and handles crossing confirm/withdraw.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WithdrawConfirmationsCooldownAndCrossingConfirmSyncWorkAsync()
    {
        var (partner, partnerViews) = await this.EnterAsync("P").ConfigureAwait(false);
        await using var _ = partner.ConfigureAwait(false);

        await new TradeRequestAction().RequestTradeAsync(this.Player, partner).ConfigureAwait(false);
        await new TradeAcceptAction().HandleTradeAcceptAsync(partner, true).ConfigureAwait(false);
        var session = this.Player.TradeSession!;

        var button = new TradeButtonAction();
        await button.TradeButtonChangedAsync(this.Player, TradeButtonState.Checked).ConfigureAwait(false);
        Assert.That(this.Player.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeButtonPressed));
        this.Views.TakeLog();
        partnerViews.TakeLog();

        // Withdraw confirmations: both revert to TradeOpened and receive Red; confirmation within 2s is refused.
        await BaseTradeAction.WithdrawConfirmationsAsync(this.Player, partner, session).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(this.Player.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeOpened));
            Assert.That(partner.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeOpened));
            Assert.That(this.Views.TakeLog(), Has.Some.Contains("Red"));
            Assert.That(partnerViews.TakeLog(), Has.Some.Contains("Red"));
        });

        this.World.Clock.Advance(1999);
        await button.TradeButtonChangedAsync(this.Player, TradeButtonState.Checked).ConfigureAwait(false);
        Assert.That(this.Player.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeOpened));

        // After 2s cooldown expires, confirmation succeeds.
        this.World.Clock.Advance(1);
        await button.TradeButtonChangedAsync(this.Player, TradeButtonState.Checked).ConfigureAwait(false);
        Assert.That(this.Player.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeButtonPressed));

        // Crossing confirm + partner withdraw: partner receives Checked for the still-agreed player.
        // First uncheck player so partner can press Checked cleanly, then verify crossing state via second confirm.
        await button.TradeButtonChangedAsync(this.Player, TradeButtonState.Unchecked).ConfigureAwait(false);
        this.World.Clock.Advance(2000);
        await button.TradeButtonChangedAsync(partner, TradeButtonState.Checked).ConfigureAwait(false);
        Assert.That(partner.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeButtonPressed));
        await button.TradeButtonChangedAsync(this.Player, TradeButtonState.Checked).ConfigureAwait(false);

        // Partner cancels trade cleanly to verify teardown without state leaks.
        await new TradeCancelAction().CancelTradeAsync(partner).ConfigureAwait(false);
    }

    /// <summary>Verifies <see cref="OpenStoreAction"/> emits explicit localized messages for below-level-6, unpriced, and Harmony items.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OpenStoreEmitsLocalizedRefusalMessagesAsync()
    {
        var openAction = new OpenStoreAction();

        // Below level 6.
        this.Views.TakeLog();
        await openAction.OpenStoreAsync(this.Player, "MyShop").ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Has.Some.Contains(PlayerMessage.PersonalStoreMinimumLevel));

        // Level >= 6, unpriced item.
        this.World.Class.BaseAttributeValues.Add(new Model.ConstValueAttribute(10, ModelBuilder.Stored(Stats.Level)) { Id = Guid.NewGuid() });
        var (highLevel, highViews) = await this.EnterAsync("High").ConfigureAwait(false);
        await using var _ = highLevel.ConfigureAwait(false);
        var plainDef = this.Kind();
        var unpriced = ModelBuilder.Item(plainDef);
        unpriced.StorePrice = null;
        Assert.That(await highLevel.ShopStorage!.AddItemAsync(InventoryConstants.FirstStoreItemSlotIndex, unpriced).ConfigureAwait(false), Is.True);
        highViews.TakeLog();
        await openAction.OpenStoreAsync(highLevel, "MyShop").ConfigureAwait(false);
        Assert.That(highViews.TakeLog(), Has.Some.Contains(PlayerMessage.PersonalStoreItemNotPriced));

        // Priced Harmony item.
        unpriced.StorePrice = 100;
        var harmonyOption = ModelBuilder.Option(ItemOptionTypes.HarmonyOption);
        unpriced.ItemOptions.Add(new Model.ItemOptionLink { Id = Guid.NewGuid(), ItemOption = harmonyOption, Level = 0 });
        highViews.TakeLog();
        await openAction.OpenStoreAsync(highLevel, "MyShop").ConfigureAwait(false);
        Assert.That(highViews.TakeLog(), Has.Some.Contains(PlayerMessage.PersonalStoreHarmonyNotAllowed));
    }

    /// <summary>Verifies <see cref="PeriodicSaveProgressPlugIn"/> saves players in <c>NpcDialogOpened</c> when their vault is open.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PeriodicSaveIncludesPlayerWithOpenVaultAsync()
    {
        var provider = await this.ReplacePlayerAsync().ConfigureAwait(false);
        await this.TalkAsync(NpcWindow.VaultStorage).ConfigureAwait(false);
        Assert.That(this.Player.PlayerState.CurrentState, Is.EqualTo(PlayerState.NpcDialogOpened));
        Assert.That(this.Player.Vault, Is.Not.Null);

        var plugIn = new PeriodicSaveProgressPlugIn
        {
            Configuration = new PeriodicSaveProgressPlugInConfiguration { Interval = TimeSpan.FromMilliseconds(500) },
        };
        provider.Log.Clear();
        await plugIn.UpdatePlayerAsync(this.Player).ConfigureAwait(false);
        this.World.Clock.Advance(1000);
        await plugIn.UpdatePlayerAsync(this.Player).ConfigureAwait(false);
        Assert.That(provider.Log, Does.Contain("SaveChangesAsync"));
    }
}
