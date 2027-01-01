// <copyright file="TradeTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Trades;

using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.PlugIns;
using HNMO.GameLogic.Views.Trade;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for the trade of two players.</summary>
[TestFixture]
internal class TradeTests
{
    private const byte FirstSlot = 12;

    private readonly List<(Player Player, PlayerViews Views)> _all = [];
    private PlayerWorld _world = null!;

    [SetUp]
    public async Task SetUpAsync()
    {
        this._world = new();
        this._all.Clear();
        foreach (var name in new[] { "A", "B", "C" })
        {
            var character = this._world.Character();
            character.Name = name;
            character.Inventory!.Money = 500;
            this._all.Add(await this._world.EnterAsync(character).ConfigureAwait(false));
        }
    }

    [TearDown]
    public async Task TearDownAsync()
    {
        foreach (var (player, _) in this._all)
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }

        Assert.That(this._world.Logger.Errors, Is.Empty);
    }

    /// <summary>The other player is asked, and both can't do anything else until the answer.</summary>
    [Test]
    public async Task RequestAsync()
    {
        Assert.That(await RequestAsync(this[0], this[1]).ConfigureAwait(false), Is.True);
        Assert.That(this[0].TradeSession, Is.Not.Null.And.SameAs(this[1].TradeSession));
        Assert.That((this[0].TradingPartner, this[1].TradingPartner), Is.EqualTo((this[1], this[0])));
        Assert.That((this[0].PlayerState.CurrentState, this[1].PlayerState.CurrentState), Is.EqualTo((PlayerState.TradeRequested, PlayerState.TradeRequested)));
        this.AssertViews([], ["trade with A?"]);
        Assert.That(await RequestAsync(this[2], this[1]).ConfigureAwait(false), Is.False);
        Assert.That(await RequestAsync(this[2], this[2]).ConfigureAwait(false), Is.False);
        Assert.That((this[2].PlayerState.CurrentState, this[2].TradeSession), Is.EqualTo((PlayerState.EnteredWorld, (TradeSession?)null)));
    }

    /// <summary>Nobody trades in a realm which refuses it, nor as long as the own account is locked for it. Then nobody else is asked.</summary>
    /// <param name="isLocked">Whether it's the account.</param>
    /// <param name="reason">What the player is told.</param>
    [TestCase(false, "realm")]
    [TestCase(true, "locked")]
    public async Task RefusedAsync(bool isLocked, string reason)
    {
        var restrictions = new TestRestrictions();
        this._world.Restrictions = restrictions;
        (isLocked ? restrictions.Locked : restrictions.Refused).Add(RestrictedAction.Trade);
        Assert.That(await RequestAsync(this[0], this[1]).ConfigureAwait(false), Is.False);
        Assert.That((this[0].TradeSession, this[1].TradeSession, this[0].PlayerState.CurrentState), Is.EqualTo(((TradeSession?)null, (TradeSession?)null, PlayerState.EnteredWorld)));
        Assert.That(this._all[0].Views.TakeLog(), Has.One.Contains(reason));
        Assert.That(this._all[1].Views.TakeLog(), Has.None.StartsWith("trade with"));
    }

    /// <summary>A test account trades only with another one. Only who asks is told, and before anything about locks.</summary>
    /// <param name="isTestFrom">Whether the asking player has a test account.</param>
    /// <param name="isTestTo">Whether the other one has.</param>
    /// <param name="isPossible">Whether they can trade.</param>
    [TestCase(true, true, true)]
    [TestCase(true, false, false)]
    [TestCase(false, true, false)]
    public async Task TestAccountAsync(bool isTestFrom, bool isTestTo, bool isPossible)
    {
        var restrictions = new TestRestrictions();
        this._world.Restrictions = restrictions;
        foreach (var player in new[] { isTestFrom ? this[0] : null, isTestTo ? this[1] : null })
        {
            if (player is not null)
            {
                restrictions.TestAccounts.Add(player.Account!);
            }
        }

        if (!isPossible)
        {
            restrictions.Locked.Add(RestrictedAction.Trade);
        }

        this.TakeViews();
        Assert.That(await RequestAsync(this[0], this[1]).ConfigureAwait(false), Is.EqualTo(isPossible));
        var texts = this._all[0].Views.TakeLog();
        Assert.That(texts, isPossible ? Is.Empty : Has.Length.EqualTo(1).And.One.Contains("Test accounts cannot trade with real players."));
        Assert.That(this._all[1].Views.TakeLog(), isPossible ? Has.Length.EqualTo(1) : Is.Empty);
    }

    /// <summary>The account of the partner must not be locked either. Only who asks is told, after everything about the own account.</summary>
    /// <param name="isOwnLocked">Whether the own account is locked too.</param>
    /// <param name="reason">What the player is told.</param>
    [TestCase(false, "B has to enter their second password before trading.")]
    [TestCase(true, "locked")]
    public async Task LockedPartnerAsync(bool isOwnLocked, string reason)
    {
        var restrictions = new TestRestrictions();
        this._world.Restrictions = restrictions;
        restrictions.LockedPlayers.Add(this[1]);
        if (isOwnLocked)
        {
            restrictions.Locked.Add(RestrictedAction.Trade);
        }

        this.TakeViews();
        Assert.That(await RequestAsync(this[0], this[1]).ConfigureAwait(false), Is.False);
        Assert.That((this[0].TradeSession, this[1].TradeSession), Is.EqualTo(((TradeSession?)null, (TradeSession?)null)));
        Assert.That(this._all[0].Views.TakeLog(), Has.Length.EqualTo(1).And.One.Contains(reason));
        Assert.That(this._all[1].Views.TakeLog(), Is.Empty);
    }

    /// <summary>An account isn't a test account because of its name (question 223).</summary>
    [Test]
    public async Task TestNameAsync()
    {
        this[0].Account!.LoginName = "test0";
        Assert.That(await RequestAsync(this[0], this[1]).ConfigureAwait(false), Is.True);
    }

    /// <summary>Only the asked player answers. After a no both are free again.</summary>
    [Test]
    public async Task DeclineAsync()
    {
        await RequestAsync(this[0], this[1]).ConfigureAwait(false);
        this.TakeViews();
        await AcceptAsync(this[0], false).ConfigureAwait(false);
        await AcceptAsync(this[0], true).ConfigureAwait(false);
        await AcceptAsync(this[2], true).ConfigureAwait(false);
        Assert.That(this[0].TradeSession!.IsPending, Is.True);
        await AcceptAsync(this[1], false).ConfigureAwait(false);
        this.AssertFree();
        this.AssertViews(["trade accepted False"], []);
        Assert.That(await RequestAsync(this[1], this[0]).ConfigureAwait(false), Is.True);
    }

    /// <summary>Items and money change hands when both agree. All of it is stored then.</summary>
    [Test]
    public async Task TradeAsync()
    {
        var events = ItemEventRecorder.Register(this._world.PlugInManager);
        var (axe, bow) = (this.AddItem(0), this.AddItem(1));
        await this.OpenAsync().ConfigureAwait(false);
        this.AssertViews(["trade accepted True"], ["trade with A?", "trade accepted True"]);
        await OfferAsync(this[0], axe).ConfigureAwait(false);
        await OfferAsync(this[1], bow).ConfigureAwait(false);
        await OfferAsync(this[0], 200).ConfigureAwait(false);
        await OfferAsync(this[1], 50).ConfigureAwait(false);
        Assert.That((this[0].Money, this[0].TradingMoney, this[1].Money, this[1].TradingMoney), Is.EqualTo((300, 200, 450, 50)));
        this.AssertViews(
            ["trade button Red", "trade money set", "trade button Red", "trade for 50"],
            ["trade button Red", "trade for 200", "trade button Red", "trade money set"]);
        await PressAsync(this[0]).ConfigureAwait(false);
        await PressAsync(this[1]).ConfigureAwait(false);
        this.AssertFree();
        Assert.That((this[0].Money, this[1].Money), Is.EqualTo((350, 650)));
        Assert.That((this[0].Inventory!.Items.Single(), this[1].Inventory!.Items.Single()), Is.EqualTo((bow, axe)));
        Assert.That((this[0].SelectedCharacter!.Inventory!.Items.Single(), this[1].SelectedCharacter!.Inventory!.Items.Single()), Is.EqualTo((bow, axe)));
        this.AssertViews(["trade button Checked", "trade Success"], ["trade button Checked", "trade Success"]);
        Assert.That(this[0].TemporaryStorage!.Items.Concat(this[1].TemporaryStorage!.Items), Is.Empty);
        Assert.That(events.Log, Is.EquivalentTo(new[] { $"A gave B {axe.ItemSlot}, has it True, trades False", $"B gave A {bow.ItemSlot}, has it True, trades False" }));
    }

    /// <summary>A cancelled trade gives everything back, also what was gained meanwhile.</summary>
    /// <param name="how">How it ends.</param>
    [TestCase("cancel")]
    [TestCase("partner")]
    [TestCase("leave")]
    [TestCase("disconnect")]
    [TestCase("die")]
    public async Task CancelAsync(string how)
    {
        var axe = this.AddItem(0, 20);
        await this.OpenAsync().ConfigureAwait(false);
        await OfferAsync(this[0], axe).ConfigureAwait(false);
        await OfferAsync(this[0], 200).ConfigureAwait(false);
        await PressAsync(this[0]).ConfigureAwait(false);
        this[0].TryAddMoney(7);
        this.TakeViews();
        var inventory = this[0].SelectedCharacter!.Inventory!;
        switch (how)
        {
            case "cancel":
                await new TradeCancelAction().CancelTradeAsync(this[0]).ConfigureAwait(false);
                break;
            case "partner":
                await new TradeCancelAction().CancelTradeAsync(this[1]).ConfigureAwait(false);
                break;
            case "leave":
                await this[0].RemoveFromGameAsync().ConfigureAwait(false);
                break;
            case "disconnect":
                await this[0].DisconnectAsync().ConfigureAwait(false);
                break;
            default:
                await this[0].TakeHitAsync(new(new HitInfo(500, 0, default)), TestCombatant.Monster()).ConfigureAwait(false);
                break;
        }

        Assert.That(() => this[1].PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld).After(2000, 5));
        Assert.That(() => this[0].TradeSession ?? this[1].TradeSession, Is.Null.After(2000, 5));
        Assert.That((inventory.Money, inventory.Items.Single(), axe.ItemSlot, this[0].TradingMoney, this[1].Money), Is.EqualTo((507, axe, (byte)20, 0, 500)));
        Assert.That((this[1].BackupInventory, this[0].BackupInventory), Is.EqualTo(((BackupItemStorage?)null, (BackupItemStorage?)null)));
        Assert.That(this._all[1].Views.TakeLog, Has.One.EqualTo("trade Cancelled").After(2000, 20));
        if (how is "cancel" or "partner")
        {
            this.AssertFree();
            Assert.That(this[0].Inventory!.Items.Single(), Is.EqualTo(axe));
        }
    }

    /// <summary>An offer which changes needs a new agreement of both.</summary>
    [Test]
    public async Task ChangedOfferAsync()
    {
        await this.OpenAsync().ConfigureAwait(false);
        await OfferAsync(this[0], 200).ConfigureAwait(false);
        await PressAsync(this[1]).ConfigureAwait(false);
        await OfferAsync(this[0], 10).ConfigureAwait(false);
        Assert.That(this[1].PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeOpened));
        await PressAsync(this[0]).ConfigureAwait(false);
        Assert.That((this[0].PlayerState.CurrentState, this[0].Money, this[0].TradingMoney), Is.EqualTo((PlayerState.TradeButtonPressed, 490, 10)));
        await PressAsync(this[0], TradeButtonState.Red).ConfigureAwait(false);
        await PressAsync(this[0], TradeButtonState.Unchecked).ConfigureAwait(false);
        this._world.Clock.Advance(2000);
        await PressAsync(this[1]).ConfigureAwait(false);
        Assert.That(this[0].TradeSession, Is.Not.Null);
        await PressAsync(this[0]).ConfigureAwait(false);
        Assert.That((this[0].Money, this[1].Money), Is.EqualTo((490, 510)));
    }

    /// <summary>The new offer takes the place of the old one, and both have to agree again (TRADE-MONEY-001).</summary>
    [Test]
    public async Task MoneyAsync()
    {
        this._world.Configuration.MaximumInventoryMoney = 2_000_000_000;
        this[0].TryAddMoney(4_999_500);
        await this.OpenAsync().ConfigureAwait(false);
        await OfferAsync(this[0], 1_000_000).ConfigureAwait(false);
        await PressAsync(this[0]).ConfigureAwait(false);
        this.TakeViews();
        await OfferAsync(this[0], 3_500_000).ConfigureAwait(false);
        Assert.That((this[0].Money, this[0].TradingMoney), Is.EqualTo((1_500_000, 3_500_000)));
        Assert.That((this[0].PlayerState.CurrentState, this[1].PlayerState.CurrentState), Is.EqualTo((PlayerState.TradeOpened, PlayerState.TradeOpened)));
        Assert.That(() => this._all.Take(2).Select(x => x.Views.Lines.ToArray()).ToArray(), Is.EqualTo(new[] { new[] { "trade button Red", "money 1500000", "trade money set" }, new[] { "trade button Red", "trade for 3500000" } }).After(2000, 5));
        this._all.ForEach(x => x.Views.TakeLog());
    }

    /// <summary>The turns are always taken in the same order (TRADE-ATOMIC-COMMIT-001), also if one of the two is just changing something.</summary>
    /// <param name="isFirst">Whether the one whose turn is taken first is busy, or the other one.</param>
    /// <param name="isInside">Whether the last one agrees while changing stored data.</param>
    [Test]
    public async Task OrderOfTheTurnsAsync([Values] bool isFirst, [Values] bool isInside)
    {
        // Whoever has asked for the trade has the lower number.
        await this.OpenAsync().ConfigureAwait(false);
        var (busy, other) = isFirst ? (this[0], this[1]) : (this[1], this[0]);
        await PressAsync(this[0]).ConfigureAwait(false);
        var pressing = Task.CompletedTask;
        await busy.RunPersistenceExclusiveAsync(async () =>
        {
            using (ExecutionContext.SuppressFlow())
            {
                pressing = Task.Run(() => (isInside && isFirst ? this[1].RunPersistenceExclusiveAsync(() => PressAsync(this[1])) : PressAsync(this[1])).AsTask());
            }

            await Task.Delay(100).ConfigureAwait(false);
            var changing = other.RunPersistenceExclusiveAsync(() => default).AsTask();
            await Task.Delay(50).ConfigureAwait(false);
            Assert.That(changing.IsCompleted, Is.EqualTo(isFirst));
        }).AsTask().WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        await pressing.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        this.AssertFree();
    }

    /// <summary>Items don't keep the price which they had in the store of the other one. That's saved too. Without a trade they keep it.</summary>
    /// <param name="isSaved">Whether the trade can be saved.</param>
    [Test]
    public async Task PriceIsForgottenAsync([Values] bool isSaved)
    {
        var axe = this.AddItem(0);
        axe.StorePrice = 7;
        int? saved = 0;
        this._world.TradeSaver = new ObservedSaver(() => saved = axe.StorePrice, isSaved ? TradeSaveResult.Saved : TradeSaveResult.NotSaved);
        await this.OpenAsync().ConfigureAwait(false);
        await OfferAsync(this[0], axe).ConfigureAwait(false);
        await PressAsync(this[0]).ConfigureAwait(false);
        await PressAsync(this[1]).ConfigureAwait(false);
        this.AssertFree();
        Assert.That((this[isSaved ? 1 : 0].Inventory!.Items.Single(), saved, axe.StorePrice), Is.EqualTo(((Item)axe, (int?)null, isSaved ? null : (int?)7)));
    }

    /// <summary>Nobody offers more than there is, or more than the most which anybody can have.</summary>
    [Test]
    public async Task TooMuchMoneyAsync()
    {
        await OfferAsync(this[0], 1).ConfigureAwait(false);
        await RequestAsync(this[0], this[1]).ConfigureAwait(false);
        await OfferAsync(this[0], 1).ConfigureAwait(false);
        await AcceptAsync(this[1], true).ConfigureAwait(false);
        this.TakeViews();
        await OfferAsync(this[0], 501).ConfigureAwait(false);
        await OfferAsync(this[0], uint.MaxValue).ConfigureAwait(false);
        Assert.That((this[0].Money, this[0].TradingMoney), Is.EqualTo((500, 0)));
        this.AssertViews([], []);
    }

    /// <summary>If somebody would have too much money, or no place for the items, nobody loses anything.</summary>
    /// <param name="isMoney">Whether it's the money.</param>
    /// <param name="result">What is shown.</param>
    [TestCase(true, TradeResult.Cancelled)]
    [TestCase(false, TradeResult.FailedByFullInventory)]
    public async Task NoSpaceAsync(bool isMoney, TradeResult result)
    {
        var axe = this.AddItem(0);
        if (!isMoney)
        {
            for (byte slot = FirstSlot; slot < 76; slot++)
            {
                this.AddItem(1, slot);
            }
        }

        await this.OpenAsync().ConfigureAwait(false);
        await OfferAsync(this[0], axe).ConfigureAwait(false);
        await OfferAsync(this[0], isMoney ? 200u : 1).ConfigureAwait(false);
        await OfferAsync(this[1], 3).ConfigureAwait(false);
        if (isMoney)
        {
            this[1].TryAddMoney(400);
        }

        this.TakeViews();
        await PressAsync(this[0]).ConfigureAwait(false);
        await PressAsync(this[1]).ConfigureAwait(false);
        this.AssertFree();
        Assert.That((this[0].Money, this[0].Inventory!.Items.Single(), this[1].Money), Is.EqualTo((500, axe, isMoney ? 900 : 500)));
        Assert.That(this[1].Inventory!.Items, Has.Count.EqualTo(isMoney ? 0 : 64));
        Assert.That(this._all[0].Views.TakeLog, Has.One.EqualTo($"trade {result}").After(2000, 20));
    }

    /// <summary>If the result can't be saved, nothing has changed. If nobody knows whether it was saved, both leave without another save.</summary>
    /// <param name="result">What the database says.</param>
    [TestCase(TradeSaveResult.NotSaved)]
    [TestCase(TradeSaveResult.Unknown)]
    public async Task SaveFailsAsync(TradeSaveResult result)
    {
        this._world.TradeSaver = new FailingSaver(result);
        var axe = this.AddItem(0);
        await this.OpenAsync().ConfigureAwait(false);
        await OfferAsync(this[0], axe).ConfigureAwait(false);
        await OfferAsync(this[0], 200).ConfigureAwait(false);
        await OfferAsync(this[1], 50).ConfigureAwait(false);
        await PressAsync(this[0]).ConfigureAwait(false);
        await PressAsync(this[1]).ConfigureAwait(false);
        if (result == TradeSaveResult.NotSaved)
        {
            this.AssertFree();
            Assert.That((this[0].Money, this[0].Inventory!.Items.Single(), this[1].Money, this[1].Inventory!.Items.Count), Is.EqualTo((500, axe, 500, 0)));
        }
        else
        {
            Assert.That((this[0].SavesDisabled, this[1].SavesDisabled), Is.EqualTo((true, true)));
            Assert.That(() => this[0].PlayerState.CurrentState == PlayerState.Finished && this[1].PlayerState.CurrentState == PlayerState.Finished, Is.True.After(2000, 5));
        }
    }

    /// <summary>If nobody knows whether the exchange was saved, nothing is saved any more: not even by somebody who already waits for it.</summary>
    /// <param name="isError">Whether the saver throws an error, which doesn't tell what the database has kept.</param>
    [Test]
    public async Task NoSaveAfterUnknownResultAsync([Values] bool isError)
    {
        var saver = new WaitingSaver();
        this._world.TradeSaver = saver;
        await this.OpenAsync().ConfigureAwait(false);
        await OfferAsync(this[0], 200).ConfigureAwait(false);
        await PressAsync(this[0]).ConfigureAwait(false);
        var pressing = Task.Run(() => PressAsync(this[1]).AsTask());
        await saver.Saving.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        var waiting = this._all.Take(2).Select(x => Task.Run(() => x.Player.RunPersistenceExclusiveAsync(() => ValueTask.FromResult(x.Player.SavesDisabled)).AsTask())).ToList();
        await Task.Delay(50).ConfigureAwait(false);
        if (isError)
        {
            saver.Answer.SetException(new TimeoutException("Test"));
        }
        else
        {
            saver.Answer.SetResult(TradeSaveResult.Unknown);
        }

        Assert.That(await Task.WhenAll(waiting).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false), Is.EqualTo(new[] { true, true }));
        await pressing.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        Assert.That(() => this[0].PlayerState.CurrentState == PlayerState.Finished && this[1].PlayerState.CurrentState == PlayerState.Finished, Is.True.After(2000, 5));
        Assert.That(this._world.Logger.Errors, Has.Count.EqualTo(isError ? 1 : 0));
        this._world.Logger.Errors.Clear();
    }

    /// <summary>Who dies while the exchange is saved, and is brought away, still gets back the offer if it wasn't saved.</summary>
    [Test]
    public async Task WarpOfADeadPlayerWhileSavedAsync()
    {
        var saver = new WaitingSaver();
        this._world.TradeSaver = saver;
        var axe = this.AddItem(0);
        await this.OpenAsync().ConfigureAwait(false);
        await OfferAsync(this[0], axe).ConfigureAwait(false);
        await OfferAsync(this[0], 200).ConfigureAwait(false);
        await PressAsync(this[0]).ConfigureAwait(false);
        var pressing = Task.Run(() => PressAsync(this[1]).AsTask());
        await saver.Saving.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        await this[0].TakeHitAsync(new(new HitInfo(500, 0, default)), TestCombatant.Monster()).ConfigureAwait(false);
        Assert.That(() => this[0].PlayerState.CurrentState, Is.EqualTo(PlayerState.Dead).After(2000, 5));
        Assert.That(await this[0].WarpToAsync(PlayerWorld.Gate(this._world.SecondMap, 20, 20, 20, 20)).ConfigureAwait(false), Is.True);
        saver.Answer.SetResult(TradeSaveResult.NotSaved);
        await pressing.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        Assert.That(() => this[0].TradeSession, Is.Null.After(2000, 5));
        Assert.That((this[0].Money, this[0].Inventory!.Items.Single(), this[1].Money, this[0].BackupInventory is null), Is.EqualTo((500, axe, 500, true)));
    }

    /// <summary>Verifies both orderings of warp and trade save: consistent location when warping during a save and after a warp completes.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WarpOfADeadPlayerAndTradeSaveStayConsistentInBothOrdersAsync()
    {
        var saver = new WaitingSaver();
        this._world.TradeSaver = saver;
        var axe = this.AddItem(0);
        await this.OpenAsync().ConfigureAwait(false);
        await OfferAsync(this[0], axe).ConfigureAwait(false);
        await PressAsync(this[0]).ConfigureAwait(false);

        // Order 1: warp while the trade save holds the persistence turn.
        var pressing = Task.Run(() => PressAsync(this[1]).AsTask());
        await saver.Saving.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        await this[0].TakeHitAsync(new(new HitInfo(500, 0, default)), TestCombatant.Monster()).ConfigureAwait(false);
        Assert.That(() => this[0].PlayerState.CurrentState, Is.EqualTo(PlayerState.Dead).After(2000, 5));
        Assert.That(await this[0].WarpToAsync(PlayerWorld.Gate(this._world.SecondMap, 20, 20, 20, 20)).ConfigureAwait(false), Is.True);
        saver.Answer.SetResult(TradeSaveResult.NotSaved);
        await pressing.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        Assert.That(() => this[0].TradeSession, Is.Null.After(2000, 5));

        // Order 2: trade save runs after warp completed -> WritePlace commits the full post-warp destination atomically.
        await this[0].ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That(await this[0].SaveProgressAsync().ConfigureAwait(false), Is.True);
        var character = this[0].SelectedCharacter!;
        Assert.Multiple(() =>
        {
            Assert.That(character.CurrentMap, Is.SameAs(this._world.SecondMap.Definition));
            Assert.That((character.PositionX, character.PositionY), Is.EqualTo((this[0].Position.X, this[0].Position.Y)));
            Assert.That((character.PositionX, character.PositionY), Is.EqualTo((20, 20)));
        });
    }

    /// <summary>Both are saved before the trade opens, and each end is counted.</summary>
    [Test]
    public async Task SavedBeforeAndCountedAsync()
    {
        var counted = new List<string>();
        using var listener = new System.Diagnostics.Metrics.MeterListener();
        listener.InstrumentPublished = (instrument, owner) =>
        {
            if (instrument.Meter.Name == "HNMO.GameLogic.PlayerActions.Trade")
            {
                owner.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<int>((instrument, value, _, _) => counted.Add($"{instrument.Name} {value}"));
        listener.Start();
        var context = System.Reflection.DispatchProxy.Create<HNMO.Persistence.IPlayerContext, PlayerPersistenceTests.SavingContext>();
        var state = (PlayerPersistenceTests.SavingContext)(object)context;
        state.IsSaved = true;
        var provider = System.Reflection.DispatchProxy.Create<HNMO.Persistence.IPersistenceContextProvider, PlayerPersistenceTests.OneContextProvider>();
        ((PlayerPersistenceTests.OneContextProvider)(object)provider).Context = context;
        this._world.PersistenceContextProvider = provider;
        this._all.Add(await this._world.EnterAsync(this._world.Character()).ConfigureAwait(false));
        this._all.Add(await this._world.EnterAsync(this._world.Character()).ConfigureAwait(false));
        await RequestAsync(this[3], this[4]).ConfigureAwait(false);
        Assert.That(state.Saves, Is.Zero);
        await AcceptAsync(this[4], true).ConfigureAwait(false);
        Assert.That((state.Saves, this[3].PlayerState.CurrentState), Is.EqualTo((2, PlayerState.TradeOpened)));
        await new TradeCancelAction().CancelTradeAsync(this[3]).ConfigureAwait(false);
        Assert.That(counted, Is.EqualTo(new[] { "CancelledTradesCount 1" }));
        await this.OpenAsync().ConfigureAwait(false);
        await PressAsync(this[0]).ConfigureAwait(false);
        await PressAsync(this[1]).ConfigureAwait(false);
        Assert.That(counted, Is.EqualTo(new[] { "CancelledTradesCount 1", "FinishedTradesCount 1" }));
    }

    /// <summary>Money which is offered after the exchange, but before the end, isn't lost.</summary>
    [Test]
    public async Task LateOfferAsync()
    {
        var offering = new TaskCompletionSource();
        this._world.TradeSaver = new ObservedSaver(() => ThreadPool.UnsafeQueueUserWorkItem(_ => _ = OfferLateAsync(), null));
        await this.OpenAsync().ConfigureAwait(false);
        await PressAsync(this[0]).ConfigureAwait(false);
        await PressAsync(this[1]).ConfigureAwait(false);
        await offering.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        this.AssertFree();
        Assert.That((this[0].Money, this[1].Money), Is.EqualTo((500, 500)));

        async Task OfferLateAsync()
        {
            await OfferAsync(this[0], 84).ConfigureAwait(false);
            offering.SetResult();
        }
    }

    /// <summary>If two players ask each other at the same moment, one of them succeeds.</summary>
    [Test]
    public async Task RequestEachOtherAsync()
    {
        for (var i = 0; i < 300; i++)
        {
            using var barrier = new Barrier(2);
            var results = await Task.WhenAll(new[] { (0, 1), (1, 0) }.Select(x => Task.Run(() =>
            {
                barrier.SignalAndWait();
                return RequestAsync(this[x.Item1], this[x.Item2]).AsTask();
            }))).ConfigureAwait(false);
            Assert.That(results.Count(x => x), Is.EqualTo(1), $"Round {i}");
            await new TradeCancelAction().CancelTradeAsync(this[0]).ConfigureAwait(false);
            this.AssertFree();
        }
    }

    /// <summary>Nobody stays in a trade with somebody who leaves while it's asked.</summary>
    [Test]
    public async Task LeavesAtTheRequestAsync()
    {
        var leaving = ValueTask.CompletedTask;
        this[1].PlayerState.StateChanged += (_, e) => leaving = e.Current == PlayerState.TradeRequested ? this[1].DisconnectAsync() : leaving;
        Assert.That(await RequestAsync(this[0], this[1]).ConfigureAwait(false), Is.False);
        await leaving.ConfigureAwait(false);
        Assert.That((this[0].PlayerState.CurrentState, this[0].TradeSession, this[1].TradeSession), Is.EqualTo((PlayerState.EnteredWorld, (TradeSession?)null, (TradeSession?)null)));
    }

    /// <summary>If the asking player isn't ready for the trade any more, a yes ends it for both.</summary>
    [Test]
    public async Task AcceptedTooLateAsync()
    {
        await RequestAsync(this[0], this[1]).ConfigureAwait(false);
        await this[0].PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        await AcceptAsync(this[1], true).ConfigureAwait(false);
        this.AssertFree();
    }

    /// <summary>
    /// The asking player cancels in one packet while the other one accepts in another. Neither waits for the other forever, and the next
    /// trade of the one who has cancelled isn't disturbed.
    /// </summary>
    [Test]
    public async Task CancelledWhileAcceptedAsync()
    {
        await RequestAsync(this[0], this[1]).ConfigureAwait(false);
        var session = this[0].TradeSession!;
        Task accepting = null!;
        await this[0].HandlePacketExclusiveAsync(async () =>
        {
            using (ExecutionContext.SuppressFlow())
            {
                accepting = Task.Run(() => this[1].HandlePacketExclusiveAsync(() => AcceptAsync(this[1], true)).AsTask());
            }

            Assert.That(() => session.IsPending, Is.False.After(10000, 5));
            await Task.Yield();
            await new TradeCancelAction().CancelTradeAsync(this[0]).ConfigureAwait(false);
            Assert.That(await RequestAsync(this[0], this[2]).ConfigureAwait(false), Is.True);
        }).AsTask().WaitAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(false);
        await accepting.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        Assert.That(() => this[1].PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld).After(2000, 5));
        Assert.That((this[1].TradeSession, this[0].TradingPartner, this[0].BackupInventory), Is.EqualTo(((TradeSession?)null, this[2], (BackupItemStorage?)null)));
    }

    /// <summary>Who cancels while the exchange is saved comes too late. Both are told that it succeeded, and only that.</summary>
    [Test]
    public async Task CancelledWhileSavedAsync()
    {
        var cancelling = Task.CompletedTask;
        this._world.TradeSaver = new ObservedSaver(() => cancelling = Task.Run(() => new TradeCancelAction().CancelTradeAsync(this[1]).AsTask()));
        await this.OpenAsync().ConfigureAwait(false);
        await OfferAsync(this[0], 100).ConfigureAwait(false);
        await PressAsync(this[0]).ConfigureAwait(false);
        this.TakeViews();
        await PressAsync(this[1]).ConfigureAwait(false);
        await cancelling.ConfigureAwait(false);
        this.AssertFree();
        Assert.That(() => this[0].Money == 400 && this[1].Money == 600, Is.True);
        foreach (var (_, views) in this._all.Take(2))
        {
            Assert.That(() => views.Lines.Where(x => x.StartsWith("trade", StringComparison.Ordinal) && !x.Contains("button", StringComparison.Ordinal)).ToArray(), Is.EqualTo(new[] { $"trade {TradeResult.Success}" }).After(2000, 5));
            views.TakeLog();
        }
    }

    /// <summary>Somebody takes the agreement back and cancels while the exchange waits for its turn. The cancellation isn't forgotten.</summary>
    [Test]
    public async Task CancelledBeforeTheExchangeAsync()
    {
        await this.OpenAsync().ConfigureAwait(false);
        await PressAsync(this[0]).ConfigureAwait(false);
        Task pressing = null!;
        await this[0].HandlePacketExclusiveAsync(async () =>
        {
            using (ExecutionContext.SuppressFlow())
            {
                pressing = Task.Run(() => PressAsync(this[1]).AsTask());
            }

            Assert.That(() => this[1].PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeButtonPressed).After(10000, 5));
            await Task.Yield();
            await PressAsync(this[0], TradeButtonState.Unchecked).ConfigureAwait(false);
            await new TradeCancelAction().CancelTradeAsync(this[0]).ConfigureAwait(false);
        }).ConfigureAwait(false);
        await pressing.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        this.AssertFree();
    }

    /// <summary>With somebody who isn't saved any more, nothing is exchanged.</summary>
    [Test]
    public async Task PartnerIsNotSavedAsync()
    {
        this._world.TradeSaver = new FailingSaver(TradeSaveResult.Saved);
        await this.OpenAsync().ConfigureAwait(false);
        await OfferAsync(this[0], 100).ConfigureAwait(false);
        await PressAsync(this[0]).ConfigureAwait(false);
        var pressing = ValueTask.CompletedTask;
        this[0].PlayerState.StateChanging += (_, e) => pressing = e.Next == PlayerState.Disconnected ? PressAsync(this[1]) : pressing;
        await this[0].DisconnectWithoutSaveAsync().ConfigureAwait(false);
        await pressing.ConfigureAwait(false);
        Assert.That(() => (this[1].PlayerState.CurrentState, this[1].Money), Is.EqualTo((PlayerState.EnteredWorld, 500)).After(2000, 5));
    }

    /// <summary>Items which were left from an earlier craft go back to the bag, before the place is used for the trade.</summary>
    [Test]
    public async Task EarlierItemsAsync()
    {
        var axe = this.AddItem(0);
        await this[0].Inventory!.RemoveItemAsync(axe).ConfigureAwait(false);
        await this[0].TemporaryStorage!.AddItemAsync(axe).ConfigureAwait(false);
        await this.OpenAsync().ConfigureAwait(false);
        Assert.That((this[0].TemporaryStorage!.Items.Count, this[0].Inventory!.Items.Single()), Is.EqualTo((0, axe)));
    }

    /// <summary>Whatever two players do at the same time, nothing is lost or doubled, and nobody waits forever.</summary>
    /// <param name="seed">The seed of the random actions.</param>
    [Test]
    public async Task ManyAtOnceAsync([Range(1, 25)] int seed)
    {
        var axe = this.AddItem(0);
        await this.OpenAsync().ConfigureAwait(false);
        await OfferAsync(this[0], axe).ConfigureAwait(false);
        await OfferAsync(this[0], 100).ConfigureAwait(false);
        var random = new Random(seed);
        var seeds = new[] { random.Next(), random.Next() };
        await Task.WhenAll(Enumerable.Range(0, 2).Select(x => Task.Run(() => this.ActAsync(this[x], new Random(seeds[x]))))).WaitAsync(TimeSpan.FromSeconds(20)).ConfigureAwait(false);
        await new TradeCancelAction().CancelTradeAsync(this[0]).ConfigureAwait(false);
        Assert.That(() => this[0].TradeSession ?? this[1].TradeSession, Is.Null.After(5000, 5));
        var stored = this._all.Take(2).SelectMany(x => x.Player.SelectedCharacter!.Inventory!.Items).ToList();
        Assert.That(stored, Is.EqualTo(new[] { axe }));
        Assert.That(this[0].Money + this[1].Money, Is.EqualTo(1000));
        Assert.That(() => (this[0].PlayerState.CurrentState, this[1].PlayerState.CurrentState), Is.EqualTo((PlayerState.EnteredWorld, PlayerState.EnteredWorld)).After(5000, 5));
    }

    private Player this[int index] => this._all[index].Player;

    private static ValueTask<bool> RequestAsync(Player from, Player to) => new TradeRequestAction().RequestTradeAsync(from, to);

    private static ValueTask AcceptAsync(Player player, bool accept) => new TradeAcceptAction().HandleTradeAcceptAsync(player, accept);

    private static ValueTask PressAsync(Player player, TradeButtonState state = TradeButtonState.Checked) => new TradeButtonAction().TradeButtonChangedAsync(player, state);

    private static ValueTask OfferAsync(Player player, uint money) => new TradeMoneyAction().TradeMoneyAsync(player, money);

    private static async ValueTask OfferAsync(Player player, Item item)
    {
        Assert.That(await player.Inventory!.RemoveItemAsync(item).ConfigureAwait(false), Is.True);
        Assert.That(await player.TemporaryStorage!.AddItemAsync(item).ConfigureAwait(false), Is.True);
    }

    private async Task ActAsync(Player player, Random random)
    {
        for (var i = 0; i < 12; i++)
        {
            switch (random.Next(12))
            {
                case < 4:
                    await PressAsync(player).ConfigureAwait(false);
                    break;
                case < 6:
                    await OfferAsync(player, (uint)random.Next(200)).ConfigureAwait(false);
                    break;
                case 6:
                    await PressAsync(player, TradeButtonState.Unchecked).ConfigureAwait(false);
                    break;
                case 7:
                    await new TradeCancelAction().CancelTradeAsync(player).ConfigureAwait(false);
                    break;
                case 8:
                    await player.RunPersistenceExclusiveAsync(() => new TradeCancelAction().CancelTradeAsync(player)).ConfigureAwait(false);
                    break;
                case 9:
                    await RequestAsync(player, player == this[0] ? this[1] : this[0]).ConfigureAwait(false);
                    break;
                default:
                    await AcceptAsync(player, true).ConfigureAwait(false);
                    break;
            }
        }
    }

    private async Task OpenAsync()
    {
        this.TakeViews();
        await RequestAsync(this[0], this[1]).ConfigureAwait(false);
        await AcceptAsync(this[1], true).ConfigureAwait(false);
        Assert.That((this[0].PlayerState.CurrentState, this[1].PlayerState.CurrentState), Is.EqualTo((PlayerState.TradeOpened, PlayerState.TradeOpened)));
    }

    private Model.Item AddItem(int owner, byte slot = FirstSlot)
    {
        var definition = ModelBuilder.Definition();
        definition.Width = definition.Height = 1;
        var item = ModelBuilder.Item(definition);
        Assert.That(this[owner].Inventory!.AddItemAsync(slot, item).AsTask().IsCompletedSuccessfully, Is.True);
        return item;
    }

    private void AssertFree()
    {
        foreach (var (player, _) in this._all.Take(2))
        {
            Assert.That(() => player.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld).After(2000, 5));
            Assert.That((player.TradeSession, player.TradingPartner, player.BackupInventory, player.TradingMoney), Is.EqualTo(((TradeSession?)null, (ITrader?)null, (BackupItemStorage?)null, 0)));
        }
    }

    private void TakeViews()
    {
        Thread.Sleep(30);
        this._all.ForEach(x => x.Views.TakeLog());
    }

    private void AssertViews(params string[][] expected)
    {
        Assert.That(() => this._all.Take(2).Select(x => x.Views.Lines.Where(entry => entry.StartsWith("trade", StringComparison.Ordinal)).ToArray()).ToArray(), Is.EqualTo(expected).After(2000, 5));
        this._all.ForEach(x => x.Views.TakeLog());
    }

    /// <summary>Saves, but gives somebody else the time to wait for the turn of a player.</summary>
    private sealed class ObservedSaver(Action onSave, TradeSaveResult result = TradeSaveResult.Saved) : ITradeSaver
    {
        public async ValueTask<TradeSaveResult> SaveAsync(Player first, Player second, IReadOnlyCollection<Item> toFirst, IReadOnlyCollection<Item> toSecond)
        {
            onSave();
            await Task.Delay(100).ConfigureAwait(false);
            return result;
        }
    }

    private sealed class FailingSaver(TradeSaveResult result) : ITradeSaver
    {
        public ValueTask<TradeSaveResult> SaveAsync(Player first, Player second, IReadOnlyCollection<Item> toFirst, IReadOnlyCollection<Item> toSecond) => new(result);
    }
}
