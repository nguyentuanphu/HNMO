// <copyright file="Batch101MultiSeasonEveningTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.Seasons;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views.Trade;
using HNMO.Pathfinding;
using HNMO.Persistence.InMemory;
using Model = HNMO.Persistence.BasicModel;

/// <summary>
/// Batch 101: complete evening flow across simulated restart for Season 9, Arena, and Classic 0.97d,
/// verifying each season's own rules (classes, highest level, master skills, features, and events).
/// </summary>
[TestFixture]
internal sealed class Batch101MultiSeasonEveningTests
{
    private const byte FirstBagSlot = 12;
    private const byte SecondBagSlot = 13;

    /// <summary>Runs the complete evening and asserts season-specific rules for each realm kind.</summary>
    /// <param name="realm">The realm kind.</param>
    /// <param name="expectedMaxLevel">Expected maximum normal level.</param>
    /// <param name="expectedMasterCap">Expected master level cap.</param>
    /// <param name="expectedMasterSkills">Whether master skills are supported.</param>
    /// <param name="expectedPentagram">Whether Pentagrams are supported.</param>
    /// <param name="expectedMuun">Whether Muuns are supported.</param>
    /// <param name="expectedCastleSiege">Whether Castle Siege is supported.</param>
    /// <param name="expectedCashShop">Whether Cash Shop is supported.</param>
    /// <returns>The task.</returns>
    [TestCase(RealmKind.SeasonNine, 400, 200, true, true, true, true, true)]
    [TestCase(RealmKind.Arena, 400, 200, true, false, false, false, false)]
    [TestCase(RealmKind.Classic, 350, 0, false, false, false, false, true)]
    public async Task CompleteEveningMatchesSeasonRulesAsync(
        RealmKind realm,
        int expectedMaxLevel,
        int expectedMasterCap,
        bool expectedMasterSkills,
        bool expectedPentagram,
        bool expectedMuun,
        bool expectedCastleSiege,
        bool expectedCashShop)
    {
        var caps = SeasonRegistry.Get(realm);
        var leveling = LevelingRules.ForRealm(realm);
        Assert.Multiple(() =>
        {
            Assert.That(caps.MaximumNormalLevel, Is.EqualTo(expectedMaxLevel));
            Assert.That(leveling.MaximumLevel, Is.EqualTo(expectedMaxLevel));
            Assert.That(caps.DefaultMasterLevelCap, Is.EqualTo(expectedMasterCap));
            Assert.That(leveling.MaximumMasterLevel, Is.EqualTo(expectedMasterCap));
            Assert.That(caps.SupportsMasterSkills, Is.EqualTo(expectedMasterSkills));
            Assert.That(caps.SupportsPentagram, Is.EqualTo(expectedPentagram));
            Assert.That(caps.SupportsMuun, Is.EqualTo(expectedMuun));
            Assert.That(caps.SupportsCastleSiege, Is.EqualTo(expectedCastleSiege));
            Assert.That(caps.SupportsCashShop, Is.EqualTo(expectedCashShop));
            Assert.That(caps.IsClassic, Is.EqualTo(realm == RealmKind.Classic));
            Assert.That(caps.IsArena, Is.EqualTo(realm == RealmKind.Arena));
        });

        // Classic 0.97d restricts later classes (e.g. Dark Lord = 16, Summoner = 20, Rage Fighter = 24).
        if (realm == RealmKind.Classic)
        {
            Assert.Multiple(() =>
            {
                Assert.That(caps.IsClassAllowed(new Model.CharacterClass { Number = 4 }), Is.True);   // Dark Knight
                Assert.That(caps.IsClassAllowed(new Model.CharacterClass { Number = 0 }), Is.True);   // Dark Wizard
                Assert.That(caps.IsClassAllowed(new Model.CharacterClass { Number = 8 }), Is.True);   // Fairy Elf
                Assert.That(caps.IsClassAllowed(new Model.CharacterClass { Number = 16 }), Is.False); // Dark Lord
                Assert.That(caps.IsClassAllowed(new Model.CharacterClass { Number = 20 }), Is.False); // Summoner
                Assert.That(caps.IsClassAllowed(new Model.CharacterClass { Number = 24 }), Is.False); // Rage Fighter
            });
        }
        else
        {
            Assert.That(caps.IsClassAllowed(new Model.CharacterClass { Number = 24 }), Is.True); // Rage Fighter
        }

        // Verify Classic allows Blood Castle 1..6 and Devil Square 1..4, and rejects higher levels / Illusion Temple.
        if (realm == RealmKind.Classic)
        {
            Assert.Multiple(() =>
            {
                Assert.That(caps.IsMiniGameAllowed(new Model.MiniGameDefinition { Type = MiniGameType.BloodCastle, GameLevel = 6 }), Is.True);
                Assert.That(caps.IsMiniGameAllowed(new Model.MiniGameDefinition { Type = MiniGameType.BloodCastle, GameLevel = 7 }), Is.False);
                Assert.That(caps.IsMiniGameAllowed(new Model.MiniGameDefinition { Type = MiniGameType.DevilSquare, GameLevel = 4 }), Is.True);
                Assert.That(caps.IsMiniGameAllowed(new Model.MiniGameDefinition { Type = MiniGameType.DevilSquare, GameLevel = 5 }), Is.False);
                Assert.That(caps.IsMiniGameAllowed(new Model.MiniGameDefinition { Type = MiniGameType.IllusionTemple, GameLevel = 1 }), Is.False);
            });
        }

        var store = new InMemoryPersistenceContextProvider();
        var world = new PlayerWorld
        {
            PersistenceContextProvider = store,
            Realm = realm,
            Leveling = new ExperienceAward(leveling),
        };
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
        var tag = caps.Key;

        var (alice, _) = await world.LogInAsync().ConfigureAwait(false);
        var (bob, _) = await world.LogInAsync().ConfigureAwait(false);
        using (var initCtx = store.CreateNewPlayerContext(world.Configuration))
        {
            var aliceAcc = initCtx.CreateNew<Model.Account>();
            aliceAcc.LoginName = $"alice_{tag}";
            var aliceChar = world.Character(100, 100);
            aliceChar.Name = $"A_{tag}";
            aliceChar.Inventory!.Money = 500;
            aliceAcc.Characters.Add(aliceChar);
            aliceCharId = aliceChar.Id;

            var bobAcc = initCtx.CreateNew<Model.Account>();
            bobAcc.LoginName = $"bob_{tag}";
            var bobChar = world.Character(102, 100);
            bobChar.Name = $"B_{tag}";
            bobChar.Inventory!.Money = 500;
            bobAcc.Characters.Add(bobChar);
            bobCharId = bobChar.Id;

            await initCtx.SaveChangesAsync().ConfigureAwait(false);
            alice.Account = aliceAcc;
            bob.Account = bobAcc;
            Assert.That(await alice.EnterWorldAsync(aliceChar).ConfigureAwait(false), Is.True);
            Assert.That(await bob.EnterWorldAsync(bobChar).ConfigureAwait(false), Is.True);
        }

        var jewel = ModelBuilder.Item(jewelDef);
        var sword = ModelBuilder.Item(swordDef);
        Assert.That(await alice.Inventory!.AddItemAsync(FirstBagSlot, jewel).ConfigureAwait(false), Is.True);
        Assert.That(await alice.Inventory.AddItemAsync(SecondBagSlot, sword).ConfigureAwait(false), Is.True);

        // Walk
        var walkedPos = new Point(101, 100);
        await alice.MoveAsync(walkedPos).ConfigureAwait(false);

        // Fight real monster + earn XP
        var monsterDef = new Model.MonsterDefinition
        {
            Id = Guid.NewGuid(),
            Number = 9101,
            Designation = $"Goblin_{tag}",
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
        var spawnArea = new Model.MonsterSpawnArea { X1 = walkedPos.X, X2 = walkedPos.X, Y1 = walkedPos.Y, Y2 = walkedPos.Y };
        using var monster = new Monster(spawnArea, monsterDef, alice.CurrentMap!, realm, m => new BasicMonsterIntelligence(m), clock: world.Clock);
        await monster.SpawnAsync().ConfigureAwait(false);
        await monster.TakeHitAsync(new(new HitInfo(500, 0, default)), alice).ConfigureAwait(false);
        Assert.That(monster.IsAlive, Is.False);
        await alice.AddExperienceAsync(250, monster).ConfigureAwait(false);
        var aliceXp = alice.SelectedCharacter!.Experience;
        Assert.That(aliceXp, Is.GreaterThan(0));

        // Drop & pick up jewel (Arena forbids ground pickup and player-to-player trade).
        var droppedJewel = new TemporaryItem { Definition = jewelDef, Durability = 1 };
        var drop = new DroppedItem(droppedJewel, walkedPos, alice.CurrentMap!, TimeSpan.FromHours(1), null, world.Clock);
        await alice.CurrentMap!.AddAsync(drop).ConfigureAwait(false);
        if (realm == RealmKind.Arena)
        {
            await new PickupItemAction().PickupItemAsync(alice, drop.Id).ConfigureAwait(false);
            Assert.That(alice.CurrentMap.GetDrop(drop.Id), Is.Not.Null, "Arena must refuse ground pickup.");
            Assert.That(await new TradeRequestAction().RequestTradeAsync(alice, bob).ConfigureAwait(false), Is.False, "Arena must refuse player-to-player trade.");
        }
        else
        {
            await alice.Inventory.RemoveItemAsync(jewel).ConfigureAwait(false);
            await new PickupItemAction().PickupItemAsync(alice, drop.Id).ConfigureAwait(false);
            Assert.That(alice.CurrentMap.GetDrop(drop.Id), Is.Null);

            // Trade sword + 100 Zen from Alice to Bob
            Assert.That(await new TradeRequestAction().RequestTradeAsync(alice, bob).ConfigureAwait(false), Is.True);
            await new TradeAcceptAction().HandleTradeAcceptAsync(bob, true).ConfigureAwait(false);
            var aliceSword = alice.Inventory.Items.Single(i => i.Definition == swordDef);
            await new MoveItemAction().MoveItemAsync(alice, aliceSword.ItemSlot, Storages.Inventory, 0, Storages.Trade).ConfigureAwait(false);
            await new TradeMoneyAction().TradeMoneyAsync(alice, 100).ConfigureAwait(false);
            await new TradeButtonAction().TradeButtonChangedAsync(alice, TradeButtonState.Checked).ConfigureAwait(false);
            await new TradeButtonAction().TradeButtonChangedAsync(bob, TradeButtonState.Checked).ConfigureAwait(false);
            Assert.That(() => alice.TradeSession, Is.Null.After(2000, 5));
        }

        // Sign out
        Assert.That(await alice.SaveProgressAsync().ConfigureAwait(false), Is.True);
        Assert.That(await bob.SaveProgressAsync().ConfigureAwait(false), Is.True);
        await alice.RemoveFromGameAsync().ConfigureAwait(false);
        await bob.RemoveFromGameAsync().ConfigureAwait(false);
        await alice.DisposeAsync().ConfigureAwait(false);
        await bob.DisposeAsync().ConfigureAwait(false);
        world.Dispose();

        // Simulated restart
        var restarted = new PlayerWorld
        {
            PersistenceContextProvider = store,
            Realm = realm,
            Leveling = new ExperienceAward(leveling),
        };
        restarted.Configuration.MaximumInventoryMoney = 2_000_000_000;
        restarted.StoredValues.Add((Stats.MaximumHealth, 100f));
        var (aliceAgain, _) = await restarted.LogInAsync().ConfigureAwait(false);
        var (bobAgain, _) = await restarted.LogInAsync().ConfigureAwait(false);
        using var reloadCtx = store.CreateNewPlayerContext(restarted.Configuration);
        var accA = await reloadCtx.GetAccountByLoginNameAsync($"alice_{tag}").ConfigureAwait(false);
        var accB = await reloadCtx.GetAccountByLoginNameAsync($"bob_{tag}").ConfigureAwait(false);
        aliceAgain.Account = accA!;
        bobAgain.Account = accB!;
        Assert.That(await aliceAgain.EnterWorldAsync(accA!.Characters.Single(c => c.Id == aliceCharId)).ConfigureAwait(false), Is.True);
        Assert.That(await bobAgain.EnterWorldAsync(accB!.Characters.Single(c => c.Id == bobCharId)).ConfigureAwait(false), Is.True);

        Assert.Multiple(() =>
        {
            Assert.That(aliceAgain.SelectedCharacter!.Experience, Is.EqualTo(aliceXp));
            Assert.That(aliceAgain.Position, Is.EqualTo(walkedPos));
            Assert.That(aliceAgain.Inventory!.Items.Any(i => i.Definition?.Group == 14 && i.Definition?.Number == 13), Is.True);
            if (realm == RealmKind.Arena)
            {
                Assert.That(aliceAgain.Money, Is.EqualTo(500));
                Assert.That(bobAgain.Money, Is.EqualTo(500));
                Assert.That(aliceAgain.Inventory.Items.Any(i => i.Definition?.Group == 0 && i.Definition?.Number == 0), Is.True);
            }
            else
            {
                Assert.That(aliceAgain.Money, Is.EqualTo(400));
                Assert.That(bobAgain.Money, Is.EqualTo(600));
                Assert.That(bobAgain.Inventory!.Items.Any(i => i.Definition?.Group == 0 && i.Definition?.Number == 0), Is.True);
            }
        });

        await aliceAgain.DisposeAsync().ConfigureAwait(false);
        await bobAgain.DisposeAsync().ConfigureAwait(false);
        restarted.Dispose();
    }
}