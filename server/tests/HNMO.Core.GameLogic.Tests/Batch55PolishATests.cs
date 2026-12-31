// <copyright file="Batch55PolishATests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Seasons;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views.Trade;
using HNMO.Persistence;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Deterministic regression tests for Batch #55 polish Track P1 (Notes 3 and 5).</summary>
[TestFixture]
[NonParallelizable]
internal sealed class Batch55PolishATests
{
    private ISharedAccountStore? _previousStore;

    /// <summary>Captures shared store before each test.</summary>
    [SetUp]
    public void SetUp() => this._previousStore = SharedAccountStore.Current;

    /// <summary>Restores shared store after each test.</summary>
    [TearDown]
    public void TearDown() => SharedAccountStore.Current = this._previousStore;

    /// <summary>
    /// Note 3: In a real trade flow, unsaved shared coin changes on one player refuse the trade commit and send
    /// localized EN/VI <see cref="PlayerMessage.SharedCoinsMustSyncBeforeTrade"/> ONLY to that player.
    /// </summary>
    /// <param name="language">The language code (<c>en</c> or <c>vi</c>).</param>
    /// <returns>The task.</returns>
    [TestCase("en")]
    [TestCase("vi")]
    public async Task Note3_RealTradeRefusesUnsavedCoinsAndNotifiesOnlyConcernedPlayerAsync(string language)
    {
        var world = new PlayerWorld();
        var store = new InMemorySharedAccountStore();

        var (first, views1) = await world.EnterAsync(CreateNamedCharacter(world, "TraderA")).ConfigureAwait(false);
        var (second, views2) = await world.EnterAsync(CreateNamedCharacter(world, "TraderB")).ConfigureAwait(false);
        await using var d1 = first.ConfigureAwait(false);
        await using var d2 = second.ConfigureAwait(false);

        SharedAccountStore.Current = store;
        first.Account!.LoginName = "trader_a";
        first.Account.LanguageIsoCode = language;
        first.Account = first.Account;
        first.Account.WCoinC = 100;
        SharedCoinCoordinator.SetBaseline(first.Account, new CoinBalances(100, 0, 0));
        store.UpsertAccount(new SharedAccount("trader_a", "h", "s", "a@x.io", AccountState.Normal, language, null, new CoinBalances(100, 0, 0)));

        second.Account!.LoginName = "trader_b";
        second.Account.LanguageIsoCode = language;
        second.Account = second.Account;
        second.Account.WCoinC = 200;
        SharedCoinCoordinator.SetBaseline(second.Account, new CoinBalances(200, 0, 0));
        store.UpsertAccount(new SharedAccount("trader_b", "h", "s", "b@x.io", AccountState.Normal, language, null, new CoinBalances(200, 0, 0)));

        var def = CreateSimpleItemDef(14, 13, "Jewel of Bless");
        var offered = new Model.Item { Id = Guid.NewGuid(), ItemSlot = 12, Durability = 1, Definition = def };
        Assert.That(await first.Inventory!.AddItemAsync(12, offered).ConfigureAwait(false), Is.True);

        // Open real trade session and offer item.
        Assert.That(await new TradeRequestAction().RequestTradeAsync(first, second).ConfigureAwait(false), Is.True);
        await new TradeAcceptAction().HandleTradeAcceptAsync(second, true).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(first, 12, Storages.Inventory, 0, Storages.Trade).ConfigureAwait(false);

        // Mutate player 1's shared coins without saving -> only player 1 should be notified when trade tries to commit.
        first.Account.WCoinC = 250;
        views1.TakeLog();
        views2.TakeLog();

        var button = new TradeButtonAction();
        await button.TradeButtonChangedAsync(first, TradeButtonState.Checked).ConfigureAwait(false);
        await button.TradeButtonChangedAsync(second, TradeButtonState.Checked).ConfigureAwait(false);

        var log1 = views1.TakeLog();
        var log2 = views2.TakeLog();
        var expectedFragment = language == "vi" ? "xu dùng chung" : "shared coins";

        Assert.Multiple(() =>
        {
            Assert.That(log1.Any(x => x.Contains(expectedFragment, StringComparison.OrdinalIgnoreCase)), Is.True, string.Join(" | ", log1));
            Assert.That(log2.Any(x => x.Contains(expectedFragment, StringComparison.OrdinalIgnoreCase)), Is.False, string.Join(" | ", log2));
            Assert.That(second.Inventory!.Items, Does.Not.Contain(offered));
        });
    }

    /// <summary>
    /// Note 3: Coin changes made to a named account before its starting balance is loaded (with shared store active)
    /// must NOT become the starting baseline during <c>Player.Load</c>.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Note3_PreLoadCoinChangesDoNotBecomeBaselineAsync()
    {
        var world = new PlayerWorld();
        var store = new InMemorySharedAccountStore();
        SharedAccountStore.Current = store;

        var character = CreateNamedCharacter(world, "PreLoadHero");
        var account = new Model.Account
        {
            Id = Guid.NewGuid(),
            LoginName = "preload_dirty",
            LanguageIsoCode = "en",
            WCoinC = 777, // Mutated before baseline is loaded via LoginAction.
        };
        account.Characters.Add(character);
        store.UpsertAccount(new SharedAccount("preload_dirty", "h", "s", "p@x.io", AccountState.Normal, "en", null, new CoinBalances(100, 0, 0)));

        var views = new PlayerViews();
        var player = new Player(world, views, world.Random) { Account = account };
        views.Player = player;
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        Assert.That(await player.EnterWorldAsync(character).ConfigureAwait(false), Is.True);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        await using var dp = player.ConfigureAwait(false);

        var localSaves = 0;
        var saveResult = await SharedCoins.Instance.SaveAsync(player, () =>
        {
            localSaves++;
            return new(true);
        }).ConfigureAwait(false);
        var progressResult = await player.SaveProgressAsync().ConfigureAwait(false);
        var stored = await store.FindAsync("preload_dirty").ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(saveResult, Is.False);
            Assert.That(progressResult, Is.False);
            Assert.That(localSaves, Is.Zero);
            Assert.That(stored!.Coins.WCoinC, Is.EqualTo(100));
        });
        world.Logger.Errors.Clear();
    }

    /// <summary>
    /// Note 5: Warping with a completely full bag and an item in crafting temporary storage keeps the item with
    /// <see cref="StorageLayout.NoSlot"/> (no item lost), closes the client NPC dialog, and arrives cleanly in <see cref="PlayerState.EnteredWorld"/>.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Note5_WarpWithFullBagAndTempItemQueuesNoSlotAndClosesDialogAsync()
    {
        var world = new PlayerWorld();
        world.Configuration.Maps.Add(world.SecondMap.Definition);
        var (player, views) = await world.EnterAsync(CreateNamedCharacter(world, "FullBagWarp")).ConfigureAwait(false);
        await using var dp = player.ConfigureAwait(false);

        var def = CreateSimpleItemDef(14, 13, "Jewel of Bless");
        var tempItem = new Model.Item { Id = Guid.NewGuid(), ItemSlot = 12, Durability = 1, Definition = def };
        Assert.That(await player.Inventory!.AddItemAsync(12, tempItem).ConfigureAwait(false), Is.True);

        // Open crafting dialog and move item from slot 12 to temporary storage.
        var npcDef = new Model.MonsterDefinition { Id = Guid.NewGuid(), Number = 368, NpcWindow = NpcWindow.ElphisRefinery };
        var npc = new NonPlayerCharacter(new Model.MonsterSpawnArea { Id = Guid.NewGuid(), MonsterDefinition = npcDef }, npcDef, world.FirstMap)
        {
            Position = player.Position,
        };
        await world.FirstMap.AddAsync(npc).ConfigureAwait(false);
        await new TalkNpcAction().TalkToNpcAsync(player, npc).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(player, 12, Storages.Inventory, 0, Storages.ChaosMachine).ConfigureAwait(false);

        // Fill every remaining inventory slot including slot 12.
        for (byte slot = 12; slot < 76; slot++)
        {
            var filler = new Model.Item { Id = Guid.NewGuid(), ItemSlot = slot, Durability = 1, Definition = def };
            Assert.That(await player.Inventory.AddItemAsync(slot, filler).ConfigureAwait(false), Is.True);
        }

        views.TakeLog();
        Assert.That(await player.WarpToAsync(PlayerWorld.Gate(world.SecondMap, 10, 10, 10, 10)).ConfigureAwait(false), Is.True);
        var warpLog = views.TakeLog();
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.OpenedNpc, Is.Null);
            Assert.That(warpLog, Has.Some.EqualTo("closed 368"));
            Assert.That(player.TemporaryStorage!.Items, Is.Empty);
            Assert.That(player.SelectedCharacter!.Inventory!.Items, Does.Contain(tempItem));
            Assert.That(tempItem.ItemSlot, Is.EqualTo(StorageLayout.NoSlot));
            Assert.That(player.CurrentMap, Is.SameAs(world.SecondMap));
            Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
        });
    }

    /// <summary>
    /// Note 5: Warping during an open trade keeps the <see cref="TradeSession"/>, trade backup, and offered item intact,
    /// arrives on the destination map, and checks the player's state cleanly afterwards.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Note5_WarpDuringOpenTradePreservesTradeSessionAndChecksStateAsync()
    {
        var world = new PlayerWorld();
        world.Configuration.Maps.Add(world.SecondMap.Definition);
        var (first, _) = await world.EnterAsync(CreateNamedCharacter(world, "TradeWarpA")).ConfigureAwait(false);
        var (second, _) = await world.EnterAsync(CreateNamedCharacter(world, "TradeWarpB")).ConfigureAwait(false);
        await using var d1 = first.ConfigureAwait(false);
        await using var d2 = second.ConfigureAwait(false);

        var def = CreateSimpleItemDef(14, 13, "Jewel of Bless");
        var offered = new Model.Item { Id = Guid.NewGuid(), ItemSlot = 12, Durability = 1, Definition = def };
        Assert.That(await first.Inventory!.AddItemAsync(12, offered).ConfigureAwait(false), Is.True);

        Assert.That(await new TradeRequestAction().RequestTradeAsync(first, second).ConfigureAwait(false), Is.True);
        await new TradeAcceptAction().HandleTradeAcceptAsync(second, true).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(first, 12, Storages.Inventory, 0, Storages.Trade).ConfigureAwait(false);

        var sessionBefore = first.TradeSession;
        var backupBefore = first.BackupInventory;
        var warped = await first.WarpToAsync(PlayerWorld.Gate(world.SecondMap, 10, 10, 10, 10)).ConfigureAwait(false);
        await first.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(warped, Is.False);
            Assert.That(first.TradeSession, Is.Not.Null.And.SameAs(sessionBefore));
            Assert.That(second.TradeSession, Is.SameAs(sessionBefore));
            Assert.That(first.BackupInventory, Is.Not.Null.And.SameAs(backupBefore));
            Assert.That(first.TemporaryStorage!.Items, Does.Contain(offered));
            Assert.That(first.CurrentMap, Is.SameAs(world.FirstMap));
            Assert.That(first.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeOpened));
        });
    }

    private static Model.ItemDefinition CreateSimpleItemDef(byte group, short number, string name)
        => new() { Id = Guid.NewGuid(), Group = group, Number = number, Name = name, Durability = 1, Width = 1, Height = 1 };

    private static Character CreateNamedCharacter(PlayerWorld world, string name)
    {
        var character = world.Character();
        character.Name = name;
        return character;
    }
}
