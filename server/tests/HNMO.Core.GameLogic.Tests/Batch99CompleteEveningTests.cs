// <copyright file="Batch99CompleteEveningTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views.Trade;
using HNMO.Pathfinding;
using HNMO.Persistence.InMemory;
using Model = HNMO.Persistence.BasicModel;

/// <summary>
/// Batch 99: single no-PostgreSQL end-to-end test covering one complete evening on Core:
/// start -> sign in -> walk -> fight -> drop/pick up -> player-to-player trade -> sign out -> restart with state kept.
/// </summary>
[TestFixture]
internal sealed class Batch99CompleteEveningTests
{
    private const byte FirstBagSlot = 12;
    private const byte SecondBagSlot = 13;

    /// <summary>Runs all eight steps of a complete evening across a simulated restart using in-memory persistence.</summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task CompleteEveningPreservesStateAcrossRestartAsync()
    {
        var store = new InMemoryPersistenceContextProvider();

        // 1. Start the world.
        var world = new PlayerWorld { PersistenceContextProvider = store };
        world.Configuration.MaximumInventoryMoney = 2_000_000_000;
        world.StoredValues.Add((Stats.MaximumHealth, 100f));

        var swordDef = ModelBuilder.Definition();
        swordDef.Group = 0;
        swordDef.Number = 0;
        swordDef.Width = swordDef.Height = 1;
        swordDef.DropLevel = 1;

        var jewelDef = ModelBuilder.Definition();
        jewelDef.Group = 14;
        jewelDef.Number = 13;
        jewelDef.Width = jewelDef.Height = 1;
        jewelDef.DropLevel = 1;

        Guid aliceCharId;
        Guid bobCharId;
        Point aliceWalkedPos;
        long aliceXp;
        int aliceZenAfterEvening;
        int bobZenAfterEvening;

        // 2. Sign in both players and persist their accounts/characters into the shared in-memory store.
        var (alice, aliceViews) = await world.LogInAsync().ConfigureAwait(false);
        var (bob, _) = await world.LogInAsync().ConfigureAwait(false);

        using (var initCtx = store.CreateNewPlayerContext(world.Configuration))
        {
            var aliceAcc = initCtx.CreateNew<Model.Account>();
            aliceAcc.LoginName = "alice_b99";
            var aliceChar = world.Character(100, 100);
            aliceChar.Name = "Alice";
            aliceChar.Inventory!.Money = 500;
            aliceAcc.Characters.Add(aliceChar);
            aliceCharId = aliceChar.Id;

            var bobAcc = initCtx.CreateNew<Model.Account>();
            bobAcc.LoginName = "bob_b99";
            var bobChar = world.Character(102, 100);
            bobChar.Name = "Bob";
            bobChar.Inventory!.Money = 500;
            bobAcc.Characters.Add(bobChar);
            bobCharId = bobChar.Id;

            await initCtx.SaveChangesAsync().ConfigureAwait(false);
            alice.Account = aliceAcc;
            bob.Account = bobAcc;

            Assert.That(await alice.EnterWorldAsync(aliceChar).ConfigureAwait(false), Is.True);
            Assert.That(await bob.EnterWorldAsync(bobChar).ConfigureAwait(false), Is.True);
        }

        // Seed Alice with a jewel to drop/pick up and a sword to trade to Bob.
        var jewel = ModelBuilder.Item(jewelDef);
        var sword = ModelBuilder.Item(swordDef);
        Assert.That(await alice.Inventory!.AddItemAsync(FirstBagSlot, jewel).ConfigureAwait(false), Is.True);
        Assert.That(await alice.Inventory.AddItemAsync(SecondBagSlot, sword).ConfigureAwait(false), Is.True);

        // 3. Walk Alice to a nearby walkable tile.
        aliceWalkedPos = new Point(101, 100);
        await alice.MoveAsync(aliceWalkedPos).ConfigureAwait(false);
        Assert.That(alice.Position, Is.EqualTo(aliceWalkedPos));

        // 4. Fight: spawn a real Monster on Alice's map, kill it, and earn XP.
        var monsterDef = new Model.MonsterDefinition
        {
            Id = Guid.NewGuid(),
            Number = 9099,
            Designation = "EveningGoblin",
            MoveRange = 3,
            AttackRange = 1,
            ViewRange = 5,
            MoveDelay = TimeSpan.FromSeconds(1),
            AttackDelay = TimeSpan.FromSeconds(1),
            RespawnDelay = TimeSpan.FromHours(1),
            ObjectKind = NpcObjectKind.Monster,
        };
        monsterDef.Attributes.Add(new Model.MonsterAttribute { AttributeDefinition = Stats.Level, Value = 1 });
        monsterDef.Attributes.Add(new Model.MonsterAttribute { AttributeDefinition = Stats.MaximumHealth, Value = 50 });
        var spawnArea = new Model.MonsterSpawnArea { X1 = aliceWalkedPos.X, X2 = aliceWalkedPos.X, Y1 = aliceWalkedPos.Y, Y2 = aliceWalkedPos.Y };
        using var monster = new Monster(spawnArea, monsterDef, alice.CurrentMap!, RealmKind.SeasonSix, m => new BasicMonsterIntelligence(m), clock: world.Clock);
        await monster.SpawnAsync().ConfigureAwait(false);
        await monster.TakeHitAsync(new(new HitInfo(500, 0, default)), alice).ConfigureAwait(false);
        Assert.That(monster.IsAlive, Is.False);
        await alice.AddExperienceAsync(250, monster).ConfigureAwait(false);
        aliceXp = alice.SelectedCharacter!.Experience;
        Assert.That(aliceXp, Is.GreaterThan(0));

        // 5. Drop & pick up the jewel on the ground.
        Assert.That(alice.IsAlive, Is.True, "Alice must be alive to pick up drops");
        var droppedJewel = new TemporaryItem { Definition = jewelDef, Durability = 1 };
        var drop = new DroppedItem(droppedJewel, aliceWalkedPos, alice.CurrentMap!, TimeSpan.FromHours(1), null, world.Clock);
        await alice.CurrentMap!.AddAsync(drop).ConfigureAwait(false);
        await alice.Inventory.RemoveItemAsync(jewel).ConfigureAwait(false);
        Assert.That(alice.Inventory.GetItem(FirstBagSlot), Is.Null);

        var pickupAction = new PickupItemAction();
        await pickupAction.PickupItemAsync(alice, drop.Id).ConfigureAwait(false);
        Assert.That(alice.CurrentMap.GetDrop(drop.Id), Is.Null, $"Pickup failed; alice views: {string.Join(", ", aliceViews.Lines)}");
        Assert.That(alice.Inventory.Items.Any(i => i.Definition == jewelDef), Is.True);

        // 6. Player-to-player trade: Alice gives sword + 100 Zen to Bob.
        var tradeRequest = new TradeRequestAction();
        var tradeAccept = new TradeAcceptAction();
        var tradeMoney = new TradeMoneyAction();
        var tradeButton = new TradeButtonAction();
        var moveItem = new MoveItemAction();

        Assert.That(await tradeRequest.RequestTradeAsync(alice, bob).ConfigureAwait(false), Is.True);
        await tradeAccept.HandleTradeAcceptAsync(bob, true).ConfigureAwait(false);
        Assert.That(alice.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeOpened));
        Assert.That(bob.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeOpened));

        var aliceSword = alice.Inventory.Items.Single(i => i.Definition == swordDef);
        await moveItem.MoveItemAsync(alice, aliceSword.ItemSlot, Storages.Inventory, 0, Storages.Trade).ConfigureAwait(false);
        await tradeMoney.TradeMoneyAsync(alice, 100).ConfigureAwait(false);

        await tradeButton.TradeButtonChangedAsync(alice, TradeButtonState.Checked).ConfigureAwait(false);
        await tradeButton.TradeButtonChangedAsync(bob, TradeButtonState.Checked).ConfigureAwait(false);

        Assert.That(() => alice.TradeSession, Is.Null.After(2000, 5));
        aliceZenAfterEvening = alice.Money;
        bobZenAfterEvening = bob.Money;
        Assert.Multiple(() =>
        {
            Assert.That(aliceZenAfterEvening, Is.EqualTo(400));
            Assert.That(bobZenAfterEvening, Is.EqualTo(600));
            Assert.That(alice.Inventory.Items.Any(i => i.Definition == swordDef), Is.False);
            Assert.That(bob.Inventory!.Items.Any(i => i.Definition == swordDef), Is.True);
            Assert.That(alice.Inventory.Items.Any(i => i.Definition == jewelDef), Is.True);
        });

        // 7. Sign out both players cleanly.
        Assert.That(await alice.SaveProgressAsync().ConfigureAwait(false), Is.True);
        Assert.That(await bob.SaveProgressAsync().ConfigureAwait(false), Is.True);
        await alice.RemoveFromGameAsync().ConfigureAwait(false);
        await bob.RemoveFromGameAsync().ConfigureAwait(false);
        await alice.DisposeAsync().ConfigureAwait(false);
        await bob.DisposeAsync().ConfigureAwait(false);
        world.Dispose();

        // 8. Simulated restart: fresh PlayerWorld backed by the same persistence store.
        var restartedWorld = new PlayerWorld { PersistenceContextProvider = store };
        restartedWorld.Configuration.MaximumInventoryMoney = 2_000_000_000;
        restartedWorld.StoredValues.Add((Stats.MaximumHealth, 100f));
        var (aliceAgain, _) = await restartedWorld.LogInAsync().ConfigureAwait(false);
        var (bobAgain, _) = await restartedWorld.LogInAsync().ConfigureAwait(false);

        using var reloadCtx = store.CreateNewPlayerContext(restartedWorld.Configuration);
        var reloadedAliceAcc = await reloadCtx.GetAccountByLoginNameAsync("alice_b99").ConfigureAwait(false);
        var reloadedBobAcc = await reloadCtx.GetAccountByLoginNameAsync("bob_b99").ConfigureAwait(false);
        Assert.That(reloadedAliceAcc, Is.Not.Null);
        Assert.That(reloadedBobAcc, Is.Not.Null);

        var reloadedAlice = reloadedAliceAcc!.Characters.Single(c => c.Id == aliceCharId);
        var reloadedBob = reloadedBobAcc!.Characters.Single(c => c.Id == bobCharId);

        aliceAgain.Account = reloadedAliceAcc;
        bobAgain.Account = reloadedBobAcc;
        Assert.That(await aliceAgain.EnterWorldAsync(reloadedAlice).ConfigureAwait(false), Is.True);
        Assert.That(await bobAgain.EnterWorldAsync(reloadedBob).ConfigureAwait(false), Is.True);

        Assert.Multiple(() =>
        {
            Assert.That(aliceAgain.SelectedCharacter!.Experience, Is.EqualTo(aliceXp));
            Assert.That(aliceAgain.Position, Is.EqualTo(aliceWalkedPos));
            Assert.That(aliceAgain.Money, Is.EqualTo(aliceZenAfterEvening));
            Assert.That(aliceAgain.Inventory!.Items.Any(i => i.Definition?.Group == 14 && i.Definition?.Number == 13), Is.True, "Picked-up jewel kept");
            Assert.That(aliceAgain.Inventory.Items.Any(i => i.Definition?.Group == 0 && i.Definition?.Number == 0), Is.False, "Traded sword gone from Alice");

            Assert.That(bobAgain.Money, Is.EqualTo(bobZenAfterEvening));
            Assert.That(bobAgain.Inventory!.Items.Any(i => i.Definition?.Group == 0 && i.Definition?.Number == 0), Is.True, "Traded sword kept by Bob");
        });

        await aliceAgain.DisposeAsync().ConfigureAwait(false);
        await bobAgain.DisposeAsync().ConfigureAwait(false);
        restartedWorld.Dispose();
    }
}