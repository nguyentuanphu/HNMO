// <copyright file="OnlineTownTripHumanLoopTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Threading;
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
using HNMO.GameServer.RemoteView;
using HNMO.Network;
using HNMO.Network.PlugIns;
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

    /// <summary>
    /// Starting the real <see cref="MuHelper"/> loop with default 5-minute <c>PayInterval</c> and stepping
    /// a fake clock second-by-second completes the full town round trip via the 1-second trip timer.
    /// </summary>
    [Test]
    public async ValueTask RealMuHelperLoopCompletesRoundTripSecondBySecondWithDefaultPayIntervalAsync()
    {
        var (context, player, townMapDef, huntMapDef, _) = await CreateTownTripWorldAsync(
            townWarpCost: 1000,
            huntWarpCost: 1000,
            merchantDistance: 2).ConfigureAwait(false);
        await using var _ = context as IAsyncDisposable;

        var muHelperPlugIn = context.FeaturePlugIns.GetPlugIn<MuHelperFeaturePlugIn>()!;
        muHelperPlugIn.Configuration = new MuHelperConfiguration
        {
            Enabled = true,
            MinLevel = 0,
            CostPerStage = [10],
            PayInterval = TimeSpan.FromMinutes(5),
        };

        var clock = new SteppingClock();
        player.MuHelper.Clock = clock;
        player.Money = 50_000;
        HumanLoopAutoPlayService.SetCharacterPreferences(player.SelectedCharacter!.Id, new CharacterHumanLoopPreferences(TownTripEnabled: true));

        Assert.That(await player.MuHelper.TryStartAsync().ConfigureAwait(false), Is.True);
        try
        {
            await WaitUntilAsync(() => clock.TimerCount >= 2).ConfigureAwait(false);

            // Second 1: Idle -> WaitingForTownMapLoad (warped to town)
            clock.Advance(TimeSpan.FromSeconds(1));
            await WaitUntilAsync(() => player.MuHelper.TownTrip.State == OnlineTownTripState.WaitingForTownMapLoad).ConfigureAwait(false);
            await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);

            // Advance second by second until return map load begins
            for (var s = 0; s < 30 && player.MuHelper.TownTrip.State != OnlineTownTripState.WaitingForReturnMapLoad; s++)
            {
                clock.Advance(TimeSpan.FromSeconds(1));
                await Task.Delay(30).ConfigureAwait(false);
            }

            await WaitUntilAsync(() => player.MuHelper.TownTrip.State == OnlineTownTripState.WaitingForReturnMapLoad).ConfigureAwait(false);
            await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);

            clock.Advance(TimeSpan.FromSeconds(1));
            await WaitUntilAsync(() => player.MuHelper.TownTrip.State == OnlineTownTripState.Idle).ConfigureAwait(false);

            var hpCount = player.Inventory!.Items
                .Where(i => i.ItemSlot > HNMO.DataModel.InventoryConstants.LastEquippableItemSlotIndex
                    && i.ItemSlot < HNMO.DataModel.InventoryConstants.FirstStoreItemSlotIndex
                    && i.Definition is { Group: 14, Number: 0 })
                .Sum(i => Math.Max(1, (int)i.Durability));

            Assert.Multiple(() =>
            {
                Assert.That(player.CurrentMap!.Definition.Number, Is.EqualTo(huntMapDef.Number));
                Assert.That(hpCount, Is.GreaterThanOrEqualTo(20));
            });
        }
        finally
        {
            await player.MuHelper.StopAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Over 10 minutes with a 5-minute <c>PayInterval</c>, stepping second-by-second takes the pay-loop fee
    /// exactly twice (at 5:00 and 10:00), never on 1-second town-trip ticks.
    /// </summary>
    [Test]
    public async ValueTask RealMuHelperLoopTakesFeeExactlyTwiceOverTenMinutesWithFiveMinutePayIntervalAsync()
    {
        var (context, player, _, _, _) = await CreateTownTripWorldAsync(
            townWarpCost: 0,
            huntWarpCost: 0,
            merchantDistance: 2).ConfigureAwait(false);
        await using var _ = context as IAsyncDisposable;

        var hpDef = context.Configuration.Items.First(i => i.Group == 14 && i.Number == 0);
        for (byte slot = 12; slot < 17; slot++)
        {
            await player.Inventory!.AddItemAsync(slot, new HNMO.Persistence.BasicModel.Item { Definition = hpDef, ItemSlot = slot, Durability = 1 }).ConfigureAwait(false);
        }

        var muHelperPlugIn = context.FeaturePlugIns.GetPlugIn<MuHelperFeaturePlugIn>()!;
        muHelperPlugIn.Configuration = new MuHelperConfiguration
        {
            Enabled = true,
            MinLevel = 0,
            CostPerStage = [25],
            PayInterval = TimeSpan.FromMinutes(5),
        };

        var clock = new SteppingClock();
        player.MuHelper.Clock = clock;
        player.Money = 100_000;
        HumanLoopAutoPlayService.SetCharacterPreferences(player.SelectedCharacter!.Id, new CharacterHumanLoopPreferences(TownTripEnabled: true));

        var moneyBeforeStart = player.Money;
        Assert.That(await player.MuHelper.TryStartAsync().ConfigureAwait(false), Is.True);
        try
        {
            await WaitUntilAsync(() => clock.TimerCount >= 2).ConfigureAwait(false);
            var moneyAfterStart = player.Money;
            var singleFee = moneyBeforeStart - moneyAfterStart;
            Assert.That(singleFee, Is.GreaterThan(0));

            for (var s = 1; s <= 600; s++)
            {
                clock.Advance(TimeSpan.FromSeconds(1));
                if (s % 300 == 0)
                {
                    await Task.Delay(30).ConfigureAwait(false);
                }
            }

            await WaitUntilAsync(() => moneyAfterStart - player.Money >= singleFee * 2).ConfigureAwait(false);
            await Task.Delay(30).ConfigureAwait(false);
            Assert.That(moneyAfterStart - player.Money, Is.EqualTo(singleFee * 2));
        }
        finally
        {
            await player.MuHelper.StopAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Ordinary event tickets <c>(13, 49)</c> and <c>(13, 51)</c> no longer block town trips.
    /// </summary>
    [Test]
    public async ValueTask OrdinaryTickets1349And1351DoNotBlockTownTripAsync()
    {
        var (context, player, _, _, _) = await CreateTownTripWorldAsync(
            townWarpCost: 0,
            huntWarpCost: 0,
            merchantDistance: 2).ConfigureAwait(false);
        await using var _ = context as IAsyncDisposable;

        var ticketDef = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 13, Number = 49, Name = "Scroll of Archangel", Width = 1, Height = 1, Durability = 1 };
        var ticketDef2 = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 13, Number = 51, Name = "Illusion Temple Ticket", Width = 1, Height = 1, Durability = 1 };
        context.Configuration.Items.Add(ticketDef);
        context.Configuration.Items.Add(ticketDef2);
        await player.Inventory!.AddItemAsync(12, new HNMO.Persistence.BasicModel.Item { Definition = ticketDef, ItemSlot = 12, Durability = 1 }).ConfigureAwait(false);
        await player.Inventory!.AddItemAsync(13, new HNMO.Persistence.BasicModel.Item { Definition = ticketDef2, ItemSlot = 13, Durability = 1 }).ConfigureAwait(false);

        HumanLoopAutoPlayService.SetCharacterPreferences(player.SelectedCharacter!.Id, new CharacterHumanLoopPreferences(TownTripEnabled: true));
        await player.MuHelper.TownTrip.TickAsync(new DateTimeOffset(2027, 1, 2, 6, 0, 0, TimeSpan.Zero)).ConfigureAwait(false);
        Assert.That(player.MuHelper.TownTrip.State, Is.EqualTo(OnlineTownTripState.WaitingForTownMapLoad));
    }

    /// <summary>
    /// Potions placed in the Personal Shop (<c>ItemSlot &gt;= FirstStoreItemSlotIndex</c>) do not count as bag potions.
    /// </summary>
    [Test]
    public async ValueTask PotionsInPersonalShopDoNotPreventTownTripAsync()
    {
        var (context, player, _, _, _) = await CreateTownTripWorldAsync(
            townWarpCost: 0,
            huntWarpCost: 0,
            merchantDistance: 2).ConfigureAwait(false);
        await using var _ = context as IAsyncDisposable;

        var hpDef = context.Configuration.Items.First(i => i.Group == 14 && i.Number == 0);
        for (var i = 0; i < 6; i++)
        {
            var slot = (byte)(HNMO.DataModel.InventoryConstants.FirstStoreItemSlotIndex + i);
            await player.Inventory!.AddItemAsync(slot, new HNMO.Persistence.BasicModel.Item { Definition = hpDef, ItemSlot = slot, Durability = 10 }).ConfigureAwait(false);
        }

        HumanLoopAutoPlayService.SetCharacterPreferences(player.SelectedCharacter!.Id, new CharacterHumanLoopPreferences(TownTripEnabled: true));
        await player.MuHelper.TownTrip.TickAsync(new DateTimeOffset(2027, 1, 2, 6, 0, 0, TimeSpan.Zero)).ConfigureAwait(false);
        Assert.That(player.MuHelper.TownTrip.State, Is.EqualTo(OnlineTownTripState.WaitingForTownMapLoad));
    }

    /// <summary>
    /// When connected through the web client bridge (<see cref="IConnection.IsRelayed"/>), the server town trip stays off.
    /// </summary>
    [Test]
    public async ValueTask WebClientConnectionKeepsServerTownTripOffAsync()
    {
        var (context, samplePlayer, _, huntMapDef, _) = await CreateTownTripWorldAsync(
            townWarpCost: 0,
            huntWarpCost: 0,
            merchantDistance: 2).ConfigureAwait(false);
        await using var _ = context as IAsyncDisposable;

        var connMock = new Mock<IConnection>();
        connMock.SetupGet(c => c.Connected).Returns(true);
        connMock.SetupGet(c => c.IsRelayed).Returns(true);
        connMock.SetupGet(c => c.Output).Returns(new System.IO.Pipelines.Pipe().Writer);
        connMock.SetupGet(c => c.OutputLock).Returns(new Nito.AsyncEx.AsyncLock());

        var serverContext = new Mock<IGameServerContext>();
        serverContext.SetupGet(s => s.PlugInManager).Returns(context.PlugInManager);
        serverContext.SetupGet(s => s.LoggerFactory).Returns(context.LoggerFactory);
        serverContext.SetupGet(s => s.Configuration).Returns(context.Configuration);
        serverContext.SetupGet(s => s.FeaturePlugIns).Returns(context.FeaturePlugIns);
        serverContext.SetupGet(s => s.PersistenceContextProvider).Returns(context.PersistenceContextProvider);
        serverContext.SetupGet(s => s.MiniGames).Returns(context.MiniGames);
        serverContext.SetupGet(s => s.OfflinePlayerManager).Returns(context.OfflinePlayerManager);
        serverContext.SetupGet(s => s.ServerTimeZone).Returns(context.ServerTimeZone);
        serverContext.Setup(s => s.GetMapAsync(It.IsAny<ushort>(), It.IsAny<bool>())).Returns((ushort id, bool c) => context.GetMapAsync(id, c));

        var remotePlayer = new RemotePlayer(serverContext.Object, connMock.Object, new ClientVersion(6, 3, ClientLanguage.English))
        {
            Account = samplePlayer.Account,
        };
        samplePlayer.SelectedCharacter!.Id = Guid.NewGuid();
        await remotePlayer.SetSelectedCharacterAsync(samplePlayer.SelectedCharacter).ConfigureAwait(false);
        remotePlayer.Attributes![Stats.Level] = 100;
        remotePlayer.IsAlive = true;
        var settingsMock = new Mock<IMuHelperSettings>();
        settingsMock.SetupGet(s => s.UseHealPotion).Returns(true);
        remotePlayer.MuHelperSettings = settingsMock.Object;
        var huntGate = new HNMO.Persistence.BasicModel.ExitGate { Map = huntMapDef, X1 = 120, X2 = 120, Y1 = 120, Y2 = 120 };
        await remotePlayer.WarpToAsync(huntGate).ConfigureAwait(false);
        await remotePlayer.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);

        HumanLoopAutoPlayService.SetCharacterPreferences(samplePlayer.SelectedCharacter.Id, new CharacterHumanLoopPreferences(TownTripEnabled: true));
        await remotePlayer.MuHelper.TownTrip.TickAsync(new DateTimeOffset(2027, 1, 2, 6, 0, 0, TimeSpan.Zero)).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(remotePlayer.IsWebClient, Is.True);
            Assert.That(remotePlayer.MuHelper.TownTrip.State, Is.EqualTo(OnlineTownTripState.Idle));
        });
    }

    private static async ValueTask WaitUntilAsync(Func<bool> predicate, int timeoutMs = 5000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (!predicate())
        {
            if (Environment.TickCount64 >= deadline)
            {
                Assert.Fail($"Condition was not met within {timeoutMs}ms.");
            }

            await Task.Delay(10).ConfigureAwait(false);
        }
    }

    private sealed class SteppingClock : TimeProvider
    {
        private readonly object _gate = new();
        private readonly List<TimerEntry> _timers = [];
        private DateTimeOffset _utcNow = new(2027, 1, 2, 6, 0, 0, TimeSpan.Zero);

        public int TimerCount
        {
            get
            {
                lock (this._gate)
                {
                    return this._timers.Count;
                }
            }
        }

        public override DateTimeOffset GetUtcNow()
        {
            lock (this._gate)
            {
                return this._utcNow;
            }
        }

        public void Advance(TimeSpan step)
        {
            List<(TimerCallback Callback, object? State)> toFire = [];
            lock (this._gate)
            {
                this._utcNow = this._utcNow.Add(step);
                foreach (var entry in this._timers)
                {
                    if (entry.Disposed)
                    {
                        continue;
                    }

                    while (entry.NextFireUtc <= this._utcNow)
                    {
                        toFire.Add((entry.Callback, entry.State));
                        if (entry.Period <= TimeSpan.Zero || entry.Period == Timeout.InfiniteTimeSpan)
                        {
                            entry.NextFireUtc = DateTimeOffset.MaxValue;
                            break;
                        }

                        entry.NextFireUtc = entry.NextFireUtc.Add(entry.Period);
                    }
                }
            }

            foreach (var (callback, state) in toFire)
            {
                callback(state);
            }
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            lock (this._gate)
            {
                var entry = new TimerEntry(
                    callback,
                    state,
                    period,
                    dueTime == Timeout.InfiniteTimeSpan ? DateTimeOffset.MaxValue : this._utcNow.Add(dueTime));
                this._timers.Add(entry);
                return entry;
            }
        }

        private sealed class TimerEntry(TimerCallback callback, object? state, TimeSpan period, DateTimeOffset nextFireUtc) : ITimer
        {
            public TimerCallback Callback { get; } = callback;

            public object? State { get; } = state;

            public TimeSpan Period { get; private set; } = period;

            public DateTimeOffset NextFireUtc { get; set; } = nextFireUtc;

            public bool Disposed { get; private set; }

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                this.Period = period;
                this.NextFireUtc = dueTime == Timeout.InfiniteTimeSpan ? DateTimeOffset.MaxValue : DateTimeOffset.UtcNow;
                return !this.Disposed;
            }

            public void Dispose() => this.Disposed = true;

            public ValueTask DisposeAsync()
            {
                this.Disposed = true;
                return ValueTask.CompletedTask;
            }
        }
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
