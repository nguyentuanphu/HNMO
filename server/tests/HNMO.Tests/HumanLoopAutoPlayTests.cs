// <copyright file="HumanLoopAutoPlayTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.FunMode;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.PlugIns.UltimateAutoPlay;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Security.Core;
using Moq;

/// <summary>
/// Deterministic tests for <c>HPLAY-AE-01</c> (<see cref="HumanLoopAutoPlayService"/> and <see cref="SafeJunkSellGuard"/>)
/// covering <c>HPLAY-T01..T05</c>.
/// </summary>
[TestFixture]
public sealed class HumanLoopAutoPlayTests
{
    private static EffectiveFeaturePolicyState EnabledPolicy() => new(
        FeaturePolicyStatus.Valid,
        IsVerified: true,
        EnforceFeatureGates: true,
        GlobalDisable: [],
        EnabledFeatures: [HumanLoopAutoPlayService.FeatureSwitchKey],
        DisabledFeatures: [],
        Revision: 1,
        IssuedAt: DateTime.UtcNow.AddMinutes(-5),
        ExpiresAt: DateTime.UtcNow.AddDays(1),
        Message: "valid");

    private static EffectiveFeaturePolicyState DisabledPolicy() => new(
        FeaturePolicyStatus.Missing,
        IsVerified: false,
        EnforceFeatureGates: false,
        GlobalDisable: [],
        EnabledFeatures: [],
        DisabledFeatures: [],
        Revision: 0,
        IssuedAt: null,
        ExpiresAt: null,
        Message: "missing");

    private sealed class TestItem : Item
    {
        public TestItem()
        {
            this.ItemOptions = [];
            this.ItemSetGroups = [];
        }
    }

    private static Item CreateItem(byte group, short number, byte level = 0, byte socketCount = 0, bool isBound = false, Guid? serial = null)
    {
        return new TestItem
        {
            Serial = serial ?? Guid.NewGuid(),
            Level = level,
            SocketCount = socketCount,
            Definition = new ItemDefinition
            {
                Group = group,
                Number = number,
                IsActive = true,
                IsBoundToCharacter = isBound,
                MaximumSockets = socketCount,
            },
        };
    }

    /// <summary>HPLAY-T01: Auto-Reset + Auto-Stat (100% split) + #1481 equipped-item re-enable.</summary>
    [Test]
    public void HplayT01_AutoResetAndAutoStatWith1481ReEnable()
    {
        var now = new DateTimeOffset(2026, 12, 31, 1, 0, 0, TimeSpan.Zero);
        var service = new HumanLoopAutoPlayService(EnabledPolicy, () => now);
        var policy = new HumanLoopHostPolicy(AutoResetEnabled: true, AutoStatEnabled: true);
        var state = new HumanLoopCharacterState
        {
            Level = 400,
            ResetCount = 2,
            Zen = 5_000_000,
            EquippedItemsActive = false,
        };

        var resetOk = service.TryExecuteAutoReset(
            state,
            policy,
            requiredLevel: 400,
            requiredZen: 1_000_000,
            availableJewels: 1,
            requiredJewels: 1,
            cooldown: TimeSpan.FromMinutes(5),
            pointsPerReset: 500);

        Assert.That(resetOk, Is.True);
        Assert.That(state.Level, Is.EqualTo(1));
        Assert.That(state.ResetCount, Is.EqualTo(3));
        Assert.That(state.Zen, Is.EqualTo(4_000_000));
        Assert.That(state.LevelUpPoints, Is.EqualTo(500));

        var invalidSplit = new StatAllocationSplit(50, 50, 10, 0, 0);
        Assert.That(invalidSplit.IsValid(), Is.False);
        var invalidResult = service.DistributeStats(state, policy, invalidSplit);
        Assert.That(invalidResult.EquippedItemsReEnabled, Is.False);
        Assert.That(state.LevelUpPoints, Is.EqualTo(500));

        var reEnableCallbackCount = 0;
        var validSplit = new StatAllocationSplit(40, 30, 20, 10, 0);
        var result = service.DistributeStats(state, policy, validSplit, onReEnableEquippedItems: () => reEnableCallbackCount++);

        Assert.Multiple(() =>
        {
            Assert.That(result.StrAdded, Is.EqualTo(200));
            Assert.That(result.AgiAdded, Is.EqualTo(150));
            Assert.That(result.VitAdded, Is.EqualTo(100));
            Assert.That(result.EneAdded, Is.EqualTo(50));
            Assert.That(result.CmdAdded, Is.EqualTo(0));
            Assert.That(result.EquippedItemsReEnabled, Is.True);
            Assert.That(state.EquippedItemsActive, Is.True);
            Assert.That(state.LevelUpPoints, Is.EqualTo(0));
            Assert.That(reEnableCallbackCount, Is.EqualTo(1));
        });
    }

    /// <summary>HPLAY-T02: SafeJunkSellGuard NEVER sells Excellent, Ancient, Socket, Jewels, +7+, FunCloneTag/bound, or player-locked items.</summary>
    [Test]
    public void HplayT02_SafeJunkSellGuardBlocksProtectedItemsAndAllowsNormalJunk()
    {
        var lockedSerial = Guid.NewGuid();
        var normalJunk = CreateItem(group: 7, number: 0, level: 3); // Normal +3 helm

        var excellentItem = CreateItem(group: 0, number: 0, level: 2);
        excellentItem.ItemOptions.Add(new ItemOptionLink
        {
            ItemOption = new IncreasableItemOption { OptionType = ItemOptionTypes.Excellent },
        });

        var ancientItem = CreateItem(group: 7, number: 1, level: 1);
        ancientItem.ItemSetGroups.Add(new ItemOfItemSet { AncientSetDiscriminator = 1 });

        var socketItem = CreateItem(group: 8, number: 2, level: 0, socketCount: 3);
        var jewelBless = CreateItem(group: 14, number: 13, level: 0);
        var plusSeven = CreateItem(group: 0, number: 5, level: 7);
        var boundItem = CreateItem(group: 0, number: 4, level: 1, isBound: true);

        var funCloneItem = CreateItem(group: 0, number: 3, level: 1);
        FunCloneTag.Register(funCloneItem.Serial!.Value, bindToAccount: false, channel: "LuckyX2", actorName: "test-admin", reason: "unit-test", createdAtUtc: DateTimeOffset.UtcNow);

        var lockedItem = CreateItem(group: 8, number: 4, level: 1, serial: lockedSerial);

        Assert.Multiple(() =>
        {
            Assert.That(SafeJunkSellGuard.EvaluateSellEligibility(normalJunk).IsAllowed, Is.True);
            Assert.That(SafeJunkSellGuard.EvaluateSellEligibility(excellentItem), Is.EqualTo(new JunkSellDecision(false, JunkSellBlockReason.Excellent)));
            Assert.That(SafeJunkSellGuard.EvaluateSellEligibility(ancientItem), Is.EqualTo(new JunkSellDecision(false, JunkSellBlockReason.Ancient)));
            Assert.That(SafeJunkSellGuard.EvaluateSellEligibility(socketItem), Is.EqualTo(new JunkSellDecision(false, JunkSellBlockReason.Socket)));
            Assert.That(SafeJunkSellGuard.EvaluateSellEligibility(jewelBless), Is.EqualTo(new JunkSellDecision(false, JunkSellBlockReason.Jewel)));
            Assert.That(SafeJunkSellGuard.EvaluateSellEligibility(plusSeven), Is.EqualTo(new JunkSellDecision(false, JunkSellBlockReason.LevelSevenOrHigher)));
            Assert.That(SafeJunkSellGuard.EvaluateSellEligibility(boundItem), Is.EqualTo(new JunkSellDecision(false, JunkSellBlockReason.BoundOrFunClone)));
            Assert.That(SafeJunkSellGuard.EvaluateSellEligibility(funCloneItem), Is.EqualTo(new JunkSellDecision(false, JunkSellBlockReason.BoundOrFunClone)));
            Assert.That(
                SafeJunkSellGuard.EvaluateSellEligibility(lockedItem, playerLockedSerials: new HashSet<Guid> { lockedSerial }),
                Is.EqualTo(new JunkSellDecision(false, JunkSellBlockReason.PlayerLocked)));
        });

        var filtered = SafeJunkSellGuard.FilterSellableItems(
            [normalJunk, excellentItem, ancientItem, socketItem, jewelBless, plusSeven, boundItem, funCloneItem, lockedItem],
            playerLockedSerials: new HashSet<Guid> { lockedSerial });
        Assert.That(filtered, Is.EqualTo(new[] { normalJunk }));
    }

    /// <summary>HPLAY-T03: Map Progression warps through brackets and Event Auto-Join checks ticket + host permission.</summary>
    [Test]
    public void HplayT03_MapProgressionAndEventAutoJoin()
    {
        var service = new HumanLoopAutoPlayService(EnabledPolicy);
        var policy = new HumanLoopHostPolicy(
            AutoMapProgressionEnabled: true,
            AutoJoinEventsEnabled: true,
            IsClassicSeason: false,
            AllowedAutoJoinEvents: ["BC", "DS", "CC"]);

        var brackets = new[]
        {
            new MapBracketRule(1, 50, MapId: 0, TargetX: 130, TargetY: 120),
            new MapBracketRule(51, 150, MapId: 2, TargetX: 210, TargetY: 40),
            new MapBracketRule(151, 400, MapId: 8, TargetX: 90, TargetY: 180),
        };

        var state = new HumanLoopCharacterState { Level = 1, MapId = 0, PositionX = 125, PositionY = 125 };
        Assert.That(service.TryProgressMapAndReturn(state, policy, brackets, fallbackMapId: 0, fallbackX: 125, fallbackY: 125), Is.True);
        Assert.That((state.MapId, state.PositionX, state.PositionY), Is.EqualTo((0, (byte)130, (byte)120)));

        state.Level = 180;
        Assert.That(service.TryProgressMapAndReturn(state, policy, brackets, fallbackMapId: 0, fallbackX: 125, fallbackY: 125), Is.True);
        Assert.That((state.MapId, state.PositionX, state.PositionY), Is.EqualTo((8, (byte)90, (byte)180)));

        Assert.Multiple(() =>
        {
            Assert.That(service.CanAutoJoinEvent(policy, "BC", hasValidTicketInBag: true), Is.True);
            Assert.That(service.CanAutoJoinEvent(policy, "BC", hasValidTicketInBag: false), Is.False);
            Assert.That(service.CanAutoJoinEvent(policy, "CC", hasValidTicketInBag: true), Is.True);

            var classicPolicy = policy with { IsClassicSeason = true };
            Assert.That(service.CanAutoJoinEvent(classicPolicy, "CC", hasValidTicketInBag: true), Is.False);
            Assert.That(service.CanAutoJoinEvent(classicPolicy, "DS", hasValidTicketInBag: true), Is.True);
        });
    }

    /// <summary>HPLAY-T04: Anti-PK retreat triggers at HP &lt; 25% under real player attack and emits alert.</summary>
    [Test]
    public void HplayT04_AntiPkRetreatBelow25Percent()
    {
        var service = new HumanLoopAutoPlayService(EnabledPolicy);
        var policy = new HumanLoopHostPolicy(AntiPkRetreatEnabled: true);
        var state = new HumanLoopCharacterState { MapId = 8, PositionX = 100, PositionY = 100, HpPercent = 30.0 };

        var noRetreat = service.EvaluateAntiPkRetreat(state, policy, underRealPlayerAttack: true);
        Assert.That(noRetreat.Retreated, Is.False);

        state.HpPercent = 24.9;
        var retreat = service.EvaluateAntiPkRetreat(state, policy, underRealPlayerAttack: true, safeTownMapId: 0, safeTownX: 125, safeTownY: 125);
        Assert.Multiple(() =>
        {
            Assert.That(retreat.Retreated, Is.True);
            Assert.That(retreat.AlertCode, Is.EqualTo("anti_pk_retreat"));
            Assert.That(state.MapId, Is.EqualTo(0));
            Assert.That((state.PositionX, state.PositionY), Is.EqualTo(((byte)125, (byte)125)));
        });
    }

    /// <summary>HPLAY-T05: Hub default OFF + Classic default OFF + AFK Session Summary accuracy.</summary>
    [Test]
    public void HplayT05_DefaultOffAndAfkSummaryAccuracy()
    {
        var disabledService = new HumanLoopAutoPlayService(DisabledPolicy);
        var defaultClassicPolicy = HumanLoopHostPolicy.CreateDefaultSafe(isClassicSeason: true);
        var state = new HumanLoopCharacterState { Level = 400, Zen = 10_000_000, HpPercent = 10.0 };

        Assert.Multiple(() =>
        {
            Assert.That(disabledService.IsEntitled(), Is.False);
            Assert.That(defaultClassicPolicy.AutoResetEnabled, Is.False);
            Assert.That(defaultClassicPolicy.AutoStatEnabled, Is.False);
            Assert.That(defaultClassicPolicy.AutoMapProgressionEnabled, Is.False);
            Assert.That(defaultClassicPolicy.AutoRestockAndSellEnabled, Is.False);
            Assert.That(defaultClassicPolicy.AutoJoinEventsEnabled, Is.False);
            Assert.That(defaultClassicPolicy.AntiPkRetreatEnabled, Is.False);
            Assert.That(disabledService.EvaluateAntiPkRetreat(state, new HumanLoopHostPolicy(AntiPkRetreatEnabled: true), true).Retreated, Is.False);
        });

        var start = new DateTimeOffset(2026, 12, 31, 0, 0, 0, TimeSpan.Zero);
        var tracker = new AfkSessionTracker(start, initialLevel: 100, initialResets: 1, initialZen: 1_000_000);
        tracker.RecordRareDrop("Jewel of Bless");
        tracker.RecordDeath();

        var summary = tracker.BuildSummary(start.AddMinutes(30), currentLevel: 250, currentResets: 2, currentZen: 2_500_000);
        Assert.Multiple(() =>
        {
            Assert.That(summary.DurationSeconds, Is.EqualTo(1800));
            Assert.That(summary.LevelsGained, Is.EqualTo(150));
            Assert.That(summary.ResetsGained, Is.EqualTo(1));
            Assert.That(summary.RareDrops, Is.EqualTo(new[] { "Jewel of Bless" }));
            Assert.That(summary.Deaths, Is.EqualTo(1));
            Assert.That(summary.ZenDelta, Is.EqualTo(1_500_000));
        });
    }

    /// <summary>
    /// Real <see cref="Player"/> in a running <see cref="GameContext"/> allocates stat points, ignores Command when
    /// the class has none, caps at max, and stops on switch OFF / Classic OFF / Hub OFF / Dead.
    /// </summary>
    [Test]
    public async ValueTask LivePlayer_TryAllocateStats_RespectsGatesCapsAndDeathAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        player.SelectedCharacter!.LevelUpPoints = 100;

        // Ensure UltimateAutoPlayPlugIn exists in the test GameContext.
        var uapPlugIn = UltimateAutoPlayPlugIn.Get(gameContext) ?? new UltimateAutoPlayPlugIn();
        uapPlugIn.Configuration = new UltimateAutoPlayConfiguration
        {
            Enabled = true,
            AutoStat = UltimateFeatureMode.Free,
        };
        if (UltimateAutoPlayPlugIn.Get(gameContext) is null)
        {
            gameContext.PlugInManager.RegisterPlugInAtPlugInPoint<HNMO.GameLogic.PlugIns.IPlayerStateChangedPlugIn>(uapPlugIn);
        }

        var service = new HumanLoopAutoPlayService(EnabledPolicy);
        var gate = new Mock<IHubFeatureGate>();
        gate.Setup(g => g.IsFeatureAllowed(HumanLoopAutoPlayService.FeatureSwitchKey)).Returns(true);

        var split = new StatAllocationSplit(StrPercent: 40, AgiPercent: 40, VitPercent: 10, EnePercent: 0, CmdPercent: 10);

        // 1. Hub gate OFF -> does nothing.
        gate.Setup(g => g.IsFeatureAllowed(HumanLoopAutoPlayService.FeatureSwitchKey)).Returns(false);
        var hubOff = await service.TryAllocateStatsAsync(player, split, gate.Object).ConfigureAwait(false);
        Assert.That(hubOff.StrAdded + hubOff.AgiAdded, Is.EqualTo(0));
        Assert.That(player.SelectedCharacter.LevelUpPoints, Is.EqualTo(100));

        // 2. Host switch OFF / Classic OFF -> does nothing.
        gate.Setup(g => g.IsFeatureAllowed(HumanLoopAutoPlayService.FeatureSwitchKey)).Returns(true);
        uapPlugIn.Configuration.AutoStat = UltimateFeatureMode.Off;
        var switchOff = await service.TryAllocateStatsAsync(player, split, gate.Object).ConfigureAwait(false);
        Assert.That(switchOff.StrAdded, Is.EqualTo(0));

        uapPlugIn.Configuration.AutoStat = UltimateFeatureMode.Free;
        uapPlugIn.Configuration.Enabled = false; // Classic OFF
        var classicOff = await service.TryAllocateStatsAsync(player, split, gate.Object).ConfigureAwait(false);
        Assert.That(classicOff.StrAdded, Is.EqualTo(0));
        uapPlugIn.Configuration.Enabled = true;

        // 3. Dead player -> does nothing.
        player.IsAlive = false;
        var deadRes = await service.TryAllocateStatsAsync(player, split, gate.Object).ConfigureAwait(false);
        Assert.That(deadRes.StrAdded, Is.EqualTo(0));
        player.IsAlive = true;

        // 4. Real allocation on a class without Command (redistributes CmdPercent across Str/Agi/Vit).
        var beforeStr = player.Attributes![Stats.BaseStrength];
        var beforeAgi = player.Attributes[Stats.BaseAgility];
        var res = await service.TryAllocateStatsAsync(player, split, gate.Object).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(res.CmdAdded, Is.EqualTo(0));
            Assert.That(res.StrAdded + res.AgiAdded + res.VitAdded + res.EneAdded, Is.EqualTo(100));
            Assert.That(player.SelectedCharacter.LevelUpPoints, Is.EqualTo(0));
            Assert.That(player.Attributes[Stats.BaseStrength], Is.EqualTo(beforeStr + res.StrAdded));
            Assert.That(player.Attributes[Stats.BaseAgility], Is.EqualTo(beforeAgi + res.AgiAdded));
        });

        // 5. All stats at max -> stops cleanly without spending or spamming.
        foreach (var stat in player.SelectedCharacter.CharacterClass!.StatAttributes.Where(a => a.IncreasableByPlayer && a.Attribute is not null))
        {
            player.Attributes[stat.Attribute!] = stat.Attribute!.MaximumValue ?? StatLimits.MaximumBaseStat;
        }

        player.SelectedCharacter.LevelUpPoints = 50;
        var fullRes = await service.TryAllocateStatsAsync(player, split, gate.Object).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(fullRes.StrAdded + fullRes.AgiAdded + fullRes.VitAdded + fullRes.EneAdded + fullRes.CmdAdded, Is.EqualTo(0));
            Assert.That(player.SelectedCharacter.LevelUpPoints, Is.EqualTo(50));
        });
    }
}
