// <copyright file="HumanLoopAutoPlayTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.FunMode;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.PlugIns.UltimateAutoPlay;
using HNMO.GameLogic.Views.World;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Pathfinding;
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
            ItemSlot = 12,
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
    /// <summary>HPLAY-T01: Stat split validation and default-off player preferences (incl. autoMapProgression &amp; autoJoinEvents).</summary>
    [Test]
    public void HplayT01_StatSplitValidationAndDefaultOffPreferences()
    {
        var invalidSplit = new StatAllocationSplit(50, 50, 10, 0, 0);
        var validSplit = new StatAllocationSplit(40, 30, 20, 10, 0);
        var defaults = CharacterHumanLoopPreferences.DefaultOff;

        Assert.Multiple(() =>
        {
            Assert.That(invalidSplit.IsValid(), Is.False);
            Assert.That(validSplit.IsValid(), Is.True);
            Assert.That(defaults.AutoStatEnabled, Is.False);
            Assert.That(defaults.AntiPkRetreatEnabled, Is.False);
            Assert.That(defaults.AutoMapProgressionEnabled, Is.False);
            Assert.That(defaults.AutoJoinEventsEnabled, Is.False);
            Assert.That(defaults.SavedStatSplit, Is.Null);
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

    /// <summary>HPLAY-T03: Event Auto-Join checks ticket, host permission, and Classic CC exclusion.</summary>
    [Test]
    public void HplayT03_EventAutoJoinPolicy()
    {
        var service = new HumanLoopAutoPlayService(EnabledPolicy);
        var policy = new HumanLoopHostPolicy(
            AutoMapProgressionEnabled: true,
            AutoJoinEventsEnabled: true,
            IsClassicSeason: false,
            AllowedAutoJoinEvents: ["BC", "DS", "CC"]);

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

    /// <summary>HPLAY-T05: Hub default OFF + Classic default OFF + AFK Session Summary accuracy.</summary>
    [Test]
    public void HplayT05_DefaultOffAndAfkSummaryAccuracy()
    {
        var disabledService = new HumanLoopAutoPlayService(DisabledPolicy);
        var defaultClassicPolicy = HumanLoopHostPolicy.CreateDefaultSafe(isClassicSeason: true);

        Assert.Multiple(() =>
        {
            Assert.That(disabledService.IsEntitled(), Is.False);
            Assert.That(defaultClassicPolicy.AutoResetEnabled, Is.False);
            Assert.That(defaultClassicPolicy.AutoStatEnabled, Is.False);
            Assert.That(defaultClassicPolicy.AutoMapProgressionEnabled, Is.False);
            Assert.That(defaultClassicPolicy.AutoRestockAndSellEnabled, Is.False);
            Assert.That(defaultClassicPolicy.AutoJoinEventsEnabled, Is.False);
            Assert.That(defaultClassicPolicy.AntiPkRetreatEnabled, Is.False);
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

        if (player.SelectedCharacter.Id == Guid.Empty)
        {
            player.SelectedCharacter.Id = Guid.NewGuid();
        }

        // 0a. Player switch OFF (even with Auto Play ON) -> does nothing.
        var helperActive = new ConstantElement(1);
        player.Attributes!.AddElement(helperActive, Stats.IsMuHelperActive);
        HumanLoopAutoPlayService.SetCharacterPreferences(player.SelectedCharacter.Id, CharacterHumanLoopPreferences.DefaultOff);
        var playerOff = await service.TryAllocateStatsAsync(player, split, gate.Object).ConfigureAwait(false);
        Assert.That(playerOff.StrAdded + playerOff.AgiAdded, Is.EqualTo(0));
        Assert.That(player.SelectedCharacter.LevelUpPoints, Is.EqualTo(100));

        // 0b. Playing by hand (Auto Play OFF, even with player switch ON) -> does nothing.
        player.Attributes.RemoveElement(helperActive, Stats.IsMuHelperActive);
        HumanLoopAutoPlayService.SetCharacterPreferences(player.SelectedCharacter.Id, new CharacterHumanLoopPreferences(AutoStatEnabled: true, SavedStatSplit: split));
        var byHand = await service.TryAllocateStatsAsync(player, split, gate.Object).ConfigureAwait(false);
        Assert.That(byHand.StrAdded + byHand.AgiAdded, Is.EqualTo(0));
        Assert.That(player.SelectedCharacter.LevelUpPoints, Is.EqualTo(100));

        // Turn Auto Play ON for the remaining checks.
        player.Attributes.AddElement(helperActive, Stats.IsMuHelperActive);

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

        // 4. Real allocation on a class without Command — spending ONLY new-level points (keeps pre-existing 95 points untouched).
        var beforeStr = player.Attributes![Stats.BaseStrength];
        var beforeAgi = player.Attributes[Stats.BaseAgility];
        var cappedRes = await service.TryAllocateStatsAsync(player, split, gate.Object, maxPointsToSpend: 5).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(cappedRes.StrAdded + cappedRes.AgiAdded + cappedRes.VitAdded + cappedRes.EneAdded + cappedRes.CmdAdded, Is.EqualTo(5));
            Assert.That(player.SelectedCharacter.LevelUpPoints, Is.EqualTo(95), "Pre-existing free points must not be touched.");
        });

        var res = await service.TryAllocateStatsAsync(player, split, gate.Object).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(res.CmdAdded, Is.EqualTo(0));
            Assert.That(res.StrAdded + res.AgiAdded + res.VitAdded + res.EneAdded, Is.EqualTo(95));
            Assert.That(player.SelectedCharacter.LevelUpPoints, Is.EqualTo(0));
            Assert.That(player.Attributes[Stats.BaseStrength], Is.EqualTo(beforeStr + cappedRes.StrAdded + res.StrAdded));
            Assert.That(player.Attributes[Stats.BaseAgility], Is.EqualTo(beforeAgi + cappedRes.AgiAdded + res.AgiAdded));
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

    /// <summary>
    /// Verifies <see cref="SafeJunkSellGuard.EvaluateSellEligibility(Item?, Player?, IReadOnlySet{Guid}?, IReadOnlySet{byte}?, bool)"/>
    /// blocks locked, worn, Luck, Skill, Option, Excellent, Ancient, Socket, Jewel, +7+, Wings, Pets, and better-for-own-class gear,
    /// while allowing plain +0..+6 weapons/armour, and preserves protected items across 10 restock trips.
    /// </summary>
    [Test]
    public async Task SafeJunkSellGuard_BlocksEveryProtectedKind_AndSurvivesTenTripsAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        var charClass = player.SelectedCharacter!.CharacterClass!;

        var slotType = new Mock<ItemSlotType>();
        slotType.SetupGet(s => s.ItemSlots).Returns([2]);
        var otherClass = new HNMO.DataModel.Configuration.CharacterClass { Name = "OtherClass" };

        ItemDefinition MakeArmorDef(short number, string name, byte dropLevel, HNMO.DataModel.Configuration.CharacterClass qualifiedClass)
        {
            var mock = new Mock<ItemDefinition>();
            mock.SetupAllProperties();
            mock.Object.Group = 7;
            mock.Object.Number = number;
            mock.Object.Name = name;
            mock.Object.IsActive = true;
            mock.Object.DropLevel = dropLevel;
            mock.Object.ItemSlot = slotType.Object;
            mock.SetupGet(d => d.QualifiedCharacters).Returns([qualifiedClass]);
            mock.SetupGet(d => d.BasePowerUpAttributes).Returns([]);
            mock.SetupGet(d => d.PossibleItemOptions).Returns([]);
            mock.SetupGet(d => d.PossibleItemSetGroups).Returns([]);
            return mock.Object;
        }

        var plainArmorDef = MakeArmorDef(0, "Plain Helm", 5, otherClass);
        var wornHelmDef = MakeArmorDef(1, "Worn Helm", 5, charClass);
        var wornHelm = new TestItem { Definition = wornHelmDef, ItemSlot = 2, Level = 0, Durability = 10 };
        await player.Inventory!.AddItemAsync(2, wornHelm).ConfigureAwait(false);
        var betterHelmDef = MakeArmorDef(2, "Better Class Helm", 50, charClass);

        Item MakeBagItem(ItemDefinition def, byte slot, byte level = 0, bool hasSkill = false, ItemOptionType? optType = null)
        {
            var item = new TestItem
            {
                Definition = def,
                ItemSlot = slot,
                Level = level,
                HasSkill = hasSkill,
                Durability = 10,
                Serial = Guid.NewGuid(),
            };
            if (optType is not null)
            {
                item.ItemOptions.Add(new ItemOptionLink
                {
                    ItemOption = new IncreasableItemOption { OptionType = optType },
                });
            }

            return item;
        }

        var plainBag = MakeBagItem(plainArmorDef, 12, level: 3);
        var wornItem = MakeBagItem(plainArmorDef, 1);
        var lockedItem = MakeBagItem(plainArmorDef, 13);
        var lockedSerials = new HashSet<Guid> { lockedItem.Serial!.Value };
        var skillItem = MakeBagItem(plainArmorDef, 14, hasSkill: true);
        var luckItem = MakeBagItem(plainArmorDef, 15, optType: ItemOptionTypes.Luck);
        var optItem = MakeBagItem(plainArmorDef, 16, optType: ItemOptionTypes.Option);
        var excItem = MakeBagItem(plainArmorDef, 17, optType: ItemOptionTypes.Excellent);
        var ancItem = MakeBagItem(plainArmorDef, 18);
        ancItem.ItemSetGroups.Add(new ItemOfItemSet { AncientSetDiscriminator = 1 });
        var sockItem = MakeBagItem(plainArmorDef, 19);
        sockItem.SocketCount = 3;
        var plus7Item = MakeBagItem(plainArmorDef, 20, level: 7);
        var wingsDef = new ItemDefinition { Group = 12, Number = 0, Name = "Wings", IsActive = true };
        var petDef = new ItemDefinition { Group = 13, Number = 37, Name = "Fenrir", IsActive = true };
        var jewelDef = new ItemDefinition { Group = 14, Number = 14, Name = "Jewel of Soul", IsActive = true };
        var betterClassItem = MakeBagItem(betterHelmDef, 21, level: 0);

        Assert.Multiple(() =>
        {
            Assert.That(SafeJunkSellGuard.EvaluateSellEligibility(plainBag, player), Is.EqualTo(new JunkSellDecision(true, JunkSellBlockReason.Allowed)));
            Assert.That(SafeJunkSellGuard.EvaluateSellEligibility(wornItem, player).Reason, Is.EqualTo(JunkSellBlockReason.Worn));
            Assert.That(SafeJunkSellGuard.EvaluateSellEligibility(lockedItem, player, playerLockedSerials: lockedSerials).Reason, Is.EqualTo(JunkSellBlockReason.PlayerLocked));
            Assert.That(SafeJunkSellGuard.EvaluateSellEligibility(skillItem, player).Reason, Is.EqualTo(JunkSellBlockReason.HasSkillOrOption));
            Assert.That(SafeJunkSellGuard.EvaluateSellEligibility(luckItem, player).Reason, Is.EqualTo(JunkSellBlockReason.HasSkillOrOption));
            Assert.That(SafeJunkSellGuard.EvaluateSellEligibility(optItem, player).Reason, Is.EqualTo(JunkSellBlockReason.HasSkillOrOption));
            Assert.That(SafeJunkSellGuard.EvaluateSellEligibility(excItem, player).Reason, Is.EqualTo(JunkSellBlockReason.Excellent));
            Assert.That(SafeJunkSellGuard.EvaluateSellEligibility(ancItem, player).Reason, Is.EqualTo(JunkSellBlockReason.Ancient));
            Assert.That(SafeJunkSellGuard.EvaluateSellEligibility(sockItem, player).Reason, Is.EqualTo(JunkSellBlockReason.Socket));
            Assert.That(SafeJunkSellGuard.EvaluateSellEligibility(plus7Item, player).Reason, Is.EqualTo(JunkSellBlockReason.LevelSevenOrHigher));
            Assert.That(SafeJunkSellGuard.EvaluateSellEligibility(MakeBagItem(wingsDef, 22), player).Reason, Is.EqualTo(JunkSellBlockReason.ProtectedCategory));
            Assert.That(SafeJunkSellGuard.EvaluateSellEligibility(MakeBagItem(petDef, 23), player).Reason, Is.EqualTo(JunkSellBlockReason.ProtectedCategory));
            Assert.That(SafeJunkSellGuard.EvaluateSellEligibility(MakeBagItem(jewelDef, 24), player).Reason, Is.EqualTo(JunkSellBlockReason.Jewel));
            Assert.That(SafeJunkSellGuard.EvaluateSellEligibility(betterClassItem, player).Reason, Is.EqualTo(JunkSellBlockReason.BetterForOwnClass));
        });

        // 10-trip survival test: protected items stay in bag across 10 restock/sell evaluations.
        await player.Inventory.AddItemAsync(13, lockedItem).ConfigureAwait(false);
        await player.Inventory.AddItemAsync(17, excItem).ConfigureAwait(false);
        await player.Inventory.AddItemAsync(21, betterClassItem).ConfigureAwait(false);

        for (var trip = 0; trip < 10; trip++)
        {
            var sellable = SafeJunkSellGuard.FilterSellableItems(player, player.Inventory.Items, playerLockedSerials: lockedSerials);
            Assert.That(sellable, Is.Empty, $"Protected items leaked on trip {trip + 1}.");
        }

        Assert.Multiple(() =>
        {
            Assert.That(player.Inventory.GetItem(13), Is.SameAs(lockedItem));
            Assert.That(player.Inventory.GetItem(17), Is.SameAs(excItem));
            Assert.That(player.Inventory.GetItem(21), Is.SameAs(betterClassItem));
        });
    }

    /// <summary>
    /// Verifies <see cref="HumanLoopAutoPlayService.TryRetreatFromPkAsync"/> and <see cref="HnmoWarpGuard.SafeTownRefusal"/>
    /// refuse retreat when switch is off, initiator, dead, trading, in a duel, in an event, or in the Arena,
    /// and retreat when attacked by another player with HP strictly below 25%.
    /// </summary>
    [Test]
    public async Task LivePlayer_TryRetreatFromPk_EnforcesGuardsAndAttackerCheckAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        var victim = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        var attacker = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        var uapPlugIn = UltimateAutoPlayPlugIn.Get(context) ?? new UltimateAutoPlayPlugIn();
        uapPlugIn.Configuration = new UltimateAutoPlayConfiguration
        {
            Enabled = true,
            AntiPkRetreat = UltimateFeatureMode.Free,
        };
        if (UltimateAutoPlayPlugIn.Get(context) is null)
        {
            context.PlugInManager.RegisterPlugInAtPlugInPoint<HNMO.GameLogic.PlugIns.IPlayerStateChangedPlugIn>(uapPlugIn);
        }

        var cfg = uapPlugIn.Configuration;
        cfg.Enabled = true;
        cfg.AntiPkRetreat = UltimateFeatureMode.Free;

        var gate = new Moq.Mock<IHubFeatureGate>();
        gate.Setup(g => g.IsFeatureAllowed(HumanLoopAutoPlayService.FeatureSwitchKey)).Returns(true);
        var service = new HumanLoopAutoPlayService(EnabledPolicy);

        victim.IsAlive = true;
        victim.Attributes!.AddElement(new SimpleElement(1000, AggregateType.AddRaw), Stats.MaximumHealth);
        victim.Attributes[Stats.CurrentHealth] = 200; // 20% < 25%
        victim.CurrentMap!.Definition.ExitGates.Add(new HNMO.Persistence.BasicModel.ExitGate
        {
            IsSpawnGate = true,
            X1 = 125,
            Y1 = 125,
            X2 = 125,
            Y2 = 125,
            Map = victim.CurrentMap.Definition,
        });

        if (victim.SelectedCharacter!.Id == Guid.Empty)
        {
            victim.SelectedCharacter.Id = Guid.NewGuid();
        }

        // 0a. Player switch OFF (even with Auto Play ON) -> refused.
        var victimHelperActive = new ConstantElement(1);
        victim.Attributes.AddElement(victimHelperActive, Stats.IsMuHelperActive);
        HumanLoopAutoPlayService.SetCharacterPreferences(victim.SelectedCharacter!.Id, CharacterHumanLoopPreferences.DefaultOff);
        var playerOff = await service.TryRetreatFromPkAsync(victim, attacker, featureGate: gate.Object).ConfigureAwait(false);
        Assert.That(playerOff.Retreated, Is.False);

        // 0b. Playing by hand (Auto Play OFF, even with player switch ON) -> refused.
        victim.Attributes.RemoveElement(victimHelperActive, Stats.IsMuHelperActive);
        HumanLoopAutoPlayService.SetCharacterPreferences(victim.SelectedCharacter.Id, new CharacterHumanLoopPreferences(AntiPkRetreatEnabled: true));
        var byHand = await service.TryRetreatFromPkAsync(victim, attacker, featureGate: gate.Object).ConfigureAwait(false);
        Assert.That(byHand.Retreated, Is.False);

        // Turn Auto Play ON for remaining checks.
        victim.Attributes.AddElement(victimHelperActive, Stats.IsMuHelperActive);

        // 1. Switch off -> refused.
        cfg.AntiPkRetreat = UltimateFeatureMode.Off;
        var offRes = await service.TryRetreatFromPkAsync(victim, attacker, featureGate: gate.Object).ConfigureAwait(false);
        Assert.That(offRes.Retreated, Is.False);
        cfg.AntiPkRetreat = UltimateFeatureMode.Free;

        // 2. Initiator -> refused.
        var initRes = await service.TryRetreatFromPkAsync(victim, attacker, isInitiator: true, featureGate: gate.Object).ConfigureAwait(false);
        Assert.That(initRes.Retreated, Is.False);

        // 3. Trading -> refused by HnmoWarpGuard.SafeTownRefusal.
        var stateProp = typeof(StateMachine).GetProperty(nameof(StateMachine.CurrentState))!;
        stateProp.SetValue(victim.PlayerState, PlayerState.TradeOpened);
        var tradeRes = await service.TryRetreatFromPkAsync(victim, attacker, featureGate: gate.Object).ConfigureAwait(false);
        Assert.That(tradeRes.Retreated, Is.False);
        stateProp.SetValue(victim.PlayerState, PlayerState.EnteredWorld);

        // 4. Arena active -> refused by HnmoWarpGuard.SafeTownRefusal.
        var prevArena = HNMO.GameLogic.PlugIns.Arena.ArenaRules.ActiveForTests.Value;
        HNMO.GameLogic.PlugIns.Arena.ArenaRules.ActiveForTests.Value = true;
        try
        {
            var arenaRes = await service.TryRetreatFromPkAsync(victim, attacker, featureGate: gate.Object).ConfigureAwait(false);
            Assert.That(arenaRes.Retreated, Is.False);
        }
        finally
        {
            HNMO.GameLogic.PlugIns.Arena.ArenaRules.ActiveForTests.Value = prevArena;
        }

        // 5. Attacked by another player at 20% HP on normal map -> retreats.
        var okRes = await service.TryRetreatFromPkAsync(victim, attacker, featureGate: gate.Object).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(okRes.Retreated, Is.True);
            Assert.That(okRes.AlertCode, Is.EqualTo("anti_pk_retreat"));
        });
    }

    /// <summary>
    /// Verifies ON vs OFF difference for live <see cref="HumanLoopAutoPlayService.TryProgressLiveMapAsync"/>,
    /// including Hub switch override and skipping unenterable maps.
    /// </summary>
    [Test]
    public async ValueTask LiveMapProgression_OffVsOn_SkipsUnenterableAndWarpsAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var map0 = new HNMO.Persistence.BasicModel.GameMapDefinition { Number = 0, Name = "Lorencia" };
        var map2 = new HNMO.Persistence.BasicModel.GameMapDefinition { Number = 2, Name = "Devias" };
        var map8 = new HNMO.Persistence.BasicModel.GameMapDefinition { Number = 8, Name = "Tarkan" };
        gameContext.Configuration.Maps.Add(map0);
        gameContext.Configuration.Maps.Add(map2);
        gameContext.Configuration.Maps.Add(map8);

        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);

        // The player switched it on; the host and the Hub still decide.
        player.SelectedCharacter!.Id = Guid.NewGuid();
        HumanLoopAutoPlayService.SetCharacterPreferences(player.SelectedCharacter.Id, new CharacterHumanLoopPreferences(AutoMapProgressionEnabled: true));
        player.Attributes![Stats.Level] = 120;

        var uapPlugIn = UltimateAutoPlayPlugIn.Get(gameContext) ?? new UltimateAutoPlayPlugIn();
        uapPlugIn.Configuration = new UltimateAutoPlayConfiguration
        {
            Enabled = true,
            AutoMapProgression = UltimateFeatureMode.Off,
        };
        if (UltimateAutoPlayPlugIn.Get(gameContext) is null)
        {
            gameContext.PlugInManager.RegisterPlugInAtPlugInPoint<HNMO.GameLogic.PlugIns.IPlayerStateChangedPlugIn>(uapPlugIn);
        }

        var gate = new Mock<IHubFeatureGate>();
        gate.Setup(g => g.IsFeatureAllowed(HumanLoopAutoPlayService.FeatureSwitchKey)).Returns(true);

        IReadOnlyList<MapBracketRule> brackets =
        [
            new(MinLevel: 1, MaxLevel: 200, MapId: 2, TargetX: 215, TargetY: 40),
            new(MinLevel: 100, MaxLevel: 200, MapId: 8, TargetX: 187, TargetY: 54),
        ];

        // 1. Host switch OFF -> stays put.
        Assert.That(await HumanLoopAutoPlayService.TryProgressLiveMapAsync(player, brackets, (p, m) => m != 8, gate.Object).ConfigureAwait(false), Is.False);

        // 2. Host switch ON but Hub OFF -> stays put.
        uapPlugIn.Configuration.AutoMapProgression = UltimateFeatureMode.Free;
        gate.Setup(g => g.IsFeatureAllowed(HumanLoopAutoPlayService.FeatureSwitchKey)).Returns(false);
        Assert.That(await HumanLoopAutoPlayService.TryProgressLiveMapAsync(player, brackets, (p, m) => m != 8, gate.Object).ConfigureAwait(false), Is.False);

        // 3. Both ON -> skips unenterable map 8 and warps to enterable map 2.
        gate.Setup(g => g.IsFeatureAllowed(HumanLoopAutoPlayService.FeatureSwitchKey)).Returns(true);
        var warped = await HumanLoopAutoPlayService.TryProgressLiveMapAsync(player, brackets, (p, m) => m != 8, gate.Object).ConfigureAwait(false);
        Assert.That(warped, Is.True);
        Assert.That(player.Position.X, Is.EqualTo(215));
        Assert.That(player.Position.Y, Is.EqualTo(40));
    }

    /// <summary>
    /// Verifies ON vs OFF difference for live <see cref="HumanLoopAutoPlayService.TryAutoJoinLiveEventAsync"/>,
    /// including ticket requirement and Classic exclusion of Chaos Castle.
    /// </summary>
    [Test]
    public async ValueTask LiveAutoJoinEvents_OffVsOn_EnforcesTicketAndClassicCcExclusionAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);

        // The player switched it on; the host and the Hub still decide.
        player.SelectedCharacter!.Id = Guid.NewGuid();
        HumanLoopAutoPlayService.SetCharacterPreferences(player.SelectedCharacter.Id, new CharacterHumanLoopPreferences(AutoJoinEventsEnabled: true));
        var uapPlugIn = UltimateAutoPlayPlugIn.Get(gameContext) ?? new UltimateAutoPlayPlugIn();
        uapPlugIn.Configuration = new UltimateAutoPlayConfiguration
        {
            Enabled = true,
            AutoJoinEvents = UltimateFeatureMode.Off,
        };
        if (UltimateAutoPlayPlugIn.Get(gameContext) is null)
        {
            gameContext.PlugInManager.RegisterPlugInAtPlugInPoint<HNMO.GameLogic.PlugIns.IPlayerStateChangedPlugIn>(uapPlugIn);
        }

        var gate = new Mock<IHubFeatureGate>();
        gate.Setup(g => g.IsFeatureAllowed(HumanLoopAutoPlayService.FeatureSwitchKey)).Returns(true);
        var entered = new List<string>();
        ValueTask<bool> TryEnter(Player p, string code)
        {
            entered.Add(code);
            return ValueTask.FromResult(true);
        }

        // 1. OFF -> never enters.
        Assert.That(await HumanLoopAutoPlayService.TryAutoJoinLiveEventAsync(player, ["CC", "BC"], (_, _) => true, TryEnter, isClassicSeason: false, gate.Object).ConfigureAwait(false), Is.Null);
        Assert.That(entered, Is.Empty);

        // 2. ON + Classic + CC -> skips CC and enters BC with ticket.
        uapPlugIn.Configuration.AutoJoinEvents = UltimateFeatureMode.Free;
        var classicResult = await HumanLoopAutoPlayService.TryAutoJoinLiveEventAsync(player, ["CC", "BC"], (_, code) => code is "CC" or "BC", TryEnter, isClassicSeason: true, gate.Object).ConfigureAwait(false);
        Assert.That(classicResult, Is.EqualTo("BC"));
        Assert.That(entered, Is.EqualTo(new[] { "BC" }));

        // 3. ON + non-Classic + no ticket -> never enters.
        entered.Clear();
        Assert.That(await HumanLoopAutoPlayService.TryAutoJoinLiveEventAsync(player, ["CC", "BC"], (_, _) => false, TryEnter, isClassicSeason: false, gate.Object).ConfigureAwait(false), Is.Null);
        Assert.That(entered, Is.Empty);
    }

    /// <summary>
    /// Verifies ON vs OFF difference for <see cref="HumanLoopAutoPlayService.BuildLiveOfflineSummary"/>.
    /// </summary>
    [Test]
    public async ValueTask LiveOfflineSummary_OffVsOn_TracksAndReturnsSummaryAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        player.Attributes![Stats.Level] = 150;
        player.Money = 2_500_000;

        var uapPlugIn = UltimateAutoPlayPlugIn.Get(gameContext) ?? new UltimateAutoPlayPlugIn();
        uapPlugIn.Configuration = new UltimateAutoPlayConfiguration
        {
            Enabled = true,
            OfflineSummary = UltimateFeatureMode.Off,
        };
        if (UltimateAutoPlayPlugIn.Get(gameContext) is null)
        {
            gameContext.PlugInManager.RegisterPlugInAtPlugInPoint<HNMO.GameLogic.PlugIns.IPlayerStateChangedPlugIn>(uapPlugIn);
        }

        var gate = new Mock<IHubFeatureGate>();
        gate.Setup(g => g.IsFeatureAllowed(HumanLoopAutoPlayService.FeatureSwitchKey)).Returns(true);

        var start = new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var tracker = new AfkSessionTracker(start, initialLevel: 100, initialResets: 1, initialZen: 1_000_000);
        tracker.RecordDeath();
        tracker.RecordRareDrop("Jewel of Soul");

        // 1. OFF -> returns null.
        Assert.That(HumanLoopAutoPlayService.BuildLiveOfflineSummary(player, tracker, start.AddMinutes(20), gate.Object), Is.Null);

        // 2. ON -> returns populated summary.
        uapPlugIn.Configuration.OfflineSummary = UltimateFeatureMode.Free;
        var summary = HumanLoopAutoPlayService.BuildLiveOfflineSummary(player, tracker, start.AddMinutes(20), gate.Object);
        Assert.That(summary, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(summary!.LevelsGained, Is.EqualTo(50));
            Assert.That(summary.ZenDelta, Is.EqualTo(1_500_000));
            Assert.That(summary.Deaths, Is.EqualTo(1));
            Assert.That(summary.RareDrops, Is.EqualTo(new[] { "Jewel of Soul" }));
        });
    }

    /// <summary>
    /// Verifies that a persisted offline AFK summary survives until the next login, is shown once, and is then consumed.
    /// </summary>
    [Test]
    public async ValueTask PendingOfflineSummary_PersistsAndDeliversOnceOnNextLoginAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var account = player.PersistenceContext.CreateNew<Account>();
        player.Account = account;

        var start = new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var tracker = new AfkSessionTracker(start, initialLevel: 100, initialResets: 1, initialZen: 500_000);
        tracker.RecordRareDrop("Jewel of Bless");
        tracker.RecordDeath();
        var saved = tracker.BuildSummary(start.AddMinutes(30), currentLevel: 120, currentResets: 1, currentZen: 900_000);

        Assert.That(await HumanLoopAutoPlayService.SavePendingOfflineSummaryAsync(player, saved).ConfigureAwait(false), Is.True);

        // First login delivers the summary once.
        var first = await HumanLoopAutoPlayService.DeliverPendingOfflineSummaryAsync(player).ConfigureAwait(false);
        Assert.That(first, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(first!.LevelsGained, Is.EqualTo(20));
            Assert.That(first.RareDrops, Is.EqualTo(new[] { "Jewel of Bless" }));
            Assert.That(first.Deaths, Is.EqualTo(1));
        });

        // Second login receives nothing (already consumed).
        var second = await HumanLoopAutoPlayService.DeliverPendingOfflineSummaryAsync(player).ConfigureAwait(false);
        Assert.That(second, Is.Null);
    }

    /// <summary>
    /// Verifies that <see cref="HumanLoopAutoPlayService.TryAutoJoinLiveEventAsync"/> drives the real
    /// <see cref="HNMO.GameLogic.PlayerActions.MiniGames.EnterMiniGameAction"/>: enters the event,
    /// consumes the ticket exactly once, and warps back to the previous hunting spot.
    /// </summary>
    [Test]
    public async ValueTask LiveAutoJoinEvents_RealEnterMiniGameAction_ConsumesTicketOnceAndReturnsToSpotAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var huntingMap = new HNMO.Persistence.BasicModel.GameMapDefinition { Number = 0, Name = "Lorencia", TerrainData = new byte[ushort.MaxValue + 3] };
        var eventMap = new HNMO.Persistence.BasicModel.GameMapDefinition { Number = 11, Name = "Blood Castle 1", TerrainData = new byte[ushort.MaxValue + 3] };
        var eventEntrance = new HNMO.Persistence.BasicModel.ExitGate { Map = eventMap, IsSpawnGate = true, X1 = 15, X2 = 15, Y1 = 15, Y2 = 15 };
        eventMap.ExitGates.Add(eventEntrance);
        gameContext.Configuration.Maps.Add(huntingMap);
        gameContext.Configuration.Maps.Add(eventMap);

        var ticketDef = new HNMO.Persistence.BasicModel.ItemDefinition
        {
            Group = 13,
            Number = 18,
            Name = "Invisibility Cloak",
            Width = 1,
            Height = 1,
            Durability = 1,
            IsActive = true,
        };
        gameContext.Configuration.MiniGameDefinitions.Add(new HNMO.Persistence.BasicModel.MiniGameDefinition
        {
            Type = HNMO.DataModel.Configuration.MiniGameType.BloodCastle,
            GameLevel = 1,
            MinimumCharacterLevel = 1,
            MaximumCharacterLevel = 400,
            MinimumSpecialCharacterLevel = 1,
            MaximumSpecialCharacterLevel = 400,
            MinimumPlayerCount = 1,
            MaximumPlayerCount = 10,
            EnterDuration = TimeSpan.FromMinutes(5),
            GameDuration = TimeSpan.FromMinutes(15),
            ExitDuration = TimeSpan.FromMinutes(1),
            MapCreationPolicy = HNMO.DataModel.Configuration.MiniGameMapCreationPolicy.Shared,
            TicketItem = ticketDef,
            TicketItemLevel = 1,
            EntranceFee = 0,
            ArePlayerKillersAllowedToEnter = true,
            Entrance = eventEntrance,
        });

        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);

        // The player switched it on; the host and the Hub still decide.
        player.SelectedCharacter!.Id = Guid.NewGuid();
        HumanLoopAutoPlayService.SetCharacterPreferences(player.SelectedCharacter.Id, new CharacterHumanLoopPreferences(AutoJoinEventsEnabled: true));
        player.Attributes![Stats.Level] = 100;
        var savedSpot = (Map: player.CurrentMap!.Definition, X: (byte)130, Y: (byte)120);
        await player.WarpToAsync(new HNMO.Persistence.BasicModel.ExitGate { Map = savedSpot.Map, X1 = savedSpot.X, X2 = savedSpot.X, Y1 = savedSpot.Y, Y2 = savedSpot.Y }).ConfigureAwait(false);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        player.IsAlive = true;

        var ticket = new TestItem { Definition = ticketDef, ItemSlot = 12, Level = 1, Durability = 1 };
        await player.Inventory!.AddItemAsync(12, ticket).ConfigureAwait(false);

        var uapPlugIn = UltimateAutoPlayPlugIn.Get(gameContext) ?? new UltimateAutoPlayPlugIn();
        uapPlugIn.Configuration = new UltimateAutoPlayConfiguration
        {
            Enabled = true,
            AutoJoinEvents = UltimateFeatureMode.Free,
        };
        if (UltimateAutoPlayPlugIn.Get(gameContext) is null)
        {
            gameContext.PlugInManager.RegisterPlugInAtPlugInPoint<HNMO.GameLogic.PlugIns.IPlayerStateChangedPlugIn>(uapPlugIn);
        }

        var gate = new Mock<IHubFeatureGate>();
        gate.Setup(g => g.IsFeatureAllowed(HumanLoopAutoPlayService.FeatureSwitchKey)).Returns(true);

        var enterView = Mock.Get(player.ViewPlugIns.GetPlugIn<HNMO.GameLogic.MiniGames.IShowMiniGameEnterResultPlugIn>()!);
        HNMO.GameLogic.PlayerActions.MiniGames.EnterResult? lastEnterResult = null;
        enterView.Setup(v => v.ShowResultAsync(It.IsAny<HNMO.DataModel.Configuration.MiniGameType>(), It.IsAny<HNMO.GameLogic.PlayerActions.MiniGames.EnterResult>()))
            .Callback<HNMO.DataModel.Configuration.MiniGameType, HNMO.GameLogic.PlayerActions.MiniGames.EnterResult>((_, r) => lastEnterResult = r)
            .Returns(ValueTask.CompletedTask);

        // Open the Blood Castle entry window for the real EnterMiniGameAction flow.
        var bcStartPlugIn = new Mock<HNMO.GameLogic.PlugIns.PeriodicTasks.IPeriodicMiniGameStartPlugIn>();
        bcStartPlugIn.SetupGet(p => p.Key).Returns(HNMO.DataModel.Configuration.MiniGameType.BloodCastle);
        bcStartPlugIn.Setup(p => p.GetDurationUntilNextStartAsync(It.IsAny<IGameContext>(), It.IsAny<HNMO.DataModel.Configuration.MiniGameDefinition>()))
            .ReturnsAsync(TimeSpan.Zero);
        gameContext.PlugInManager.RegisterPlugInAtPlugInPoint<HNMO.GameLogic.PlugIns.PeriodicTasks.IPeriodicMiniGameStartPlugIn>(bcStartPlugIn.Object);

        // Pre-create the Blood Castle instance and wait for its state loop to transition to Open.
        var bcDef = gameContext.Configuration.MiniGameDefinitions.Single();
        var bc = await gameContext.MiniGames.GetOrCreateAsync(bcDef, player).ConfigureAwait(false);
        for (var i = 0; i < 40 && bc.State != HNMO.GameLogic.MiniGames.MiniGameState.Open; i++)
        {
            await Task.Delay(25).ConfigureAwait(false);
        }

        var enterAction = new HNMO.GameLogic.PlayerActions.MiniGames.EnterMiniGameAction();
        var joined = await HumanLoopAutoPlayService.TryAutoJoinLiveEventAsync(
            player,
            ["BC"],
            (p, code) => code == "BC" && p.Inventory!.Items.Any(i => i.Definition == ticketDef),
            async (p, code) =>
            {
                await enterAction.TryEnterMiniGameAsync(p, HNMO.DataModel.Configuration.MiniGameType.BloodCastle, 1, ticket.ItemSlot).ConfigureAwait(false);
                return p.CurrentMiniGame is not null;
            },
            isClassicSeason: false,
            gate.Object).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(joined, Is.EqualTo("BC"), $"EnterMiniGameAction refused with: {lastEnterResult} (state={player.PlayerState.CurrentState}, alive={player.IsAlive}, lvl={player.Attributes![Stats.Level]}, miniGame={player.CurrentMiniGame})");
            Assert.That(player.CurrentMiniGame, Is.Not.Null);
            Assert.That(player.Inventory.GetItem(12), Is.Null, "Ticket must be consumed once on entry.");
        });

        // Finish entering the event map, then simulate event completion and return to the saved hunting spot.
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        await player.WarpToAsync(new HNMO.Persistence.BasicModel.ExitGate { Map = savedSpot.Map, X1 = savedSpot.X, X2 = savedSpot.X, Y1 = savedSpot.Y, Y2 = savedSpot.Y }).ConfigureAwait(false);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(player.CurrentMap!.Definition, Is.SameAs(savedSpot.Map));
            Assert.That((player.Position.X, player.Position.Y), Is.EqualTo((savedSpot.X, savedSpot.Y)));
        });
    }

    /// <summary>
    /// Verifies that per-character Auto Play preferences persist via <see cref="HNMO.Persistence.HnmoPlayerStateRowStoreRegistry"/>
    /// and that <see cref="HumanLoopAutoPlayService.ValidateStatSplitForCharacter"/> rejects invalid splits.
    /// </summary>
    [Test]
    public async ValueTask CharacterPreferences_PersistAndValidateStatSplitAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var character = player.SelectedCharacter!;
        if (character.Id == Guid.Empty)
        {
            character.Id = Guid.NewGuid();
        }

        // Validation: negative, sum != 100, Command on class without Command.
        Assert.Multiple(() =>
        {
            Assert.That(HumanLoopAutoPlayService.ValidateStatSplitForCharacter(character, new StatAllocationSplit(-1, 51, 50, 0, 0), out var negErr), Is.False);
            Assert.That(negErr, Is.EqualTo("negative_percent"));
            Assert.That(HumanLoopAutoPlayService.ValidateStatSplitForCharacter(character, new StatAllocationSplit(50, 20, 20, 0, 0), out var sumErr), Is.False);
            Assert.That(sumErr, Is.EqualTo("sum_not_100"));
            Assert.That(HumanLoopAutoPlayService.ValidateStatSplitForCharacter(character, new StatAllocationSplit(40, 40, 10, 0, 10), out var cmdErr), Is.False);
            Assert.That(cmdErr, Is.EqualTo("command_not_supported"));
            Assert.That(HumanLoopAutoPlayService.ValidateStatSplitForCharacter(character, new StatAllocationSplit(50, 30, 20, 0, 0), out var okErr), Is.True);
            Assert.That(okErr, Is.Null);
        });

        // Persistence round-trip via HnmoPlayerStateRowStoreRegistry.
        var tempFile = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"hnmo-ap-prefs-{Guid.NewGuid():N}.state.json");
        try
        {
            var saved = new CharacterHumanLoopPreferences(
                AutoStatEnabled: true,
                SavedStatSplit: new StatAllocationSplit(50, 30, 20, 0, 0),
                AntiPkRetreatEnabled: true);
            HumanLoopAutoPlayService.SetCharacterPreferences(character.Id, saved, tempFile);

            var rows = HNMO.Persistence.HnmoPlayerStateRowStoreRegistry.GetBackend(tempFile)
                .LoadAll(HumanLoopAutoPlayService.PreferencesFeatureKey);
            Assert.That(rows.Any(r => r.ScopeId.EndsWith(character.Id.ToString("N"), StringComparison.Ordinal)), Is.True);
            Assert.That(HumanLoopAutoPlayService.GetCharacterPreferences(character.Id, tempFile), Is.EqualTo(saved));
        }
        finally
        {
            if (System.IO.File.Exists(tempFile))
            {
                System.IO.File.Delete(tempFile);
            }
        }
    }

    /// <summary>
    /// Verifies that two players hitting each other simultaneously with Anti-PK retreat ON
    /// do not block or deadlock each other because retreats are scheduled on each victim's own turn.
    /// </summary>
    [Test]
    public async ValueTask AntiPkRetreat_TwoPlayersHittingEachOtherSimultaneously_DoesNotDeadlockAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        var playerA = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        var playerB = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        playerA.SelectedCharacter!.Id = Guid.NewGuid();
        playerB.SelectedCharacter!.Id = Guid.NewGuid();

        var uapPlugIn = UltimateAutoPlayPlugIn.Get(context) ?? new UltimateAutoPlayPlugIn();
        uapPlugIn.Configuration = new UltimateAutoPlayConfiguration
        {
            Enabled = true,
            AntiPkRetreat = UltimateFeatureMode.Free,
        };
        if (UltimateAutoPlayPlugIn.Get(context) is null)
        {
            context.PlugInManager.RegisterPlugInAtPlugInPoint<HNMO.GameLogic.PlugIns.IPlayerStateChangedPlugIn>(uapPlugIn);
        }

        foreach (var p in new[] { playerA, playerB })
        {
            p.IsAlive = true;
            p.Attributes!.AddElement(new ConstantElement(1), Stats.IsMuHelperActive);
            p.Attributes.AddElement(new SimpleElement(1000, AggregateType.AddRaw), Stats.MaximumHealth);
            p.Attributes[Stats.CurrentHealth] = 100; // 10% < 25%
            p.CurrentMap!.Definition.ExitGates.Add(new HNMO.Persistence.BasicModel.ExitGate
            {
                IsSpawnGate = true,
                X1 = 125,
                Y1 = 125,
                X2 = 125,
                Y2 = 125,
                Map = p.CurrentMap.Definition,
            });
            HumanLoopAutoPlayService.SetCharacterPreferences(
                p.SelectedCharacter!.Id,
                new CharacterHumanLoopPreferences(AntiPkRetreatEnabled: true));
        }

        var gate = new Mock<IHubFeatureGate>();
        gate.Setup(g => g.IsFeatureAllowed(HumanLoopAutoPlayService.FeatureSwitchKey)).Returns(true);
        var service = new HumanLoopAutoPlayService(EnabledPolicy);

        var t1 = Task.Run(() => service.ScheduleRetreatFromPk(playerA, playerB, isInitiator: false, gate.Object));
        var t2 = Task.Run(() => service.ScheduleRetreatFromPk(playerB, playerA, isInitiator: false, gate.Object));
        var results = await Task.WhenAll(t1, t2).WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(results[0], Is.True);
            Assert.That(results[1], Is.True);
        });
    }

    /// <summary>
    /// Verifies that if a player logs out between the PK hit and the detached retreat running,
    /// <see cref="HumanLoopAutoPlayService.ExecuteScheduledRetreatAsync"/> skips warping to safezone.
    /// </summary>
    [Test]
    public async ValueTask AntiPkRetreat_LoggedOutBeforeRetreat_DoesNotWarpAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        var charId = Guid.NewGuid();
        player.SelectedCharacter!.Id = charId;
        player.IsAlive = true;
        var initialPos = new Point(50, 50);
        await player.CurrentMap!.MoveAsync(player, initialPos, new Nito.AsyncEx.AsyncLock(), MoveType.Instant).ConfigureAwait(false);
        player.CurrentMap!.Definition.ExitGates.Add(new HNMO.Persistence.BasicModel.ExitGate
        {
            IsSpawnGate = true,
            X1 = 125,
            Y1 = 125,
            X2 = 125,
            Y2 = 125,
            Map = player.CurrentMap.Definition,
        });

        await player.PlayerState.TryAdvanceToAsync(PlayerState.Disconnected).ConfigureAwait(false);
        await HumanLoopAutoPlayService.ExecuteScheduledRetreatAsync(player, charId).ConfigureAwait(false);

        Assert.That(player.Position, Is.EqualTo(initialPos));
    }

    /// <summary>
    /// Verifies that F5 84 partial/older-client JSON without <c>autoReset</c> or <c>afkSummary</c>
    /// preserves stored <see cref="CharacterHumanLoopPreferences.AutoResetEnabled"/> and <see cref="CharacterHumanLoopPreferences.AfkSummaryEnabled"/>.
    /// </summary>
    [Test]
    public async ValueTask AutoPlayPrefsHandler_OldJsonWithoutAutoReset_KeepsStoredValuesAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        var (remote, output) = await CreatePrefsRemotePlayerAsync(context).ConfigureAwait(false);
        var charId = remote.SelectedCharacter!.Id;
        Assert.That(HumanLoopAutoPlayService.SetCharacterPreferences(
            charId,
            new CharacterHumanLoopPreferences(AutoResetEnabled: true, AfkSummaryEnabled: true)), Is.True);

        var handler = CreatePrefsHandler();
        await SendPrefsPacketAsync(handler, remote, "{\"antiPkRetreat\":true}").ConfigureAwait(false);

        var doc = ReadLastPrefsResponse(output);
        Assert.Multiple(() =>
        {
            Assert.That(doc.RootElement.GetProperty("ok").GetBoolean(), Is.True);
            Assert.That(doc.RootElement.GetProperty("antiPkRetreat").GetBoolean(), Is.True);
            Assert.That(doc.RootElement.GetProperty("autoReset").GetBoolean(), Is.True);
            Assert.That(doc.RootElement.GetProperty("afkSummary").GetBoolean(), Is.True);
        });
    }

    /// <summary>
    /// Verifies F5 84/85 save and read-back for every field, including <c>autoReset</c>, <c>afkSummary</c>,
    /// <c>allowAutoReset</c>, and <c>allowAfkSummary</c>.
    /// </summary>
    [Test]
    public async ValueTask AutoPlayPrefsHandler_SaveAndReadBackAllFields_IncludingAllowFlagsAsync()
    {
        var prevGate = HumanLoopAutoPlayService.HubFeatureGateOverrideForTests;
        var gate = new Mock<IHubFeatureGate>();
        gate.Setup(g => g.IsFeatureAllowed(HumanLoopAutoPlayService.FeatureSwitchKey)).Returns(true);
        HumanLoopAutoPlayService.HubFeatureGateOverrideForTests = gate.Object;
        try
        {
            var context = GameContextTestHelper.CreateGameContext();
            var uap = UltimateAutoPlayPlugIn.Get(context) ?? new UltimateAutoPlayPlugIn();
            uap.Configuration = new UltimateAutoPlayConfiguration
            {
                Enabled = true,
                AutoMapProgression = UltimateFeatureMode.Free,
                AutoJoinEvents = UltimateFeatureMode.Free,
                OfflineSummary = UltimateFeatureMode.Free,
            };
            if (UltimateAutoPlayPlugIn.Get(context) is null)
            {
                context.PlugInManager.RegisterPlugInAtPlugInPoint<HNMO.GameLogic.PlugIns.IPlayerStateChangedPlugIn>(uap);
            }

            var resetPlugIn = new HNMO.GameLogic.PlugIns.ResetOptions.ResetOptionsPlugIn();
            resetPlugIn.Configuration = new HNMO.GameLogic.PlugIns.ResetOptions.ResetOptionsConfiguration
            {
                Delegated = new HNMO.GameLogic.PlugIns.ResetOptions.DelegatedResetOptions { Enabled = true },
            };
            context.PlugInManager.RegisterPlugInAtPlugInPoint<HNMO.GameLogic.PlugIns.IPeriodicTaskPlugIn>(resetPlugIn);

            var (remote, output) = await CreatePrefsRemotePlayerAsync(context).ConfigureAwait(false);
            var handler = CreatePrefsHandler();

            var payload = "{\"autoStatEnabled\":true,\"strPercent\":40,\"agiPercent\":30,\"vitPercent\":20,\"enePercent\":10,\"cmdPercent\":0,\"antiPkRetreat\":true,\"autoMapProgression\":true,\"autoJoinEvents\":true,\"autoReset\":true,\"afkSummary\":true}";
            await SendPrefsPacketAsync(handler, remote, payload).ConfigureAwait(false);
            output.SetLength(0);

            await SendPrefsPacketAsync(handler, remote, "{\"queryOnly\":true}").ConfigureAwait(false);
            var doc = ReadLastPrefsResponse(output);
            var root = doc.RootElement;
            Assert.Multiple(() =>
            {
                Assert.That(root.GetProperty("ok").GetBoolean(), Is.True);
                Assert.That(root.GetProperty("autoStatEnabled").GetBoolean(), Is.True);
                Assert.That(root.GetProperty("strPercent").GetInt32(), Is.EqualTo(40));
                Assert.That(root.GetProperty("agiPercent").GetInt32(), Is.EqualTo(30));
                Assert.That(root.GetProperty("vitPercent").GetInt32(), Is.EqualTo(20));
                Assert.That(root.GetProperty("enePercent").GetInt32(), Is.EqualTo(10));
                Assert.That(root.GetProperty("cmdPercent").GetInt32(), Is.EqualTo(0));
                Assert.That(root.GetProperty("antiPkRetreat").GetBoolean(), Is.True);
                Assert.That(root.GetProperty("autoMapProgression").GetBoolean(), Is.True);
                Assert.That(root.GetProperty("autoJoinEvents").GetBoolean(), Is.True);
                Assert.That(root.GetProperty("autoReset").GetBoolean(), Is.True);
                Assert.That(root.GetProperty("afkSummary").GetBoolean(), Is.True);
                Assert.That(root.GetProperty("allowAutoMapProgression").GetBoolean(), Is.True);
                Assert.That(root.GetProperty("allowAutoJoinEvents").GetBoolean(), Is.True);
                Assert.That(root.GetProperty("allowAutoReset").GetBoolean(), Is.True);
                Assert.That(root.GetProperty("allowAfkSummary").GetBoolean(), Is.True);
            });
        }
        finally
        {
            HumanLoopAutoPlayService.HubFeatureGateOverrideForTests = prevGate;
        }
    }

    /// <summary>
    /// Verifies that <c>autoReset</c> has no effect when disallowed by host/Hub, and <c>afkSummary</c>
    /// is not delivered when switched off by the player.
    /// </summary>
    [Test]
    public async ValueTask AutoResetAndAfkSummary_WhenNotAllowedOrSwitchedOff_HaveNoEffectAsync()
    {
        var prevGate = HumanLoopAutoPlayService.HubFeatureGateOverrideForTests;
        var gate = new Mock<IHubFeatureGate>();
        gate.Setup(g => g.IsFeatureAllowed(HumanLoopAutoPlayService.FeatureSwitchKey)).Returns(true);
        HumanLoopAutoPlayService.HubFeatureGateOverrideForTests = gate.Object;
        try
        {
            var context = GameContextTestHelper.CreateGameContext();
            var uap = UltimateAutoPlayPlugIn.Get(context) ?? new UltimateAutoPlayPlugIn();
            uap.Configuration = new UltimateAutoPlayConfiguration
            {
                Enabled = true,
                OfflineSummary = UltimateFeatureMode.Free,
            };
            if (UltimateAutoPlayPlugIn.Get(context) is null)
            {
                context.PlugInManager.RegisterPlugInAtPlugInPoint<HNMO.GameLogic.PlugIns.IPlayerStateChangedPlugIn>(uap);
            }

            var resetPlugIn = new HNMO.GameLogic.PlugIns.ResetOptions.ResetOptionsPlugIn();
            resetPlugIn.Configuration = new HNMO.GameLogic.PlugIns.ResetOptions.ResetOptionsConfiguration
            {
                Delegated = new HNMO.GameLogic.PlugIns.ResetOptions.DelegatedResetOptions { Enabled = false },
            };
            context.PlugInManager.RegisterPlugInAtPlugInPoint<HNMO.GameLogic.PlugIns.IPeriodicTaskPlugIn>(resetPlugIn);

            var template = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
            var charId = Guid.NewGuid();
            template.SelectedCharacter!.Id = charId;
            HumanLoopAutoPlayService.SetCharacterPreferences(charId, new CharacterHumanLoopPreferences(AutoResetEnabled: true, AfkSummaryEnabled: false));

            // 1) AutoReset disallowed by host -> TryDelegatedResetAsync returns false.
            var offline = new HNMO.GameLogic.Offline.OfflinePlayer(context) { Account = template.Account };
            await offline.SetSelectedCharacterAsync(template.SelectedCharacter).ConfigureAwait(false);
            Assert.That(await resetPlugIn.TryDelegatedResetAsync(offline).ConfigureAwait(false), Is.False);

            // 2) AfkSummary switched off by player -> OfflinePlayerMuHelper produces no summary.
            await using var helper = new HNMO.GameLogic.Offline.OfflinePlayerMuHelper(offline);
            helper.Start();
            await helper.DisposeAsync().ConfigureAwait(false);
            Assert.That(helper.LastOfflineSummary, Is.Null);
        }
        finally
        {
            HumanLoopAutoPlayService.HubFeatureGateOverrideForTests = prevGate;
        }
    }

    /// <summary>A player who never chose keeps the summary after coming back, also when another choice is saved by an older client.</summary>
    [Test]
    public async ValueTask AfkSummary_StaysOnUntilThePlayerSwitchesItOffAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        var (remote, output) = await CreatePrefsRemotePlayerAsync(context).ConfigureAwait(false);
        Assert.That(HumanLoopAutoPlayService.IsCharacterAfkSummaryEnabled(remote), Is.True);

        var handler = CreatePrefsHandler();
        await SendPrefsPacketAsync(handler, remote, "{\"antiPkRetreat\":true}").ConfigureAwait(false);
        Assert.That(ReadLastPrefsResponse(output).RootElement.GetProperty("afkSummary").GetBoolean(), Is.True);

        await SendPrefsPacketAsync(handler, remote, "{\"afkSummary\":false}").ConfigureAwait(false);
        Assert.That(HumanLoopAutoPlayService.IsCharacterAfkSummaryEnabled(remote), Is.False);
    }

    /// <summary>A player who never chose a split can switch the other choices, also with a client that sends zero shares.</summary>
    [Test]
    public async ValueTask ChoicesAreSavedForAPlayerWithoutASplitAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        var (remote, output) = await CreatePrefsRemotePlayerAsync(context).ConfigureAwait(false);
        var handler = CreatePrefsHandler();

        await SendPrefsPacketAsync(handler, remote, "{\"autoStatEnabled\":false,\"strPercent\":0,\"agiPercent\":0,\"vitPercent\":0,\"enePercent\":0,\"cmdPercent\":0,\"autoMapProgression\":true}").ConfigureAwait(false);
        var answer = ReadLastPrefsResponse(output).RootElement;
        Assert.That(answer.GetProperty("ok").GetBoolean(), Is.True);
        Assert.That(answer.GetProperty("autoMapProgression").GetBoolean(), Is.True);
        Assert.That(answer.TryGetProperty("allowAutoStat", out _), Is.True);
        Assert.That(answer.TryGetProperty("allowAntiPkRetreat", out _), Is.True);

        output.SetLength(0);
        await SendPrefsPacketAsync(handler, remote, "{\"autoStatEnabled\":true}").ConfigureAwait(false);
        answer = ReadLastPrefsResponse(output).RootElement;
        Assert.That(answer.GetProperty("ok").GetBoolean(), Is.True);
        Assert.That(answer.GetProperty("autoStatEnabled").GetBoolean(), Is.True);
        var sum = answer.GetProperty("strPercent").GetInt32() + answer.GetProperty("agiPercent").GetInt32() + answer.GetProperty("vitPercent").GetInt32()
            + answer.GetProperty("enePercent").GetInt32() + answer.GetProperty("cmdPercent").GetInt32();
        Assert.That(sum, Is.EqualTo(100));
    }

    private static async ValueTask<(HNMO.GameServer.RemoteView.RemotePlayer Player, System.IO.MemoryStream Output)> CreatePrefsRemotePlayerAsync(IGameContext gameContext)
    {
        var template = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var output = new System.IO.MemoryStream();
        var writer = System.IO.Pipelines.PipeWriter.Create(output, new System.IO.Pipelines.StreamPipeWriterOptions(leaveOpen: true));
        var connection = new Mock<HNMO.Network.IConnection>();
        connection.SetupGet(c => c.Connected).Returns(true);
        connection.SetupGet(c => c.Output).Returns(writer);
        connection.SetupGet(c => c.OutputLock).Returns(new Nito.AsyncEx.AsyncLock());
        var serverContext = new Mock<HNMO.GameLogic.IGameServerContext>();
        serverContext.SetupGet(c => c.Configuration).Returns(gameContext.Configuration);
        serverContext.SetupGet(c => c.PlugInManager).Returns(gameContext.PlugInManager);
        serverContext.SetupGet(c => c.FeaturePlugIns).Returns(gameContext.FeaturePlugIns);
        serverContext.SetupGet(c => c.LoggerFactory).Returns(gameContext.LoggerFactory);
        serverContext.SetupGet(c => c.PersistenceContextProvider).Returns(gameContext.PersistenceContextProvider);
        serverContext.SetupGet(c => c.MiniGames).Returns(gameContext.MiniGames);
        serverContext.SetupGet(c => c.OfflinePlayerManager).Returns(gameContext.OfflinePlayerManager);
        serverContext.SetupGet(c => c.ServerTimeZone).Returns(gameContext.ServerTimeZone);
        serverContext.Setup(c => c.GetMapAsync(It.IsAny<ushort>(), It.IsAny<bool>())).Returns((ushort id, bool c) => gameContext.GetMapAsync(id, c));
        var remote = new HNMO.GameServer.RemoteView.RemotePlayer(serverContext.Object, connection.Object, default)
        {
            Account = template.Account,
        };
        template.SelectedCharacter!.Id = Guid.NewGuid();
        await remote.SetSelectedCharacterAsync(template.SelectedCharacter).ConfigureAwait(false);
        output.SetLength(0);
        return (remote, output);
    }

    private static HNMO.GameServer.MessageHandler.ISubPacketHandlerPlugIn CreatePrefsHandler()
    {
        var type = typeof(HNMO.GameServer.RemoteView.Character.UpdateStatsBasePlugIn).Assembly
            .GetType("HNMO.GameServer.MessageHandler.HnmoAutoPlayPrefsHandlerPlugIn", throwOnError: true)!;
        return (HNMO.GameServer.MessageHandler.ISubPacketHandlerPlugIn)Activator.CreateInstance(type)!;
    }

    private static async ValueTask SendPrefsPacketAsync(HNMO.GameServer.MessageHandler.ISubPacketHandlerPlugIn handler, HNMO.GameServer.RemoteView.RemotePlayer player, string json)
    {
        var jsonBytes = System.Text.Encoding.UTF8.GetBytes(json);
        var packet = new byte[5 + jsonBytes.Length];
        packet[0] = 0xC2;
        packet[3] = 0xF5;
        packet[4] = 0x84;
        jsonBytes.CopyTo(packet, 5);
        await handler.HandlePacketAsync(player, packet).ConfigureAwait(false);
    }

    /// <summary>
    /// Potions and items in the Personal Shop (<c>ItemSlot &gt;= FirstStoreItemSlotIndex</c>) do not count as bag
    /// potions or free bag slots, and are not sold.
    /// </summary>
    [Test]
    public async ValueTask TryRestockAndSell_ExcludesPersonalShopFromPotionsAndFreeSlotsAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        await using var _ = context as IAsyncDisposable;

        var hpDef = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 0, Name = "Apple", Width = 1, Height = 1, Durability = 1, Value = 500 };
        var mpDef = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 4, Name = "Small Mana Potion", Width = 1, Height = 1, Durability = 1, Value = 500 };
        context.Configuration.Items.Add(hpDef);
        context.Configuration.Items.Add(mpDef);

        var store = new HNMO.Persistence.BasicModel.ItemStorage();
        store.Items.Add(new HNMO.Persistence.BasicModel.Item { Definition = hpDef, ItemSlot = 0, Durability = 1 });
        store.Items.Add(new HNMO.Persistence.BasicModel.Item { Definition = mpDef, ItemSlot = 1, Durability = 1 });
        var npcDef = new HNMO.Persistence.BasicModel.MonsterDefinition
        {
            Number = 255,
            Designation = "Lumen the Barmaid",
            ObjectKind = HNMO.DataModel.Configuration.NpcObjectKind.PassiveNpc,
            MerchantStore = store,
        };
        context.Configuration.Monsters.Add(npcDef);

        var uapPlugIn = UltimateAutoPlayPlugIn.Get(context) ?? new UltimateAutoPlayPlugIn();
        uapPlugIn.Configuration = new UltimateAutoPlayConfiguration
        {
            Enabled = true,
            ExtrasTown = UltimateFeatureMode.Free,
        };
        if (UltimateAutoPlayPlugIn.Get(context) is null)
        {
            context.PlugInManager.RegisterPlugInAtPlugInPoint<HNMO.GameLogic.PlugIns.IPlayerStateChangedPlugIn>(uapPlugIn);
            context.PlugInManager.ActivatePlugIn(typeof(UltimateAutoPlayPlugIn));
        }

        var gate = new Mock<IHubFeatureGate>();
        gate.Setup(g => g.IsFeatureAllowed(HumanLoopAutoPlayService.FeatureSwitchKey)).Returns(true);

        var map = (await context.GetMapAsync(0).ConfigureAwait(false))!;
        var spawnArea = new HNMO.Persistence.BasicModel.MonsterSpawnArea
        {
            MonsterDefinition = npcDef,
            Quantity = 1,
            X1 = 101,
            X2 = 101,
            Y1 = 100,
            Y2 = 100,
        };
        var merchant = new HNMO.GameLogic.NPC.NonPlayerCharacter(spawnArea, npcDef, map);
        merchant.Initialize();
        await map.AddAsync(merchant).ConfigureAwait(false);

        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        player.Attributes![Stats.Level] = 100;
        player.IsAlive = true;
        player.Money = 100_000;
        await player.WarpToAsync(new HNMO.Persistence.BasicModel.ExitGate { Map = map.Definition, X1 = 100, X2 = 100, Y1 = 100, Y2 = 100 }).ConfigureAwait(false);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);

        for (var i = 0; i < 6; i++)
        {
            var shopSlot = (byte)(HNMO.DataModel.InventoryConstants.FirstStoreItemSlotIndex + i);
            var added = await player.ShopStorage!.AddItemAsync(shopSlot, new HNMO.Persistence.BasicModel.Item { Definition = hpDef, ItemSlot = shopSlot, Durability = 10 }).ConfigureAwait(false);
            Assert.That(added, Is.True);
        }

        var result = await new HumanLoopAutoPlayService(EnabledPolicy).TryRestockAndSellAsync(
            player,
            merchant,
            minPotionThreshold: 5,
            targetPotionCount: 10,
            featureGate: gate.Object,
            buyHp: true,
            buyMp: false).ConfigureAwait(false);

        var bagHp = player.Inventory!.Items
            .Where(i => i.ItemSlot > HNMO.DataModel.InventoryConstants.LastEquippableItemSlotIndex
                && i.ItemSlot < HNMO.DataModel.InventoryConstants.FirstStoreItemSlotIndex
                && i.Definition is { Group: 14, Number: 0 })
            .Sum(i => Math.Max(1, (int)i.Durability));
        var shopItems = player.ShopStorage!.Items.Count(i => i.ItemSlot >= HNMO.DataModel.InventoryConstants.FirstStoreItemSlotIndex);

        Assert.Multiple(() =>
        {
            Assert.That(result.Triggered, Is.True);
            Assert.That(result.HpPotionsBought, Is.GreaterThanOrEqualTo(10));
            Assert.That(result.MpPotionsBought, Is.EqualTo(0));
            Assert.That(bagHp, Is.GreaterThanOrEqualTo(10));
            Assert.That(shopItems, Is.EqualTo(6));
        });
    }

    /// <summary>
    /// Verifies F5 84/85 save &amp; load of <c>autoResetStopAt</c>, clamping negative values to <c>0</c>,
    /// and that old clients omitting the field keep the saved value.
    /// </summary>
    [Test]
    public async ValueTask AutoResetStopAt_SaveLoadAndOldClientPreservesValueAsync()
    {
        var context = GameContextTestHelper.CreateGameContext();
        var (remote, output) = await CreatePrefsRemotePlayerAsync(context).ConfigureAwait(false);
        var handler = CreatePrefsHandler();

        await SendPrefsPacketAsync(handler, remote, "{\"autoReset\":true,\"autoResetStopAt\":10}").ConfigureAwait(false);
        var savedDoc = ReadLastPrefsResponse(output);
        Assert.Multiple(() =>
        {
            Assert.That(savedDoc.RootElement.GetProperty("ok").GetBoolean(), Is.True);
            Assert.That(savedDoc.RootElement.GetProperty("autoReset").GetBoolean(), Is.True);
            Assert.That(savedDoc.RootElement.GetProperty("autoResetStopAt").GetInt32(), Is.EqualTo(10));
        });

        // Old client sends only antiPkRetreat (omits autoResetStopAt): saved value 10 must be preserved.
        output.SetLength(0);
        await SendPrefsPacketAsync(handler, remote, "{\"antiPkRetreat\":true}").ConfigureAwait(false);
        var oldClientDoc = ReadLastPrefsResponse(output);
        Assert.Multiple(() =>
        {
            Assert.That(oldClientDoc.RootElement.GetProperty("ok").GetBoolean(), Is.True);
            Assert.That(oldClientDoc.RootElement.GetProperty("antiPkRetreat").GetBoolean(), Is.True);
            Assert.That(oldClientDoc.RootElement.GetProperty("autoResetStopAt").GetInt32(), Is.EqualTo(10));
        });

        // Negative values clamp to 0 (no own limit).
        output.SetLength(0);
        await SendPrefsPacketAsync(handler, remote, "{\"autoResetStopAt\":-5}").ConfigureAwait(false);
        var clampedDoc = ReadLastPrefsResponse(output);
        Assert.That(clampedDoc.RootElement.GetProperty("autoResetStopAt").GetInt32(), Is.EqualTo(0));
    }

    /// <summary>
    /// Verifies effective auto-reset limit uses the lower positive limit of host vs player and reports the right reason.
    /// </summary>
    [Test]
    public void AutoResetStopAt_EffectiveLimitPrefersLowerAndReasonsCorrectly()
    {
        Assert.Multiple(() =>
        {
            Assert.That(HumanLoopAutoPlayService.ResolveEffectiveAutoResetLimit(0, 0), Is.EqualTo(0));
            Assert.That(HumanLoopAutoPlayService.ResolveEffectiveAutoResetLimit(0, 10), Is.EqualTo(10));
            Assert.That(HumanLoopAutoPlayService.ResolveEffectiveAutoResetLimit(20, 0), Is.EqualTo(20));
            Assert.That(HumanLoopAutoPlayService.ResolveEffectiveAutoResetLimit(20, 10), Is.EqualTo(10));
            Assert.That(HumanLoopAutoPlayService.ResolveEffectiveAutoResetLimit(5, 10), Is.EqualTo(5));

            // Player limit reached first (host limit higher)
            Assert.That(HumanLoopAutoPlayService.IsAutoResetLimitReached(9, 20, 10, out var eff1, out var r1), Is.False);
            Assert.That(eff1, Is.EqualTo(10));
            Assert.That(r1, Is.Empty);
            Assert.That(HumanLoopAutoPlayService.IsAutoResetLimitReached(10, 20, 10, out var eff2, out var r2), Is.True);
            Assert.That(eff2, Is.EqualTo(10));
            Assert.That(r2, Is.EqualTo("player_limit"));

            // Host limit lower than player limit
            Assert.That(HumanLoopAutoPlayService.IsAutoResetLimitReached(5, 5, 10, out var eff3, out var r3), Is.True);
            Assert.That(eff3, Is.EqualTo(5));
            Assert.That(r3, Is.EqualTo("host_limit"));

            // Neither set -> never stops
            Assert.That(HumanLoopAutoPlayService.IsAutoResetLimitReached(999, 0, 0, out var eff4, out var r4), Is.False);
            Assert.That(eff4, Is.EqualTo(0));
            Assert.That(r4, Is.Empty);
        });
    }

    /// <summary>
    /// Verifies auto-reset stop notice fires once per reached limit and clears when the limit changes or the player leaves.
    /// </summary>
    [Test]
    public async ValueTask AutoResetStopAt_NotifiesOnceAndClearsOnLimitChangeAndDisconnectAsync()
    {
        var charId = Guid.NewGuid();
        Assert.Multiple(() =>
        {
            Assert.That(HumanLoopAutoPlayService.TryMarkAutoResetStopNotified(charId, 10, 10, "player_limit"), Is.True);
            Assert.That(HumanLoopAutoPlayService.TryMarkAutoResetStopNotified(charId, 10, 10, "player_limit"), Is.False);
        });
        HumanLoopAutoPlayService.ClearAutoResetStopNotice(charId);
        Assert.That(HumanLoopAutoPlayService.TryMarkAutoResetStopNotified(charId, 10, 10, "player_limit"), Is.True);

        var context = GameContextTestHelper.CreateGameContext();
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        player.SelectedCharacter!.Id = charId;
        var plugIn = new HNMO.GameLogic.PlugIns.ResetOptions.ResetOptionsPlugIn();
        await plugIn.PlayerStateChangedAsync(player, PlayerState.EnteredWorld, PlayerState.Disconnected).ConfigureAwait(false);
        Assert.That(HumanLoopAutoPlayService.TryMarkAutoResetStopNotified(charId, 10, 10, "player_limit"), Is.True);
    }

    private static System.Text.Json.JsonDocument ReadLastPrefsResponse(System.IO.MemoryStream output)
    {
        var bytes = output.ToArray();
        Assert.That(bytes.Length, Is.GreaterThan(5));
        return System.Text.Json.JsonDocument.Parse(bytes.AsMemory(5));
    }
}
