// <copyright file="OnlineTownTripHumanLoopTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.UltimateAutoPlay;
using HNMO.GameLogic.Views.MuHelper;
using HNMO.Pathfinding;
using Moq;
using NUnit.Framework;

/// <summary>
/// Tests for <see cref="OnlineTownTripStateMachine"/> and F5 84/85 <c>townTrip</c>/<c>allowTownTrip</c> preferences.
/// </summary>
[TestFixture]
public class OnlineTownTripHumanLoopTests
{
    private Mock<IHubFeatureGate>? _hubGate;

    [SetUp]
    public void SetUp()
    {
        this._hubGate = new Mock<IHubFeatureGate>();
        this._hubGate.Setup(g => g.IsFeatureAllowed(HumanLoopAutoPlayService.FeatureSwitchKey)).Returns(true);
        HumanLoopAutoPlayService.HubFeatureGateOverrideForTests = this._hubGate.Object;
    }

    [TearDown]
    public void TearDown()
    {
        HumanLoopAutoPlayService.HubFeatureGateOverrideForTests = null;
    }

    /// <summary>1. Full round trip: saves spot, pays normal warp costs, walks to merchant, restocks, returns to spot, restores OriginalPosition, and resumes.</summary>
    [Test]
    public async ValueTask OnlineTownTrip_FullRoundTrip_WarpsPaysWalksRestocksAndReturnsToSpotAsync()
    {
        var (context, player, townMap, huntMap, merchant) = await CreateTownTripWorldAsync(
            townWarpCost: 1_000,
            huntWarpCost: 2_000,
            merchantDistance: 12).ConfigureAwait(false);
        await using var _ = context as IAsyncDisposable;

        player.Money = 200_000;
        var characterId = player.SelectedCharacter!.Id;
        HumanLoopAutoPlayService.SetCharacterPreferences(characterId, new CharacterHumanLoopPreferences(TownTripEnabled: true));
        player.Attributes!.AddElement(new HNMO.AttributeSystem.ConstantElement(1), Stats.IsMuHelperActive);

        var statusView = Mock.Get(player.ViewPlugIns.GetPlugIn<IMuHelperStatusUpdatePlugIn>()!);
        var now = new DateTimeOffset(2027, 1, 2, 6, 0, 0, TimeSpan.Zero);

        // Tick 1 (Idle -> WaitingForTownMapLoad): saves spot, pays 1,000 Zen, warps to town, pauses MU Helper.
        await player.MuHelper.TownTrip.TickAsync(now).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(player.MuHelper.TownTrip.State, Is.EqualTo(OnlineTownTripState.WaitingForTownMapLoad));
            Assert.That(player.MuHelper.TownTrip.SavedSpot?.Map.Number, Is.EqualTo(huntMap.Number));
            Assert.That(player.MuHelper.TownTrip.SavedSpot?.Position, Is.EqualTo(new Point(120, 120)));
            Assert.That(player.Money, Is.EqualTo(199_000));
        });
        statusView.Verify(v => v.StopAsync(), Times.Once);

        // Client finishes loading town map -> advances through walking to AtMerchant.
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That(player.CurrentMap!.Definition.Number, Is.EqualTo(townMap.Number));
        for (var i = 0; i < 6 && player.MuHelper.TownTrip.State != OnlineTownTripState.AtMerchant; i++)
        {
            await player.MuHelper.TownTrip.TickAsync(now.AddSeconds(i + 1)).ConfigureAwait(false);
            for (var w = 0; w < 200 && player.IsWalking; w++)
            {
                await Task.Delay(50).ConfigureAwait(false);
            }
        }

        Assert.That(player.MuHelper.TownTrip.State, Is.EqualTo(OnlineTownTripState.AtMerchant));
        Assert.That(player.GetDistanceTo(merchant), Is.LessThanOrEqualTo(3));

        // AtMerchant -> ReturningToSpot.
        await player.MuHelper.TownTrip.TickAsync(now.AddSeconds(10)).ConfigureAwait(false);
        Assert.That(player.MuHelper.TownTrip.State, Is.EqualTo(OnlineTownTripState.ReturningToSpot));

        // ReturningToSpot -> WaitingForReturnMapLoad (pays 2,000 Zen).
        await player.MuHelper.TownTrip.TickAsync(now.AddSeconds(11)).ConfigureAwait(false);
        Assert.That(player.MuHelper.TownTrip.State, Is.EqualTo(OnlineTownTripState.WaitingForReturnMapLoad));
        Assert.That(player.Money, Is.LessThanOrEqualTo(197_000));

        // Client finishes loading hunting map -> Idle, OriginalPosition restored, MU Helper resumed.
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        await player.MuHelper.TownTrip.TickAsync(now.AddSeconds(12)).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(player.MuHelper.TownTrip.State, Is.EqualTo(OnlineTownTripState.Idle));
            Assert.That(player.MuHelper.TownTrip.SavedSpot, Is.Null);
            Assert.That(player.CurrentMap!.Definition.Number, Is.EqualTo(huntMap.Number));
            Assert.That(player.Position, Is.EqualTo(new Point(120, 120)));
            Assert.That(player.MuHelper.OriginalPosition, Is.EqualTo(new Point(120, 120)));
        });
        statusView.Verify(v => v.StartAsync(), Times.Once);
    }

    /// <summary>2. Without Zen: stops helper in town if return warp cannot be paid.</summary>
    [Test]
    public async ValueTask OnlineTownTrip_WithoutZen_StopsInTownWhenReturnWarpRefusedAsync()
    {
        var (context, player, townMap, _, _) = await CreateTownTripWorldAsync(
            townWarpCost: 0,
            huntWarpCost: 5_000,
            merchantDistance: 2).ConfigureAwait(false);
        await using var _ = context as IAsyncDisposable;

        player.Money = 100; // Not enough for zenReserve (10,000) or return warp (5,000).
        HumanLoopAutoPlayService.SetCharacterPreferences(player.SelectedCharacter!.Id, new CharacterHumanLoopPreferences(TownTripEnabled: true));
        player.Attributes![Stats.IsMuHelperActive] = 1;

        var now = new DateTimeOffset(2027, 1, 2, 6, 0, 0, TimeSpan.Zero);
        for (var i = 0; i < 8 && player.MuHelper.TownTrip.State != OnlineTownTripState.Idle || i == 0; i++)
        {
            await player.MuHelper.TownTrip.TickAsync(now.AddSeconds(i)).ConfigureAwait(false);
            if (player.PlayerState.CurrentState == PlayerState.ChangingMap)
            {
                await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
            }
        }

        Assert.Multiple(() =>
        {
            Assert.That(player.CurrentMap!.Definition.Number, Is.EqualTo(townMap.Number));
            Assert.That(player.MuHelper.TownTrip.State, Is.EqualTo(OnlineTownTripState.Idle));
            Assert.That(player.MuHelper.TownTrip.SavedSpot, Is.Null);
            Assert.That(player.Money, Is.EqualTo(100));
        });
    }

    /// <summary>3. Bag full of non-sellable items: sells nothing, drops nothing, pauses future trips until restart, and returns cleanly.</summary>
    [Test]
    public async ValueTask OnlineTownTrip_BagFullOfNonSellableItems_DoesNotSellOrDropAndBlocksUntilRestartAsync()
    {
        var (context, player, _, huntMap, _) = await CreateTownTripWorldAsync(
            townWarpCost: 0,
            huntWarpCost: 0,
            merchantDistance: 2).ConfigureAwait(false);
        await using var _ = context as IAsyncDisposable;

        player.Money = 50_000;
        var jewelDef = context.Configuration.Items.First(i => i.Group == 14 && i.Number == 13); // Jewel of Bless (never sold)
        for (byte slot = 12; slot < 76; slot++)
        {
            await player.Inventory!.AddItemAsync(slot, new HNMO.Persistence.BasicModel.Item { Definition = jewelDef, ItemSlot = slot, Durability = 1 }).ConfigureAwait(false);
        }

        HumanLoopAutoPlayService.SetCharacterPreferences(player.SelectedCharacter!.Id, new CharacterHumanLoopPreferences(TownTripEnabled: true));
        player.Attributes![Stats.IsMuHelperActive] = 1;

        var now = new DateTimeOffset(2027, 1, 2, 6, 0, 0, TimeSpan.Zero);
        for (var i = 0; i < 8; i++)
        {
            await player.MuHelper.TownTrip.TickAsync(now.AddSeconds(i)).ConfigureAwait(false);
            if (player.PlayerState.CurrentState == PlayerState.ChangingMap)
            {
                await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
            }
        }

        Assert.Multiple(() =>
        {
            Assert.That(player.MuHelper.TownTrip.State, Is.EqualTo(OnlineTownTripState.Idle));
            Assert.That(player.MuHelper.TownTrip.IsBlockedUntilRestart, Is.True);
            Assert.That(player.CurrentMap!.Definition.Number, Is.EqualTo(huntMap.Number));
            Assert.That(player.Inventory!.Items.Count(i => i.ItemSlot >= 12), Is.EqualTo(64));
        });
    }

    /// <summary>4. Death on the way forgets the saved spot and resets to Idle.</summary>
    [Test]
    public async ValueTask OnlineTownTrip_DeathOnTheWay_ForgetsSpotAndResetsToIdleAsync()
    {
        var (context, player, _, _, _) = await CreateTownTripWorldAsync(
            townWarpCost: 0,
            huntWarpCost: 0,
            merchantDistance: 12).ConfigureAwait(false);
        await using var _ = context as IAsyncDisposable;

        HumanLoopAutoPlayService.SetCharacterPreferences(player.SelectedCharacter!.Id, new CharacterHumanLoopPreferences(TownTripEnabled: true));
        var now = new DateTimeOffset(2027, 1, 2, 6, 0, 0, TimeSpan.Zero);

        await player.MuHelper.TownTrip.TickAsync(now).ConfigureAwait(false);
        Assert.That(player.MuHelper.TownTrip.IsActive, Is.True);
        Assert.That(player.MuHelper.TownTrip.SavedSpot, Is.Not.Null);

        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.Dead).ConfigureAwait(false);
        player.IsAlive = false;
        await player.MuHelper.TownTrip.TickAsync(now.AddSeconds(1)).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.MuHelper.TownTrip.State, Is.EqualTo(OnlineTownTripState.Idle));
            Assert.That(player.MuHelper.TownTrip.SavedSpot, Is.Null);
        });
    }

    /// <summary>5. Host switch turned off on the way aborts the trip cleanly and resets to Idle.</summary>
    [Test]
    public async ValueTask OnlineTownTrip_HostSwitchTurnedOffOnTheWay_AbortsCleanlyAsync()
    {
        var (context, player, _, _, _) = await CreateTownTripWorldAsync(
            townWarpCost: 0,
            huntWarpCost: 0,
            merchantDistance: 12).ConfigureAwait(false);
        await using var _ = context as IAsyncDisposable;

        HumanLoopAutoPlayService.SetCharacterPreferences(player.SelectedCharacter!.Id, new CharacterHumanLoopPreferences(TownTripEnabled: true));
        var now = new DateTimeOffset(2027, 1, 2, 6, 0, 0, TimeSpan.Zero);

        await player.MuHelper.TownTrip.TickAsync(now).ConfigureAwait(false);
        Assert.That(player.MuHelper.TownTrip.IsActive, Is.True);

        UltimateAutoPlayPlugIn.Get(context)!.Configuration!.ExtrasTown = UltimateFeatureMode.Off;
        await player.MuHelper.TownTrip.TickAsync(now.AddSeconds(1)).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.MuHelper.TownTrip.State, Is.EqualTo(OnlineTownTripState.Idle));
            Assert.That(player.MuHelper.TownTrip.SavedSpot, Is.Null);
        });
    }

    /// <summary>6. A class using arrows/bolts buys them only if existing restock does (which only buys HP/MP potions).</summary>
    [Test]
    public async ValueTask OnlineTownTrip_ClassWithArrows_OnlyBuysPotionsPerExistingRestockAsync()
    {
        var (context, player, _, _, _) = await CreateTownTripWorldAsync(
            townWarpCost: 0,
            huntWarpCost: 0,
            merchantDistance: 2).ConfigureAwait(false);
        await using var _ = context as IAsyncDisposable;

        player.Money = 100_000;
        var arrowDef = new HNMO.Persistence.BasicModel.ItemDefinition
        {
            Group = 4,
            Number = 15,
            Name = "Arrows",
            Width = 1,
            Height = 1,
            Durability = 255,
            Value = 100,
        };
        context.Configuration.Items.Add(arrowDef);
        await player.Inventory!.AddItemAsync(12, new HNMO.Persistence.BasicModel.Item { Definition = arrowDef, ItemSlot = 12, Level = 9, Durability = 1 }).ConfigureAwait(false);

        HumanLoopAutoPlayService.SetCharacterPreferences(player.SelectedCharacter!.Id, new CharacterHumanLoopPreferences(TownTripEnabled: true));
        var now = new DateTimeOffset(2027, 1, 2, 6, 0, 0, TimeSpan.Zero);

        for (var i = 0; i < 8; i++)
        {
            await player.MuHelper.TownTrip.TickAsync(now.AddSeconds(i)).ConfigureAwait(false);
            if (player.PlayerState.CurrentState == PlayerState.ChangingMap)
            {
                await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
            }
        }

        Assert.Multiple(() =>
        {
            Assert.That(player.MuHelper.TownTrip.State, Is.EqualTo(OnlineTownTripState.Idle));
            Assert.That(player.Inventory!.Items.Count(i => i.Definition == arrowDef), Is.EqualTo(1), "Should not buy extra arrows.");
            Assert.That(player.Inventory!.Items.Count(i => i.Definition is { Group: 14, Number: 0 or 4 }), Is.GreaterThan(0), "Should buy HP potions.");
        });
    }

    /// <summary>7. In an event map, OnlineTownTrip does nothing.</summary>
    [Test]
    public async ValueTask OnlineTownTrip_InEventMap_DoesNothingAsync()
    {
        var (context, player, _, huntMap, _) = await CreateTownTripWorldAsync(
            townWarpCost: 0,
            huntWarpCost: 0,
            merchantDistance: 2).ConfigureAwait(false);
        await using var _ = context as IAsyncDisposable;

        var mg = new HNMO.Persistence.BasicModel.MiniGameDefinition
        {
            Type = MiniGameType.BloodCastle,
            Entrance = new HNMO.Persistence.BasicModel.ExitGate { Map = huntMap, X1 = 10, X2 = 10, Y1 = 10, Y2 = 10 },
        };
        context.Configuration.MiniGameDefinitions.Add(mg);

        HumanLoopAutoPlayService.SetCharacterPreferences(player.SelectedCharacter!.Id, new CharacterHumanLoopPreferences(TownTripEnabled: true));
        var now = new DateTimeOffset(2027, 1, 2, 6, 0, 0, TimeSpan.Zero);

        await player.MuHelper.TownTrip.TickAsync(now).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.MuHelper.TownTrip.State, Is.EqualTo(OnlineTownTripState.Idle));
            Assert.That(player.CurrentMap!.Definition.Number, Is.EqualTo(huntMap.Number));
        });
    }

    /// <summary>8. When choice is OFF (default), OnlineTownTrip does nothing and F5 84/85 defaults to false.</summary>
    [Test]
    public async ValueTask OnlineTownTrip_WhenChoiceOff_DoesNothingAsync()
    {
        var (context, player, _, huntMap, _) = await CreateTownTripWorldAsync(
            townWarpCost: 0,
            huntWarpCost: 0,
            merchantDistance: 2).ConfigureAwait(false);
        await using var _ = context as IAsyncDisposable;

        var prefs = HumanLoopAutoPlayService.GetCharacterPreferences(player.SelectedCharacter!.Id);
        Assert.That(prefs.TownTripEnabled, Is.False);

        var now = new DateTimeOffset(2027, 1, 2, 6, 0, 0, TimeSpan.Zero);
        await player.MuHelper.TownTrip.TickAsync(now).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.MuHelper.TownTrip.State, Is.EqualTo(OnlineTownTripState.Idle));
            Assert.That(player.CurrentMap!.Definition.Number, Is.EqualTo(huntMap.Number));
        });
    }

    /// <summary>9. Two trips within 5 minutes: second trip is blocked by cooldown.</summary>
    [Test]
    public async ValueTask OnlineTownTrip_TwoTripsWithinFiveMinutes_SecondIsBlockedByCooldownAsync()
    {
        var (context, player, _, huntMap, _) = await CreateTownTripWorldAsync(
            townWarpCost: 0,
            huntWarpCost: 0,
            merchantDistance: 2).ConfigureAwait(false);
        await using var _ = context as IAsyncDisposable;

        player.Money = 100_000;
        HumanLoopAutoPlayService.SetCharacterPreferences(player.SelectedCharacter!.Id, new CharacterHumanLoopPreferences(TownTripEnabled: true));
        var now = new DateTimeOffset(2027, 1, 2, 6, 0, 0, TimeSpan.Zero);

        for (var i = 0; i < 8; i++)
        {
            await player.MuHelper.TownTrip.TickAsync(now.AddSeconds(i)).ConfigureAwait(false);
            if (player.PlayerState.CurrentState == PlayerState.ChangingMap)
            {
                await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
            }
        }

        Assert.That(player.MuHelper.TownTrip.State, Is.EqualTo(OnlineTownTripState.Idle));

        // Clear potions to trigger need again, but only 2 minutes later -> must stay Idle.
        foreach (var p in player.Inventory!.Items.Where(i => i.ItemSlot >= 12).ToList())
        {
            await player.Inventory.RemoveItemAsync(p).ConfigureAwait(false);
        }

        await player.MuHelper.TownTrip.TickAsync(now.AddMinutes(2)).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(player.MuHelper.TownTrip.State, Is.EqualTo(OnlineTownTripState.Idle));
            Assert.That(player.CurrentMap!.Definition.Number, Is.EqualTo(huntMap.Number));
        });
    }

    /// <summary>10. Slow client: waits 3 ticks without map-ready answer, then times out cleanly at 61 seconds.</summary>
    [Test]
    public async ValueTask OnlineTownTrip_SlowClient_WaitsThreeTicksThenTimesOutAt61SecondsAsync()
    {
        var (context, player, townMap, _, _) = await CreateTownTripWorldAsync(
            townWarpCost: 0,
            huntWarpCost: 0,
            merchantDistance: 2).ConfigureAwait(false);
        await using var _ = context as IAsyncDisposable;

        HumanLoopAutoPlayService.SetCharacterPreferences(player.SelectedCharacter!.Id, new CharacterHumanLoopPreferences(TownTripEnabled: true));
        var now = new DateTimeOffset(2027, 1, 2, 6, 0, 0, TimeSpan.Zero);

        await player.MuHelper.TownTrip.TickAsync(now).ConfigureAwait(false);
        Assert.That(player.MuHelper.TownTrip.State, Is.EqualTo(OnlineTownTripState.WaitingForTownMapLoad));

        // 3 ticks while client has not answered ClientReadyAfterMapChangeAsync -> stays WaitingForTownMapLoad.
        for (var i = 1; i <= 3; i++)
        {
            await player.MuHelper.TownTrip.TickAsync(now.AddSeconds(i * 10)).ConfigureAwait(false);
            Assert.That(player.MuHelper.TownTrip.State, Is.EqualTo(OnlineTownTripState.WaitingForTownMapLoad), $"tick {i} state={player.PlayerState.CurrentState}, alive={player.IsAlive}, map={player.CurrentMap?.Definition.Number}, pos={player.Position}");
        }

        // At 61s, state times out cleanly and forgets saved spot.
        await player.MuHelper.TownTrip.TickAsync(now.AddSeconds(61)).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(player.MuHelper.TownTrip.State, Is.EqualTo(OnlineTownTripState.Idle));
            Assert.That(player.MuHelper.TownTrip.SavedSpot, Is.Null);
        });
    }

    /// <summary>11. Merchant out of view (distance 40) and a closer weapon shop without potions -> picks the potion merchant.</summary>
    [Test]
    public async ValueTask OnlineTownTrip_MerchantOutOfViewAndWeaponShopCloser_FindsPotionMerchantAsync()
    {
        var (context, player, townMapDef, huntMapDef, potionMerchant) = await CreateTownTripWorldAsync(
            townWarpCost: 0,
            huntWarpCost: 0,
            merchantDistance: 40).ConfigureAwait(false);
        await using var _ = context as IAsyncDisposable;

        // Add a weapon-only NPC right next to the gate (distance 2) that sells no potions.
        var swordDef = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 0, Number = 1, Name = "Short Sword", Width = 1, Height = 2, Durability = 20, Value = 500 };
        context.Configuration.Items.Add(swordDef);
        var weaponStore = new HNMO.Persistence.BasicModel.ItemStorage();
        weaponStore.Items.Add(new HNMO.Persistence.BasicModel.Item { Definition = swordDef, ItemSlot = 0, Durability = 20 });
        var weaponNpcDef = new HNMO.Persistence.BasicModel.MonsterDefinition
        {
            Number = 254,
            Designation = "Hanzo the Blacksmith",
            ObjectKind = NpcObjectKind.PassiveNpc,
            MerchantStore = weaponStore,
        };
        context.Configuration.Monsters.Add(weaponNpcDef);
        var townMap = (await context.GetMapAsync(0).ConfigureAwait(false))!;
        var weaponNpc = new NonPlayerCharacter(
            new HNMO.Persistence.BasicModel.MonsterSpawnArea { MonsterDefinition = weaponNpcDef, Quantity = 1, X1 = 102, X2 = 102, Y1 = 100, Y2 = 100 },
            weaponNpcDef,
            townMap);
        weaponNpc.Initialize();
        await townMap.AddAsync(weaponNpc).ConfigureAwait(false);

        player.Money = 100_000;
        HumanLoopAutoPlayService.SetCharacterPreferences(player.SelectedCharacter!.Id, new CharacterHumanLoopPreferences(TownTripEnabled: true));
        var now = new DateTimeOffset(2027, 1, 2, 6, 0, 0, TimeSpan.Zero);

        await player.MuHelper.TownTrip.TickAsync(now).ConfigureAwait(false);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);

        for (var i = 0; i < 12 && player.MuHelper.TownTrip.State != OnlineTownTripState.Idle; i++)
        {
            await player.MuHelper.TownTrip.TickAsync(now.AddSeconds(i + 1)).ConfigureAwait(false);
            for (var w = 0; w < 300 && player.IsWalking; w++)
            {
                await Task.Delay(50).ConfigureAwait(false);
            }

            if (player.PlayerState.CurrentState == PlayerState.ChangingMap)
            {
                await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
            }
        }

        Assert.Multiple(() =>
        {
            Assert.That(player.MuHelper.TownTrip.State, Is.EqualTo(OnlineTownTripState.Idle));
            Assert.That(player.CurrentMap!.Definition.Number, Is.EqualTo(huntMapDef.Number));
            Assert.That(player.Inventory!.Items.Count(i => i.Definition is { Group: 14, Number: 0 or 4 }), Is.GreaterThan(0));
            Assert.That(townMapDef.Number, Is.EqualTo(0));
            Assert.That(potionMerchant.GetDistanceTo(weaponNpc), Is.GreaterThan(20));
        });
    }

    /// <summary>12. Wall between gate and merchant: pathfinder walks around the wall instead of walking through it.</summary>
    [Test]
    public async ValueTask OnlineTownTrip_WallBetweenGateAndMerchant_WalksAroundWallAsync()
    {
        var (context, player, _, huntMapDef, _) = await CreateTownTripWorldAsync(
            townWarpCost: 0,
            huntWarpCost: 0,
            merchantDistance: 8).ConfigureAwait(false);
        await using var _ = context as IAsyncDisposable;

        // Place a vertical wall at X=104, Y=97..103 between gate (100,100) and merchant (108,100).
        var townMap = (await context.GetMapAsync(0).ConfigureAwait(false))!;
        for (byte y = 97; y <= 103; y++)
        {
            townMap.Terrain.WalkMap[104, y] = false;
            townMap.Terrain.AIgrid[104, y] = 0;
        }

        player.Money = 100_000;
        HumanLoopAutoPlayService.SetCharacterPreferences(player.SelectedCharacter!.Id, new CharacterHumanLoopPreferences(TownTripEnabled: true));
        var now = new DateTimeOffset(2027, 1, 2, 6, 0, 0, TimeSpan.Zero);

        await player.MuHelper.TownTrip.TickAsync(now).ConfigureAwait(false);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);

        for (var i = 0; i < 12 && player.MuHelper.TownTrip.State != OnlineTownTripState.Idle; i++)
        {
            await player.MuHelper.TownTrip.TickAsync(now.AddSeconds(i + 1)).ConfigureAwait(false);
            for (var w = 0; w < 300 && player.IsWalking; w++)
            {
                await Task.Delay(50).ConfigureAwait(false);
            }

            if (player.PlayerState.CurrentState == PlayerState.ChangingMap)
            {
                await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
            }
        }

        Assert.Multiple(() =>
        {
            Assert.That(player.MuHelper.TownTrip.State, Is.EqualTo(OnlineTownTripState.Idle));
            Assert.That(player.CurrentMap!.Definition.Number, Is.EqualTo(huntMapDef.Number));
            Assert.That(player.Inventory!.Items.Count(i => i.Definition is { Group: 14, Number: 0 or 4 }), Is.GreaterThan(0));
        });
    }

    /// <summary>13. When helper uses HP potions (and has enough) and does not use MP potions, 0 MP potions does not trigger a trip.</summary>
    [Test]
    public async ValueTask OnlineTownTrip_WhenHelperDoesNotUseManaPotion_DoesNotTripForZeroManaAsync()
    {
        var (context, player, _, huntMapDef, _) = await CreateTownTripWorldAsync(
            townWarpCost: 0,
            huntWarpCost: 0,
            merchantDistance: 2).ConfigureAwait(false);
        await using var _ = context as IAsyncDisposable;

        var hpDef = context.Configuration.Items.First(i => i.Group == 14 && i.Number == 0);
        for (byte slot = 12; slot < 17; slot++)
        {
            await player.Inventory!.AddItemAsync(slot, new HNMO.Persistence.BasicModel.Item { Definition = hpDef, ItemSlot = slot, Durability = 1 }).ConfigureAwait(false);
        }

        HumanLoopAutoPlayService.SetCharacterPreferences(player.SelectedCharacter!.Id, new CharacterHumanLoopPreferences(TownTripEnabled: true));
        var now = new DateTimeOffset(2027, 1, 2, 6, 0, 0, TimeSpan.Zero);

        await player.MuHelper.TownTrip.TickAsync(now).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(player.MuHelper.TownTrip.State, Is.EqualTo(OnlineTownTripState.Idle));
            Assert.That(player.CurrentMap!.Definition.Number, Is.EqualTo(huntMapDef.Number));
        });
    }

    private static async ValueTask<(IGameContext Context, Player Player, HNMO.DataModel.Configuration.GameMapDefinition TownMap, HNMO.DataModel.Configuration.GameMapDefinition HuntMap, NonPlayerCharacter Merchant)> CreateTownTripWorldAsync(
        int townWarpCost,
        int huntWarpCost,
        byte merchantDistance)
    {
        var context = GameContextTestHelper.CreateGameContext();
        context.Configuration.Maps.Clear();
        var townMapDef = new HNMO.Persistence.BasicModel.GameMapDefinition { Number = 0, Name = "Lorencia", IsActive = true, TerrainData = CreateWalkableTerrain() };
        var huntMapDef = new HNMO.Persistence.BasicModel.GameMapDefinition { Number = 2, Name = "Devias", IsActive = true, SafezoneMap = townMapDef, TerrainData = CreateWalkableTerrain() };
        context.Configuration.Maps.Add(townMapDef);
        context.Configuration.Maps.Add(huntMapDef);

        var hpDef = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 0, Name = "Apple", Width = 1, Height = 1, Durability = 1, Value = 500 };
        var mpDef = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 4, Name = "Small Mana Potion", Width = 1, Height = 1, Durability = 1, Value = 500 };
        var blessDef = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 13, Name = "Jewel of Bless", Width = 1, Height = 1, Durability = 1, Value = 1000 };
        context.Configuration.Items.Add(hpDef);
        context.Configuration.Items.Add(mpDef);
        context.Configuration.Items.Add(blessDef);

        var store = new HNMO.Persistence.BasicModel.ItemStorage();
        store.Items.Add(new HNMO.Persistence.BasicModel.Item { Definition = hpDef, ItemSlot = 0, Durability = 1 });
        store.Items.Add(new HNMO.Persistence.BasicModel.Item { Definition = mpDef, ItemSlot = 1, Durability = 1 });
        var npcDef = new HNMO.Persistence.BasicModel.MonsterDefinition
        {
            Number = 255,
            Designation = "Lumen the Barmaid",
            ObjectKind = NpcObjectKind.PassiveNpc,
            MerchantStore = store,
        };
        context.Configuration.Monsters.Add(npcDef);

        var townGate = new HNMO.Persistence.BasicModel.ExitGate { Map = townMapDef, X1 = 100, X2 = 100, Y1 = 100, Y2 = 100 };
        var huntGate = new HNMO.Persistence.BasicModel.ExitGate { Map = huntMapDef, X1 = 120, X2 = 120, Y1 = 120, Y2 = 120 };
        context.Configuration.WarpList.Add(new HNMO.Persistence.BasicModel.WarpInfo { Name = "Lorencia", Costs = townWarpCost, LevelRequirement = 1, Gate = townGate });
        context.Configuration.WarpList.Add(new HNMO.Persistence.BasicModel.WarpInfo { Name = "Devias", Costs = huntWarpCost, LevelRequirement = 1, Gate = huntGate });

        var uapPlugIn = UltimateAutoPlayPlugIn.Get(context) ?? new UltimateAutoPlayPlugIn();
        uapPlugIn.Configuration = new UltimateAutoPlayConfiguration
        {
            Enabled = true,
            ExtrasTown = UltimateFeatureMode.Free,
        };
        if (UltimateAutoPlayPlugIn.Get(context) is null)
        {
            context.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerStateChangedPlugIn>(uapPlugIn);
            context.PlugInManager.ActivatePlugIn(typeof(UltimateAutoPlayPlugIn));
        }

        Assert.That(UltimateAutoPlayPlugIn.Get(context), Is.Not.Null, "UltimateAutoPlayPlugIn must be active in test context.");

        var townMap = (await context.GetMapAsync(0).ConfigureAwait(false))!;
        var spawnArea = new HNMO.Persistence.BasicModel.MonsterSpawnArea
        {
            MonsterDefinition = npcDef,
            Quantity = 1,
            X1 = (byte)(100 + merchantDistance),
            X2 = (byte)(100 + merchantDistance),
            Y1 = 100,
            Y2 = 100,
        };
        var merchant = new NonPlayerCharacter(spawnArea, npcDef, townMap);
        merchant.Initialize();
        await townMap.AddAsync(merchant).ConfigureAwait(false);

        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        player.SelectedCharacter!.Id = Guid.NewGuid();
        player.Attributes![Stats.Level] = 100;
        player.IsAlive = true;
        var settingsMock = new Mock<IMuHelperSettings>();
        settingsMock.SetupGet(s => s.UseHealPotion).Returns(true);
        settingsMock.SetupGet(s => s.UseManaPotion).Returns(false);
        player.MuHelperSettings = settingsMock.Object;
        await player.WarpToAsync(huntGate).ConfigureAwait(false);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);

        return (context, player, townMapDef, huntMapDef, merchant);
    }

    private static byte[] CreateWalkableTerrain()
    {
        var data = new byte[3 + (256 * 256)];
        return data;
    }
}
