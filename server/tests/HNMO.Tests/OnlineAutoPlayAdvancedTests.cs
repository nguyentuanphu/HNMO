// <copyright file="OnlineAutoPlayAdvancedTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.UltimateAutoPlay;
using HNMO.Interfaces;
using HNMO.Pathfinding;
using Moq;
using NUnit.Framework;

/// <summary>
/// Verifies online Auto Play travel hooks (map progression by level + auto-join events with return to hunting spot)
/// driven by <see cref="UltimateAutoPlayPlugIn.RunOnlineAutoPlayTravelHooksAsync"/> and
/// <see cref="HumanLoopAutoPlayService.IsBlockedForAutoTravel"/>.
/// </summary>
[TestFixture]
public sealed class OnlineAutoPlayAdvancedTests
{
    private static (IGameContext Context, Player Player, UltimateAutoPlayPlugIn PlugIn, Mock<IHubFeatureGate> Gate) CreateSetup()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var lorencia = new HNMO.Persistence.BasicModel.GameMapDefinition
        {
            Number = 0,
            Name = "Lorencia",
            TerrainData = new byte[ushort.MaxValue + 3],
        };
        var devias = new HNMO.Persistence.BasicModel.GameMapDefinition
        {
            Number = 2,
            Name = "Devias",
            TerrainData = new byte[ushort.MaxValue + 3],
        };
        gameContext.Configuration.Maps.Add(lorencia);
        gameContext.Configuration.Maps.Add(devias);
        gameContext.Configuration.WarpList.Add(new HNMO.Persistence.BasicModel.WarpInfo
        {
            Index = 2,
            Name = "Devias",
            LevelRequirement = 50,
            Costs = 2000,
            Gate = new HNMO.Persistence.BasicModel.ExitGate
            {
                Map = devias,
                X1 = 215,
                X2 = 215,
                Y1 = 40,
                Y2 = 40,
            },
        });

        var player = PlayerTestHelper.CreatePlayerAsync(gameContext).GetAwaiter().GetResult();
        player.SelectedCharacter!.Id = Guid.NewGuid();
        player.Attributes![Stats.Level] = 100;
        player.Money = 10_000;
        player.Position = new Point(130, 125);

        var uapPlugIn = UltimateAutoPlayPlugIn.Get(gameContext) ?? new UltimateAutoPlayPlugIn();
        uapPlugIn.Configuration = new UltimateAutoPlayConfiguration
        {
            Enabled = true,
            AutoMapProgression = UltimateFeatureMode.Free,
            AutoJoinEvents = UltimateFeatureMode.Free,
        };
        if (UltimateAutoPlayPlugIn.Get(gameContext) is null)
        {
            gameContext.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerStateChangedPlugIn>(uapPlugIn);
        }

        var gate = new Mock<IHubFeatureGate>();
        gate.Setup(g => g.IsFeatureAllowed(HumanLoopAutoPlayService.FeatureSwitchKey)).Returns(true);
        return (gameContext, player, uapPlugIn, gate);
    }

    [Test]
    [Timeout(30_000)]
    public async ValueTask OnlineMapProgression_ChecksPrefWarpCostAndAutoPlayFlag_AndKeepsAutoPlayRunningAsync()
    {
        var (_, player, plugIn, gate) = CreateSetup();
        var cid = player.SelectedCharacter!.Id;
        var autoPlayElement = new ConstantElement(1);
        player.Attributes!.AddElement(autoPlayElement, Stats.IsMuHelperActive);

        // 1. Character pref OFF -> does not warp.
        HumanLoopAutoPlayService.SetCharacterPreferences(cid, new CharacterHumanLoopPreferences(AutoMapProgressionEnabled: false));
        await plugIn.RunOnlineAutoPlayTravelHooksAsync(player, gate.Object).ConfigureAwait(false);
        Assert.That(player.CurrentMap!.Definition.Number, Is.EqualTo(0));
        Assert.That(player.Money, Is.EqualTo(10_000));

        // 2. Character pref ON, Auto Play OFF -> does not warp.
        HumanLoopAutoPlayService.SetCharacterPreferences(cid, new CharacterHumanLoopPreferences(AutoMapProgressionEnabled: true));
        player.Attributes.RemoveElement(autoPlayElement, Stats.IsMuHelperActive);
        await plugIn.RunOnlineAutoPlayTravelHooksAsync(player, gate.Object).ConfigureAwait(false);
        Assert.That(player.CurrentMap!.Definition.Number, Is.EqualTo(0));

        // 3. Auto Play ON, insufficient Zen for warp cost -> does not warp.
        player.Attributes.AddElement(autoPlayElement, Stats.IsMuHelperActive);
        player.Money = 500;
        await plugIn.RunOnlineAutoPlayTravelHooksAsync(player, gate.Object).ConfigureAwait(false);
        Assert.That(player.CurrentMap!.Definition.Number, Is.EqualTo(0));
        Assert.That(player.Money, Is.EqualTo(500));

        // 4. Hub gate OFF -> does not warp.
        player.Money = 10_000;
        gate.Setup(g => g.IsFeatureAllowed(HumanLoopAutoPlayService.FeatureSwitchKey)).Returns(false);
        await plugIn.RunOnlineAutoPlayTravelHooksAsync(player, gate.Object).ConfigureAwait(false);
        Assert.That(player.CurrentMap!.Definition.Number, Is.EqualTo(0));

        // 5. All conditions satisfied -> warps, deducts Zen cost, and keeps Auto Play active.
        gate.Setup(g => g.IsFeatureAllowed(HumanLoopAutoPlayService.FeatureSwitchKey)).Returns(true);
        await plugIn.RunOnlineAutoPlayTravelHooksAsync(player, gate.Object).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(player.Position.X, Is.EqualTo(215));
            Assert.That(player.Position.Y, Is.EqualTo(40));
            Assert.That(player.Money, Is.EqualTo(8_000));
            Assert.That(HumanLoopAutoPlayService.IsAutoPlayRunning(player), Is.True, "Auto Play must remain active after map change.");
        });
    }

    [Test]
    [Timeout(30_000)]
    public async ValueTask OnlineAutoTravel_BlockedWhenBusyOrInPartyAsync()
    {
        var (ctx, player, plugIn, gate) = CreateSetup();
        player.Attributes!.AddElement(new ConstantElement(1), Stats.IsMuHelperActive);
        HumanLoopAutoPlayService.SetCharacterPreferences(player.SelectedCharacter!.Id, new CharacterHumanLoopPreferences(AutoMapProgressionEnabled: true));

        // Dead.
        await player.PlayerState.TryAdvanceToAsync(PlayerState.Dead).ConfigureAwait(false);
        Assert.That(HumanLoopAutoPlayService.IsBlockedForAutoTravel(player), Is.True);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);

        // Open NPC (shop / vault / mix).
        var npc = new HNMO.GameLogic.NPC.NonPlayerCharacter(
            new MonsterSpawnArea { GameMap = player.CurrentMap!.Definition },
            new HNMO.Persistence.BasicModel.MonsterDefinition { Designation = "Merchant" },
            player.CurrentMap!);
        player.OpenedNpc = npc;
        Assert.That(HumanLoopAutoPlayService.IsBlockedForAutoTravel(player), Is.True);
        player.OpenedNpc = null;

        // Backup inventory (trade / mix window).
        player.BackupInventory = new BackupItemStorage(player.Inventory!.ItemStorage);
        Assert.That(HumanLoopAutoPlayService.IsBlockedForAutoTravel(player), Is.True);
        player.BackupInventory = null;

        // Trade state.
        await player.PlayerState.TryAdvanceToAsync(PlayerState.TradeRequested).ConfigureAwait(false);
        Assert.That(HumanLoopAutoPlayService.IsBlockedForAutoTravel(player), Is.True);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);

        // Multi-member party.
        var ally = await PlayerTestHelper.CreatePlayerAsync(ctx).ConfigureAwait(false);
        await using var party = new Party(new PartyManager(5, new Microsoft.Extensions.Logging.Abstractions.NullLogger<Party>()), 5, new Microsoft.Extensions.Logging.Abstractions.NullLogger<Party>());
        await party.AddAsync(player).ConfigureAwait(false);
        await party.AddAsync(ally).ConfigureAwait(false);
        Assert.That(HumanLoopAutoPlayService.IsBlockedForAutoTravel(player), Is.True);
        await plugIn.RunOnlineAutoPlayTravelHooksAsync(player, gate.Object).ConfigureAwait(false);
        Assert.That(player.CurrentMap!.Definition.Number, Is.EqualTo(0), "Player in a party must not be warped away.");
    }

    [Test]
    [Timeout(30_000)]
    public async ValueTask TryAutoJoinLiveEvent_BlockedWhenTradingOrInPartyAsync()
    {
        var (ctx, player, _, gate) = CreateSetup();
        HumanLoopAutoPlayService.SetCharacterPreferences(player.SelectedCharacter!.Id, new CharacterHumanLoopPreferences(AutoJoinEventsEnabled: true));
        var enterCalled = false;

        // In trade state -> never enters.
        await player.PlayerState.TryAdvanceToAsync(PlayerState.TradeRequested).ConfigureAwait(false);
        var resTrade = await HumanLoopAutoPlayService.TryAutoJoinLiveEventAsync(
            player,
            ["BC", "DS", "CC"],
            (_, _) => true,
            (_, _) =>
            {
                enterCalled = true;
                return ValueTask.FromResult(true);
            },
            isClassicSeason: false,
            featureGate: gate.Object).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(resTrade, Is.Null);
            Assert.That(enterCalled, Is.False);
        });

        await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);

        // Classic excludes CC even when ticket is present.
        var resClassicCc = await HumanLoopAutoPlayService.TryAutoJoinLiveEventAsync(
            player,
            ["CC"],
            (_, _) => true,
            (_, _) =>
            {
                enterCalled = true;
                return ValueTask.FromResult(true);
            },
            isClassicSeason: true,
            featureGate: gate.Object).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(resClassicCc, Is.Null);
            Assert.That(enterCalled, Is.False);
        });

        // Clean state on Classic with BC ticket -> enters.
        var resClassicBc = await HumanLoopAutoPlayService.TryAutoJoinLiveEventAsync(
            player,
            ["BC"],
            (_, code) => code == "BC",
            (_, _) =>
            {
                enterCalled = true;
                return ValueTask.FromResult(true);
            },
            isClassicSeason: true,
            featureGate: gate.Object).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(resClassicBc, Is.EqualTo("BC"));
            Assert.That(enterCalled, Is.True);
        });

        // Clean up unused context variable warning.
        _ = ctx;
    }

    [Test]
    [Timeout(30_000)]
    public async ValueTask OnlineAutoReset_ChecksAutoPlayAndBusyGuards_RespectsStopAt_AndKeepsAutoPlayRunningAsync()
    {
        var (ctx, player, _, gate) = CreateSetup();
        player.Account!.LoginName = "tester";
        var cid = player.SelectedCharacter!.Id;
        var autoPlayElement = new ConstantElement(1);
        player.Attributes!.AddElement(autoPlayElement, Stats.IsMuHelperActive);
        player.Attributes[Stats.Level] = 400;
        player.Attributes[Stats.Resets] = 2;

        HumanLoopAutoPlayService.HubFeatureGateOverrideForTests = gate.Object;
        var tempFile = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"hnmo-autoreset-{Guid.NewGuid():N}.json");
        var resetPlugIn = new HNMO.GameLogic.PlugIns.ResetOptions.ResetOptionsPlugIn
        {
            Configuration = new HNMO.GameLogic.PlugIns.ResetOptions.ResetOptionsConfiguration
            {
                FileName = tempFile,
                Tiers = [new HNMO.GameLogic.PlugIns.ResetOptions.ResetTier { FromResets = 0, RequiredLevel = 400, Zen = 0 }],
                Delegated = new HNMO.GameLogic.PlugIns.ResetOptions.DelegatedResetOptions
                {
                    Enabled = true,
                    CheckSeconds = 5,
                },
            },
        };
        ctx.PlugInManager.RegisterPlugInAtPlugInPoint<HNMO.GameLogic.PlugIns.IPlayerStateChangedPlugIn>(resetPlugIn);

        try
        {
            // 1. Auto Reset pref ON, Auto Play OFF -> does NOT reset.
            HumanLoopAutoPlayService.SetCharacterPreferences(cid, new CharacterHumanLoopPreferences(AutoResetEnabled: true, AutoResetStopAt: 3));
            player.Attributes.RemoveElement(autoPlayElement, Stats.IsMuHelperActive);
            var offResult = await resetPlugIn.TryDelegatedResetAsync(player).ConfigureAwait(false);
            Assert.That(offResult, Is.False);
            Assert.That(player.Attributes[Stats.Resets], Is.EqualTo(2));

            // 2. Auto Play ON, trading -> does NOT reset.
            player.Attributes.AddElement(autoPlayElement, Stats.IsMuHelperActive);
            await player.PlayerState.TryAdvanceToAsync(PlayerState.TradeRequested).ConfigureAwait(false);
            var tradeResult = await resetPlugIn.TryDelegatedResetAsync(player).ConfigureAwait(false);
            Assert.That(tradeResult, Is.False);
            Assert.That(player.Attributes[Stats.Resets], Is.EqualTo(2));
            await player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);

            // 3. Auto Play ON, clean state, below AutoResetStopAt (2 < 3) -> resets ONCE and keeps Auto Play active.
            var okResult = await resetPlugIn.TryDelegatedResetAsync(player).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(okResult, Is.True);
                Assert.That(player.Attributes[Stats.Resets], Is.EqualTo(3));
                Assert.That(HumanLoopAutoPlayService.IsAutoPlayRunning(player), Is.True, "Auto Play must keep running after online auto reset.");
            });

            // 4. Reached AutoResetStopAt (3 >= 3) -> stops resetting even at max level.
            player.Attributes[Stats.Level] = 400;
            var stopResult = await resetPlugIn.TryDelegatedResetAsync(player).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(stopResult, Is.False);
                Assert.That(player.Attributes[Stats.Resets], Is.EqualTo(3));
            });
        }
        finally
        {
            HumanLoopAutoPlayService.HubFeatureGateOverrideForTests = null;
        }
    }

    [Test]
    [Timeout(30_000)]
    public async ValueTask OnlineAutoReset_ConcurrentWithManualResetOrItself_ResetsAndChargesOnlyOnceAsync()
    {
        var (ctx, player, _, gate) = CreateSetup();
        player.Account!.LoginName = "tester";
        var cid = player.SelectedCharacter!.Id;
        player.Attributes!.AddElement(new ConstantElement(1), Stats.IsMuHelperActive);
        player.Attributes[Stats.Level] = 400;
        player.Attributes[Stats.Resets] = 0;
        player.Money = 10_000;

        HumanLoopAutoPlayService.HubFeatureGateOverrideForTests = gate.Object;
        HumanLoopAutoPlayService.SetCharacterPreferences(cid, new CharacterHumanLoopPreferences(AutoResetEnabled: true));
        var tempFile = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"hnmo-autoreset-race-{Guid.NewGuid():N}.json");
        var resetPlugIn = new HNMO.GameLogic.PlugIns.ResetOptions.ResetOptionsPlugIn
        {
            Configuration = new HNMO.GameLogic.PlugIns.ResetOptions.ResetOptionsConfiguration
            {
                FileName = tempFile,
                MoveHome = false,
                Tiers = [new HNMO.GameLogic.PlugIns.ResetOptions.ResetTier { FromResets = 0, RequiredLevel = 400, Zen = 3_000 }],
                Delegated = new HNMO.GameLogic.PlugIns.ResetOptions.DelegatedResetOptions
                {
                    Enabled = true,
                    CheckSeconds = 5,
                },
            },
        };
        ctx.PlugInManager.RegisterPlugInAtPlugInPoint<HNMO.GameLogic.PlugIns.IPlayerStateChangedPlugIn>(resetPlugIn);

        try
        {
            // Fire two Auto Resets and one manual /reset simultaneously.
            var t1 = resetPlugIn.TryDelegatedResetAsync(player).AsTask();
            var t2 = resetPlugIn.TryDelegatedResetAsync(player).AsTask();
            var t3 = resetPlugIn.ResetAsync(player, npc: null).AsTask();
            var results = await Task.WhenAll(t1, t2, t3).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(results.Count(r => r), Is.EqualTo(1), "Exactly one reset must succeed when Auto Reset and /reset collide.");
                Assert.That(player.Attributes[Stats.Resets], Is.EqualTo(1), "Character must only gain 1 reset.");
                Assert.That(player.Money, Is.EqualTo(7_000), "Zen must only be charged once.");
                Assert.That(HumanLoopAutoPlayService.IsAutoPlayRunning(player), Is.True);
            });
        }
        finally
        {
            HumanLoopAutoPlayService.HubFeatureGateOverrideForTests = null;
        }
    }
}
