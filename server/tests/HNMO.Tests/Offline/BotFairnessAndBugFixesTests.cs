// <copyright file="BotFairnessAndBugFixesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests.Offline;

using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.AttributeSystem;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Duel;
using HNMO.GameLogic.PlayerActions.Messenger;
using HNMO.GameLogic.PlayerActions.Party;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ActivityLog;
using HNMO.GameLogic.PlugIns.Chat;
using HNMO.GameLogic.PlugIns.MountChain;
using HNMO.GameLogic.PlugIns.PlayerRanking;
using HNMO.GameLogic.PlugIns.WorldBosses;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Duel;
using HNMO.GameLogic.Views.Login;
using HNMO.GameLogic.Views.Messenger;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.Network.PlugIns;
using HNMO.Pathfinding;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Worlds;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Operations;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;
using ItemOptionType = HNMO.DataModel.Configuration.Items.ItemOptionTypes;
using MonsterAttribute = HNMO.Persistence.BasicModel.MonsterAttribute;
using MonsterDefinition = HNMO.Persistence.BasicModel.MonsterDefinition;
using MonsterSpawnArea = HNMO.Persistence.BasicModel.MonsterSpawnArea;

/// <summary>
/// Unit tests covering 1.0.8 Track 3: bot fairness configuration options, live interaction bug fixes,
/// gear caps, bow/crossbow ammunition, boss/golden/human spot yielding, and public-listing leak seals.
/// </summary>
[TestFixture]
[NonParallelizable]
public class BotFairnessAndBugFixesTests
{
    private const short TestMonsterNumber = 31001;

    /// <summary>
    /// Verifies default values, clamping, DataAnnotations Display attributes, and localized resource entries
    /// across supported cultures for all 7 new <see cref="BotConfiguration"/> properties.
    /// </summary>
    [Test]
    public void BotConfiguration_FairnessOptionsHaveSafeDefaultsAndResources()
    {
        var config = new BotConfiguration();
        Assert.Multiple(() =>
        {
            Assert.That(config.ForbidBossAndGoldenTargets, Is.True);
            Assert.That(config.MaxWearItemLevel, Is.EqualTo(9));
            Assert.That(config.AllowExcellentGear, Is.True);
            Assert.That(config.AllowAncientGear, Is.False);
            Assert.That(config.AutoEquipMilestoneWings, Is.True);
            Assert.That(config.HideBotsFromPublicListings, Is.True);
            Assert.That(config.IncludeBotsInLoadIndicators, Is.True);
            Assert.That(config.GetEffectiveMaxWearItemLevel(), Is.EqualTo(9));
        });

        config.MaxWearItemLevel = -5;
        Assert.That(config.GetEffectiveMaxWearItemLevel(), Is.Zero);
        config.MaxWearItemLevel = 99;
        Assert.That(config.GetEffectiveMaxWearItemLevel(), Is.EqualTo(15));

        string[] propertyNames =
        [
            nameof(BotConfiguration.ForbidBossAndGoldenTargets),
            nameof(BotConfiguration.MaxWearItemLevel),
            nameof(BotConfiguration.AllowExcellentGear),
            nameof(BotConfiguration.AllowAncientGear),
            nameof(BotConfiguration.AutoEquipMilestoneWings),
            nameof(BotConfiguration.HideBotsFromPublicListings),
            nameof(BotConfiguration.IncludeBotsInLoadIndicators),
        ];

        string[] cultures = ["", "vi", "de", "zh-CN"];
        foreach (var propertyName in propertyNames)
        {
            var property = typeof(BotConfiguration).GetProperty(propertyName)!;
            var display = property.GetCustomAttribute<DisplayAttribute>();
            Assert.That(display, Is.Not.Null, propertyName);
            foreach (var cultureName in cultures)
            {
                var culture = string.IsNullOrEmpty(cultureName)
                    ? CultureInfo.InvariantCulture
                    : CultureInfo.GetCultureInfo(cultureName);
                var prev = CultureInfo.CurrentUICulture;
                try
                {
                    CultureInfo.CurrentUICulture = culture;
                    Assert.That(display!.GetName(), Is.Not.Null.And.Not.Empty, $"{propertyName} Name ({cultureName})");
                    Assert.That(display.GetDescription(), Is.Not.Null.And.Not.Empty, $"{propertyName} Description ({cultureName})");
                }
                finally
                {
                    CultureInfo.CurrentUICulture = prev;
                }
            }
        }
    }

    /// <summary>
    /// Verifies <see cref="BotFeaturePlugIn.ResolvePresenceHour"/> uses <see cref="IGameContext.ServerTimeZone"/>
    /// instead of local OS time.
    /// </summary>
    [Test]
    public void PresenceHourResolvesAgainstConfiguredHostTimeZone()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var utcInstant = new DateTime(2026, 6, 15, 10, 0, 0, DateTimeKind.Utc);

        ((GameContext)gameContext).ServerTimeZone = TimeZoneInfo.Utc;
        Assert.That(BotFeaturePlugIn.ResolvePresenceHour(gameContext, utcInstant), Is.EqualTo(10));

        ((GameContext)gameContext).ServerTimeZone = TimeZoneInfo.CreateCustomTimeZone("Plus10", TimeSpan.FromHours(10), "Plus10", "Plus10");
        Assert.That(BotFeaturePlugIn.ResolvePresenceHour(gameContext, utcInstant), Is.EqualTo(20));
    }

    /// <summary>
    /// Verifies looted PetSlot (slot 8) items are never considered wearable upgrades for bots.
    /// </summary>
    [Test]
    public async ValueTask EquipmentHandler_BlocksPetSlotItemsAsync()
    {
        var player = await CreateBotPlayerWithConfigAsync(new BotConfiguration()).ConfigureAwait(false);
        player.SelectedCharacter!.CharacterClass = new Persistence.BasicModel.CharacterClass { Number = 0, CanGetCreated = true };
        var petSlot = player.GameContext.Configuration.ItemSlotTypes.FirstOrDefault() ?? new Persistence.BasicModel.ItemSlotType();
        if (petSlot is Persistence.BasicModel.ItemSlotType mutableSlot && !mutableSlot.ItemSlots.Contains(InventoryConstants.PetSlot))
        {
            mutableSlot = new Persistence.BasicModel.ItemSlotType { ItemSlots = { InventoryConstants.PetSlot } };
        }
        else
        {
            petSlot = new Persistence.BasicModel.ItemSlotType { ItemSlots = { InventoryConstants.PetSlot } };
        }

        var petDef = new Persistence.BasicModel.ItemDefinition
        {
            Group = 13,
            Number = 0,
            Name = "Guardian Angel",
            DropLevel = 100,
            MaximumItemLevel = 15,
            ItemSlot = petSlot,
        };
        petDef.QualifiedCharacters.Add(player.SelectedCharacter!.CharacterClass!);
        var petItem = new Persistence.BasicModel.Item { Definition = petDef, Level = 0, Durability = 255 };

        Assert.That(BotEquipmentHandler.IsUpgradeFor(player, petItem), Is.False);
    }

    /// <summary>
    /// Verifies MaxWearItemLevel, AllowExcellentGear, and AllowAncientGear caps govern equipment upgrades.
    /// </summary>
    [Test]
    public async ValueTask EquipmentHandler_EnforcesLevelExcellentAndAncientCapsAsync()
    {
        var config = new BotConfiguration
        {
            MaxWearItemLevel = 9,
            AllowExcellentGear = false,
            AllowAncientGear = false,
        };
        var player = await CreateBotPlayerWithConfigAsync(config).ConfigureAwait(false);
        player.SelectedCharacter!.CharacterClass = new Persistence.BasicModel.CharacterClass { Number = 0, CanGetCreated = true };
        var activeGearCfg = BotFeaturePlugIn.GetConfiguration(player.GameContext)!;

        var staffSlot = new Persistence.BasicModel.ItemSlotType { ItemSlots = { InventoryConstants.LeftHandSlot } };
        var staffDef = new Persistence.BasicModel.ItemDefinition
        {
            Group = 5,
            Number = 2,
            Name = "Dragon Soul Staff",
            DropLevel = 80,
            MaximumItemLevel = 15,
            Width = 1,
            Height = 3,
            ItemSlot = staffSlot,
        };
        staffDef.QualifiedCharacters.Add(player.SelectedCharacter!.CharacterClass!);

        var excDef = new Persistence.BasicModel.ItemOptionDefinition { Name = "Excellent" };
        var excOption = new Persistence.BasicModel.IncreasableItemOption { OptionType = ItemOptionType.Excellent };
        excDef.PossibleOptions.Add(excOption);
        var ancDef = new Persistence.BasicModel.ItemSetGroup { Name = "Ancient" };

        var overLevel = new Persistence.BasicModel.Item { Definition = staffDef, Level = 10, Durability = 100 };
        var withinLevel = new Persistence.BasicModel.Item { Definition = staffDef, Level = 9, Durability = 100 };
        var excellent = new Persistence.BasicModel.Item { Definition = staffDef, Level = 7, Durability = 100 };
        excellent.ItemOptions.Add(new Persistence.BasicModel.ItemOptionLink { ItemOption = excOption });
        var ancient = new Persistence.BasicModel.Item { Definition = staffDef, Level = 7, Durability = 100, ItemSetGroups = { new Persistence.BasicModel.ItemOfItemSet { ItemSetGroup = ancDef, AncientSetDiscriminator = 1 } } };

        Assert.Multiple(() =>
        {
            Assert.That(BotEquipmentHandler.IsUpgradeFor(player, overLevel), Is.False);
            Assert.That(BotEquipmentHandler.IsUpgradeFor(player, withinLevel), Is.True);
            Assert.That(BotEquipmentHandler.IsUpgradeFor(player, excellent), Is.False);
            Assert.That(BotEquipmentHandler.IsUpgradeFor(player, ancient), Is.False);
        });

        activeGearCfg.AllowExcellentGear = true;
        activeGearCfg.AllowAncientGear = true;
        activeGearCfg.MaxWearItemLevel = 13;

        Assert.Multiple(() =>
        {
            Assert.That(BotEquipmentHandler.IsUpgradeFor(player, overLevel), Is.True);
            Assert.That(BotEquipmentHandler.IsUpgradeFor(player, excellent), Is.True);
            Assert.That(BotEquipmentHandler.IsUpgradeFor(player, ancient), Is.True);
        });
    }

    /// <summary>
    /// Verifies milestone wings obey <see cref="BotConfiguration.AutoEquipMilestoneWings"/> and cap to <see cref="BotConfiguration.MaxWearItemLevel"/>.
    /// </summary>
    [Test]
    public async ValueTask WingHandler_RespectsAutoEquipFlagAndLevelCapAsync()
    {
        var config = new BotConfiguration { AutoEquipMilestoneWings = false, MaxWearItemLevel = 9 };
        var player = await CreateBotPlayerWithConfigAsync(config).ConfigureAwait(false);
        player.SelectedCharacter!.CharacterClass = new Persistence.BasicModel.CharacterClass { Number = 0, CanGetCreated = true };
        var activeWingCfg = BotFeaturePlugIn.GetConfiguration(player.GameContext)!;
        player.Attributes![Stats.Level] = 400;

        var wingSlot = new Persistence.BasicModel.ItemSlotType { ItemSlots = { InventoryConstants.WingsSlot } };
        var tier3Wing = new Persistence.BasicModel.ItemDefinition
        {
            Group = 12,
            Number = 36,
            Name = "Wing of Storm",
            ItemSlot = wingSlot,
            MaximumItemLevel = 15,
        };
        tier3Wing.QualifiedCharacters.Add(player.SelectedCharacter!.CharacterClass!);
        player.GameContext.Configuration.Items.Add(tier3Wing);

        Assert.That(BotWingHandler.PlanNextGrant(player), Is.Null);

        activeWingCfg.AutoEquipMilestoneWings = true;
        activeWingCfg.MaxWearItemLevel = 9;
        var capped = BotWingHandler.PlanNextGrant(player);
        Assert.That(capped, Is.Not.Null);
        Assert.That(capped!.Value.ItemLevel, Is.EqualTo(9));

        activeWingCfg.MaxWearItemLevel = 15;
        var uncapped = BotWingHandler.PlanNextGrant(player);
        Assert.That(uncapped!.Value.ItemLevel, Is.EqualTo(15));
    }

    /// <summary>
    /// Verifies starter gear equips Crossbows in left hand with Bolts (4, 7) in right hand,
    /// while Bows go in right hand with Arrows (4, 15) in left hand.
    /// </summary>
    [Test]
    public void StarterGearEquipper_MatchesBoltsToCrossbowsAndArrowsToBows()
    {
        var gameConfig = PlayerTestHelper.CreateGameConfiguration();
        gameConfig.CharacterClasses.Add(new Persistence.BasicModel.CharacterClass { Number = 16, CanGetCreated = true });
        var charClass = gameConfig.CharacterClasses.First();
        var rightHand = new Persistence.BasicModel.ItemSlotType { ItemSlots = { InventoryConstants.RightHandSlot } };
        var leftHand = new Persistence.BasicModel.ItemSlotType { ItemSlots = { InventoryConstants.LeftHandSlot } };

        var crossbow = new Persistence.BasicModel.ItemDefinition
        {
            Group = 4,
            Number = 8,
            Name = "Crossbow",
            DropLevel = 1,
            ItemSlot = leftHand,
            BasePowerUpAttributes = { new Persistence.BasicModel.ItemBasePowerUpDefinition { TargetAttribute = Stats.IsCrossBowEquipped } },
        };
        crossbow.QualifiedCharacters.Add(charClass);

        var bow = new Persistence.BasicModel.ItemDefinition
        {
            Group = 4,
            Number = 0,
            Name = "Short Bow",
            DropLevel = 5,
            ItemSlot = rightHand,
        };
        bow.QualifiedCharacters.Add(charClass);

        var bolt = new Persistence.BasicModel.ItemDefinition { Group = 4, Number = 7, Name = "Bolt", IsAmmunition = true };
        var arrows = new Persistence.BasicModel.ItemDefinition { Group = 4, Number = 15, Name = "Arrows", IsAmmunition = true };
        gameConfig.Items.Add(crossbow);
        gameConfig.Items.Add(bow);
        gameConfig.Items.Add(bolt);
        gameConfig.Items.Add(arrows);

        Assert.That(BotFairnessRules.GetRequiredAmmunitionNumber(crossbow), Is.EqualTo(7));
        Assert.That(BotFairnessRules.GetRequiredAmmunitionNumber(bow), Is.EqualTo(15));

        var persistence = new InMemoryPersistenceContextProvider();
        using var ctx = persistence.CreateNewPlayerContext(gameConfig);
        var character = ctx.CreateNew<Character>();
        character.Name = "FairyTest";
        character.CharacterClass = charClass;
        var inventory = ctx.CreateNew<ItemStorage>();
        character.Inventory = inventory;

        var equipper = new BotStarterGearEquipper(ctx, gameConfig, character, 0);
        equipper.EquipWeapon();

        var equippedWeapon = inventory.Items.Single(i => i.ItemSlot == InventoryConstants.LeftHandSlot);
        var equippedAmmo = inventory.Items.Single(i => i.ItemSlot == InventoryConstants.RightHandSlot);
        Assert.Multiple(() =>
        {
            Assert.That(equippedWeapon.Definition, Is.SameAs(crossbow));
            Assert.That(equippedAmmo.Definition, Is.SameAs(bolt));
        });
    }

    /// <summary>
    /// Verifies <see cref="BotSkillProgressionPlugIn"/> distributes more than 65,535 reset points without
    /// <see cref="ushort"/> overflow wrapping.
    /// </summary>
    [Test]
    public async ValueTask SkillProgression_DistributesOverUshortMaxWithoutOverflowAsync()
    {
        var player = await CreateBotPlayerWithConfigAsync(new BotConfiguration()).ConfigureAwait(false);
        player.SelectedCharacter!.LevelUpPoints = 70_000;

        var plugIn = new BotSkillProgressionPlugIn();
        plugIn.CharacterLeveledUp(player);
        while (player.PendingBotActions.TryDequeue(out var action))
        {
            await action().ConfigureAwait(false);
        }

        Assert.That(player.SelectedCharacter.LevelUpPoints, Is.Zero);
    }

    /// <summary>
    /// Verifies <see cref="CombatHandler.IsSafeTarget"/> skips World Bosses and Golden Monsters when
    /// <see cref="BotConfiguration.ForbidBossAndGoldenTargets"/> is true, while allowing regular monsters.
    /// </summary>
    [Test]
    public async ValueTask CombatHandler_ForbidsWorldBossesAndGoldenMonstersForBotsAsync()
    {
        var botCfg = new BotConfiguration { ForbidBossAndGoldenTargets = true };
        var bossCfg = new WorldBossesConfiguration();
        var player = await CreateBotPlayerWithConfigAsync(
            botCfg,
            new PlugInConfiguration
            {
                TypeId = typeof(WorldBossesPlugIn).GUID,
                IsActive = true,
                CustomConfiguration = JsonSerializer.Serialize(bossCfg),
            }).ConfigureAwait(false);
        var activeBotCfg = BotFeaturePlugIn.GetConfiguration(player.GameContext)!;
        player.Attributes![Stats.Level] = 400;
        player.Attributes.AddElement(new SimpleElement(10_000, AggregateType.AddRaw), Stats.DefensePvm);
        player.Attributes.AddElement(new SimpleElement(50_000, AggregateType.AddRaw), Stats.MaximumHealth);
        player.Attributes.AddElement(new SimpleElement(50_000, AggregateType.AddRaw), Stats.MinimumPhysBaseDmg);
        player.Attributes.AddElement(new SimpleElement(50_000, AggregateType.AddRaw), Stats.MaximumPhysBaseDmg);

        var goldenDef = CreateSimpleMonster(43, "Golden Budge Dragon", level: 10);
        var worldBossDef = CreateSimpleMonster(25, "Ice Queen", level: 25);
        var normalDef = CreateSimpleMonster(TestMonsterNumber, "Normal Bull", level: 10);

        Assert.Multiple(() =>
        {
            Assert.That(CombatHandler.IsSafeTarget(player, goldenDef), Is.False, "golden monster forbidden");
            Assert.That(CombatHandler.IsSafeTarget(player, worldBossDef), Is.False, "world boss forbidden");
            Assert.That(CombatHandler.IsSafeTarget(player, normalDef), Is.True, "normal monster allowed");
        });

        activeBotCfg.ForbidBossAndGoldenTargets = false;
        Assert.Multiple(() =>
        {
            Assert.That(CombatHandler.IsSafeTarget(player, goldenDef), Is.True);
            Assert.That(CombatHandler.IsSafeTarget(player, worldBossDef), Is.True);
        });
    }

    /// <summary>
    /// Verifies bots treat non-party active humans outside safezones as spot competitors and detect nearby human hunters.
    /// </summary>
    [Test]
    public async ValueTask HuntingSpotOccupancy_DetectsCompetingHumansOutsideSafezoneAsync()
    {
        var cfg = new BotConfiguration { ForbidBossAndGoldenTargets = true };
        var bot = await CreateBotPlayerWithConfigAsync(cfg).ConfigureAwait(false);
        var activeCfg = BotFeaturePlugIn.GetConfiguration(bot.GameContext)!;
        var mapDef = CreateFlatMap(0);
        var map = new GameMap(mapDef, TimeSpan.FromMinutes(1), 8);
        bot.SetCurrentMapSilently(map);
        bot.Position = new Point(50, 50);

        var human = await PlayerTestHelper.CreatePlayerAsync(bot.GameContext).ConfigureAwait(false);
        human.Account!.IsBot = false;
        await human.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        human.SetCurrentMapSilently(map);
        human.Position = new Point(55, 55);

        Assert.Multiple(() =>
        {
            Assert.That(HuntingSpotOccupancy.GetCompetitorSpots(bot, [bot, human], 0), Has.Count.EqualTo(1));
            Assert.That(HuntingSpotOccupancy.HasNearbyHumanHunter(bot, [bot, human]), Is.True);
        });

        activeCfg.ForbidBossAndGoldenTargets = false;
        Assert.That(HuntingSpotOccupancy.GetCompetitorSpots(bot, [bot, human], 0), Is.Empty);
    }

    /// <summary>
    /// Verifies /duel against a bot refuses cleanly without creating a <see cref="DuelRoom"/>,
    /// and offline whispers / friend adds / letters to bots reject cleanly without wasting Zen or storage.
    /// </summary>
    [Test]
    public async ValueTask SocialAndDuelInteractions_RefuseBotsCleanlyAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        gameContext.Configuration.LetterSendPrice = 1000;
        var persistence = gameContext.PersistenceContextProvider;
        var gameConfig = gameContext.Configuration;

        var human = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        human.Account!.LoginName = "human1";
        human.Account.IsBot = false;
        human.SelectedCharacter!.Name = "HumanHero";
        human.Money = 5000;
        await human.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);

        var bot = await CreateBotOnExistingContextAsync(gameContext, "bot_1", "BotHero").ConfigureAwait(false);
        using (var ctx = persistence.CreateNewPlayerContext(gameConfig))
        {
            var botAcc = ctx.CreateNew<Account>();
            botAcc.LoginName = "bot_1";
            botAcc.IsBot = true;
            var botChar = ctx.CreateNew<Character>();
            botChar.Name = "BotHero";
            botAcc.Characters.Add(botChar);
            await ctx.SaveChangesAsync().ConfigureAwait(false);
        }

        // 1. /duel vs bot refuses cleanly with no DuelRoom allocated
        await new DuelActions().HandleDuelRequestAsync(human, bot).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(human.DuelRoom, Is.Null);
            Assert.That(bot.DuelRoom, Is.Null);
            Mock.Get(human.ViewPlugIns.GetPlugIn<IShowDuelRequestResultPlugIn>()!)
                .Verify(v => v.ShowDuelRequestResultAsync(DuelStartResult.Refused, bot), Times.Once);
        });

        // 2. Offline whisper vs bot refuses without storing
        var whisperPlugIn = new OfflineWhisperPlugIn
        {
            Configuration = new OfflineWhisperConfiguration { FileName = Path.Combine(Path.GetTempPath(), $"whisper-{Guid.NewGuid():N}.json") },
        };
        var stored = await whisperPlugIn.StoreAsync(human, "BotHero", "hello?").ConfigureAwait(false);
        Assert.That(stored, Is.False);
        Assert.That(whisperPlugIn.GetStore().Count("BotHero", DateTime.UtcNow), Is.Zero);

        // 3. AddFriend vs bot refuses without hitting IFriendServer
        await new AddFriendAction().AddFriendAsync(human, "BotHero").ConfigureAwait(false);

        // 4. LetterSend vs bot refuses without deducting Zen
        await new LetterSendAction().SendLetterAsync(human, "BotHero", "Body", "Subject", 0, 0, 99).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(human.Money, Is.EqualTo(5000), "human keeps Zen when mailing a bot is refused");
            Mock.Get(human.ViewPlugIns.GetPlugIn<ILetterSendResultPlugIn>()!)
                .Verify(v => v.LetterSendResultAsync(LetterSendSuccess.MailboxFull, 99), Times.Once);
        });
    }

    /// <summary>
    /// Verifies <see cref="GoblinPointsForPlayTimePlugIn"/> never grants Goblin Points to bot accounts,
    /// even when <see cref="GoblinPointsForPlayTimeConfiguration.IncludeOfflineLeveling"/> is true.
    /// </summary>
    [Test]
    public async ValueTask GoblinPointsForPlayTime_NeverRewardsBotsAsync()
    {
        var bot = await CreateBotPlayerWithConfigAsync(new BotConfiguration()).ConfigureAwait(false);
        bot.Attributes![Stats.Level] = 400;
        await bot.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);

        var plugIn = new GoblinPointsForPlayTimePlugIn
        {
            Configuration = new GoblinPointsForPlayTimeConfiguration { Interval = TimeSpan.Zero, Points = 25, IncludeOfflineLeveling = true },
        };
        await plugIn.ExecuteTaskAsync((GameContext)bot.GameContext).ConfigureAwait(false);
        await plugIn.ExecuteTaskAsync((GameContext)bot.GameContext).ConfigureAwait(false);

        Assert.That(bot.Account!.GoblinPoints, Is.Zero);
    }

    /// <summary>
    /// Verifies Shift+R online ranking, Discord InMemory lookup, ActivityLog recording, and LoadIndicatorPlayerCount
    /// honor bot visibility/load settings.
    /// </summary>
    [Test]
    public async ValueTask PublicLeakSeals_HideBotsAcrossRankingTrackerDiscordAndLoadIndicatorsAsync()
    {
        var botConfig = new BotConfiguration
        {
            HideBotsFromPublicListings = true,
            IncludeBotsInLoadIndicators = false,
        };

        var actLogFile = Path.Combine(Path.GetTempPath(), $"act-bots-{Guid.NewGuid():N}.json");
        ActivityLogStore.ResetForTests();
        try
        {
            var gameContext = GameContextTestHelper.CreateGameContext(
            [
                new PlugInConfiguration
                {
                    TypeId = typeof(BotFeaturePlugIn).GUID,
                    IsActive = true,
                    CustomConfiguration = JsonSerializer.Serialize(botConfig),
                },
                new PlugInConfiguration
                {
                    TypeId = typeof(ActivityLogPlugIn).GUID,
                    IsActive = true,
                    CustomConfiguration = JsonSerializer.Serialize(new ActivityLogConfiguration { Enabled = true, FileName = actLogFile }),
                },
            ]);
            var activeBotCfg = BotFeaturePlugIn.GetConfiguration(gameContext)!;
            var persistence = gameContext.PersistenceContextProvider;
            var gameConfig = gameContext.Configuration;
            var actLog = gameContext.PlugInManager.GetActivePlugInsOf<IPeriodicTaskPlugIn>().OfType<ActivityLogPlugIn>().First();

            var human = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
            human.Account!.IsBot = false;
            human.SelectedCharacter!.Name = "RealHuman";
            human.Attributes![Stats.Level] = 100;
            await human.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
            await gameContext.AddPlayerAsync(human).ConfigureAwait(false);

            var bot = await CreateBotOnExistingContextAsync(gameContext, "bot_leak", "BotHidden").ConfigureAwait(false);
            bot.Attributes![Stats.Level] = 400;
            await gameContext.AddPlayerAsync(bot).ConfigureAwait(false);

            using (var ctx = persistence.CreateNewPlayerContext(gameConfig))
            {
                var hAcc = ctx.CreateNew<Account>();
                hAcc.LoginName = "human_acc";
                hAcc.IsBot = false;
                var hChar = ctx.CreateNew<Character>();
                hChar.Name = "RealHuman";
                hAcc.Characters.Add(hChar);

                var bAcc = ctx.CreateNew<Account>();
                bAcc.LoginName = "bot_leak";
                bAcc.IsBot = true;
                var bChar = ctx.CreateNew<Character>();
                bChar.Name = "BotHidden";
                bAcc.Characters.Add(bChar);
                await ctx.SaveChangesAsync().ConfigureAwait(false);
            }

            // 1. Shift+R online ranking hides bots by default
            var onlineHidden = PlayerRankingEngine.BuildOnlineRanking([human, bot], 20, excludeBots: true);
            Assert.That(onlineHidden.Select(r => r.Name), Is.EqualTo(new[] { "RealHuman" }));
            var onlineVisible = PlayerRankingEngine.BuildOnlineRanking([human, bot], 20, excludeBots: false);
            Assert.That(onlineVisible.Select(r => r.Name), Is.EquivalentTo(new[] { "RealHuman", "BotHidden" }));

            // 2. Discord /char summary ignores IsBot accounts
            using (var ctx = persistence.CreateNewPlayerContext(gameConfig))
            {
                Assert.That(await ctx.GetCharacterSummaryAsync("BotHidden", Stats.Level.Id, Stats.MasterLevel.Id, Stats.Resets.Id).ConfigureAwait(false), Is.Null);
                Assert.That(await ctx.GetCharacterSummaryAsync("RealHuman", Stats.Level.Id, Stats.MasterLevel.Id, Stats.Resets.Id).ConfigureAwait(false), Is.Not.Null);
            }

            // 3. ActivityLog retains both bot and human actions for admin auditing (marking bots via IsBot)
            var itemDef = new Persistence.BasicModel.ItemDefinition { Group = 14, Number = 13, Name = "Jewel of Bless" };
            var botItem = new Persistence.BasicModel.Item { Definition = itemDef };
            var humanItem = new Persistence.BasicModel.Item { Definition = itemDef };
            actLog.RecordLoot(bot, botItem, "Lorencia");
            actLog.RecordLoot(human, humanItem, "Lorencia");
            var recorded = ActivityLogStore.Open(actLogFile).QueryRecent(DateTime.UtcNow.AddDays(-1), 20);
            Assert.That(recorded.Select(r => (r.Character, r.IsBot)), Is.EquivalentTo(new[] { ("BotHidden", true), ("RealHuman", false) }));

            // 4. LoadIndicatorPlayerCount respects IncludeBotsInLoadIndicators while LoggedInPlayerCount keeps counting both
            Assert.That(gameContext.LoggedInPlayerCount, Is.EqualTo(2));
            Assert.That(gameContext.LoadIndicatorPlayerCount, Is.EqualTo(1));
            activeBotCfg.IncludeBotsInLoadIndicators = true;
            Assert.That(gameContext.LoadIndicatorPlayerCount, Is.EqualTo(2));
        }
        finally
        {
            ActivityLogStore.ResetForTests();
            if (File.Exists(actLogFile))
            {
                File.Delete(actLogFile);
            }
        }
    }

    /// <summary>
    /// Should-Fix #1: Refusal UX against bots across duel, mail, offline whisper, friend add, party, and trade
    /// must be indistinguishable from a real human player (no bot-revealing custom messages or false ReceiverNotExists).
    /// </summary>
    [Test]
    public async ValueTask BotSocialAndDuelRefusals_MatchHumanPlayerUxIndistinguishablyAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        gameContext.Configuration.LetterSendPrice = 1000;
        gameContext.Configuration.MaximumLetters = 1;
        var persistence = gameContext.PersistenceContextProvider;
        var gameConfig = gameContext.Configuration;

        var mapDef = CreateFlatMap(0);
        var map = new GameMap(mapDef, TimeSpan.FromMinutes(1), 8);

        var human = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        human.Account!.LoginName = "human_sender";
        human.Account.IsBot = false;
        human.SelectedCharacter!.Name = "HumanOne";
        human.Money = 5000;
        await human.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        human.SetCurrentMapSilently(map);

        var humanMessages = new List<string>();
        Mock.Get(human.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!)
            .Setup(v => v.ShowMessageAsync(It.IsAny<string>(), It.IsAny<MessageType>()))
            .Callback<string, MessageType>((msg, _) => humanMessages.Add(msg))
            .Returns(ValueTask.CompletedTask);

        var otherHuman = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        otherHuman.Account!.LoginName = "human_peer";
        otherHuman.Account.IsBot = false;
        otherHuman.SelectedCharacter!.Name = "HumanPeer";
        await otherHuman.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        otherHuman.SetCurrentMapSilently(map);

        var offlineHuman = await PlayerTestHelper.CreateOfflineLevelingPlayerAsync(gameContext).ConfigureAwait(false);
        offlineHuman.Account!.LoginName = "human_off";
        offlineHuman.Account.IsBot = false;
        offlineHuman.SelectedCharacter!.Name = "HumanOff";
        await offlineHuman.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        offlineHuman.SetCurrentMapSilently(map);
        offlineHuman.IsOnShoppingTrip = false;

        var bot = await CreateBotOnExistingContextAsync(gameContext, "bot_1", "BotHero").ConfigureAwait(false);
        bot.SetCurrentMapSilently(map);
        bot.IsOnShoppingTrip = true; // Busy errand -> refuses party like a busy/in-party human

        using (var ctx = persistence.CreateNewPlayerContext(gameConfig))
        {
            var peerAcc = ctx.CreateNew<Account>();
            peerAcc.LoginName = "human_peer";
            peerAcc.IsBot = false;
            var peerChar = ctx.CreateNew<Character>();
            peerChar.Name = "HumanPeer";
            var existingLetter = ctx.CreateNew<LetterHeader>();
            existingLetter.ReceiverName = "HumanPeer";
            existingLetter.SenderName = "Someone";
            existingLetter.Subject = "Full";
            peerChar.Letters.Add(existingLetter);
            peerAcc.Characters.Add(peerChar);

            var offAcc = ctx.CreateNew<Account>();
            offAcc.LoginName = "human_off";
            offAcc.IsBot = false;
            var offChar = ctx.CreateNew<Character>();
            offChar.Name = "HumanOff";
            offAcc.Characters.Add(offChar);

            var botAcc = ctx.CreateNew<Account>();
            botAcc.LoginName = "bot_1";
            botAcc.IsBot = true;
            var botChar = ctx.CreateNew<Character>();
            botChar.Name = "BotHero";
            botAcc.Characters.Add(botChar);
            await ctx.SaveChangesAsync().ConfigureAwait(false);
        }

        // 1. Duel: human decline vs bot target must both emit ONLY ShowDuelRequestResult(Refused) with zero custom blue messages.
        var duelActions = new DuelActions();
        humanMessages.Clear();
        await duelActions.HandleDuelRequestAsync(human, otherHuman).ConfigureAwait(false);
        await duelActions.HandleDuelResponseAsync(otherHuman, human, accepted: false).ConfigureAwait(false);
        var humanDuelMessages = humanMessages.ToList();

        humanMessages.Clear();
        await duelActions.HandleDuelRequestAsync(human, bot).ConfigureAwait(false);
        var botDuelMessages = humanMessages.ToList();

        // 2. Mail: mailing a human with full mailbox vs mailing a bot must match (MailboxFull, no custom blue text, no Zen lost).
        var mailResults = new List<LetterSendSuccess>();
        Mock.Get(human.ViewPlugIns.GetPlugIn<ILetterSendResultPlugIn>()!)
            .Setup(v => v.LetterSendResultAsync(It.IsAny<LetterSendSuccess>(), It.IsAny<uint>()))
            .Callback<LetterSendSuccess, uint>((s, _) => mailResults.Add(s))
            .Returns(ValueTask.CompletedTask);

        var letterAction = new LetterSendAction();
        humanMessages.Clear();
        await letterAction.SendLetterAsync(human, "HumanPeer", "Body", "Subj", 0, 0, 101).ConfigureAwait(false);
        var humanMailMessages = humanMessages.ToList();

        humanMessages.Clear();
        await letterAction.SendLetterAsync(human, "BotHero", "Body", "Subj", 0, 0, 102).ConfigureAwait(false);
        var botMailMessages = humanMessages.ToList();

        // 3. Offline whisper: whispering an offline human vs offline bot must give the same OfflineWhisperStored notice without storing bot whispers.
        var whisperPlugIn = new OfflineWhisperPlugIn
        {
            Configuration = new OfflineWhisperConfiguration { FileName = Path.Combine(Path.GetTempPath(), $"whisper-fair-{Guid.NewGuid():N}.json") },
        };
        string humanWhisperMsg;
        bool storedBot;
        int botWhisperStoreCount;
        List<string> botWhisperMessages;
        try
        {
            humanMessages.Clear();
            await whisperPlugIn.StoreAsync(human, "HumanOff", "hey").ConfigureAwait(false);
            humanWhisperMsg = humanMessages.Single().Replace("HumanOff", "{NAME}", StringComparison.Ordinal);

            humanMessages.Clear();
            storedBot = await whisperPlugIn.StoreAsync(human, "BotHero", "hey").ConfigureAwait(false);
            botWhisperStoreCount = whisperPlugIn.GetStore().Count("BotHero", DateTime.UtcNow);
            botWhisperMessages = humanMessages.ToList();
        }
        finally
        {
            var path = Path.GetFullPath(whisperPlugIn.Configuration.FileName, AppContext.BaseDirectory);
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }

        // 4. AddFriend: adding a bot on an IGameServerContext must not hit IFriendServer or emit a bespoke blue message.
        var friendServerMock = new Mock<IFriendServer>();
        friendServerMock.Setup(f => f.FriendRequestAsync(It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(false);
        var friendServerDef = new Persistence.BasicModel.GameServerDefinition
        {
            ServerID = 2,
            Description = "GS2",
            GameConfiguration = gameConfig,
            ServerConfiguration = new Persistence.BasicModel.GameServerConfiguration
            {
                MaximumPlayers = 10,
                Maps = { gameConfig.Maps.First() },
            },
        };
        var friendGameServer = new HNMO.GameServer.GameServer(
            friendServerDef,
            Mock.Of<IGuildServer>(),
            Mock.Of<IEventPublisher>(),
            Mock.Of<ILoginServer>(),
            persistence,
            friendServerMock.Object,
            NullLoggerFactory.Instance,
            gameContext.PlugInManager,
            Mock.Of<IConfigurationChangeMediator>());
        var friendTester = await PlayerTestHelper.CreatePlayerAsync(friendGameServer.Context).ConfigureAwait(false);
        friendTester.SelectedCharacter!.Name = "FriendAsk";
        var friendTesterMessages = new List<string>();
        Mock.Get(friendTester.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!)
            .Setup(v => v.ShowMessageAsync(It.IsAny<string>(), It.IsAny<MessageType>()))
            .Callback<string, MessageType>((msg, _) => friendTesterMessages.Add(msg))
            .Returns(ValueTask.CompletedTask);

        var addFriendAction = new AddFriendAction();
        await addFriendAction.AddFriendAsync(friendTester, "HumanOff").ConfigureAwait(false);
        var humanFriendMessages = friendTesterMessages.ToList();
        friendTesterMessages.Clear();
        await addFriendAction.AddFriendAsync(friendTester, "BotHero").ConfigureAwait(false);
        var botFriendMessages = friendTesterMessages.ToList();

        // 5. Party & Trade: offline/busy bot matches offline/non-auto-accepting human UX identically.
        var partyAction = new PartyRequestAction();
        humanMessages.Clear();
        await partyAction.HandlePartyRequestAsync(human, offlineHuman).ConfigureAwait(false);
        var humanPartyMsgs = humanMessages.Select(m => m.Replace("HumanOff", "{NAME}", StringComparison.Ordinal)).ToList();

        humanMessages.Clear();
        await partyAction.HandlePartyRequestAsync(human, bot).ConfigureAwait(false);
        var botPartyMsgs = humanMessages.Select(m => m.Replace("BotHero", "{NAME}", StringComparison.Ordinal)).ToList();

        var tradeAction = new TradeRequestAction();
        humanMessages.Clear();
        var humanTradeOk = await tradeAction.RequestTradeAsync(human, offlineHuman).ConfigureAwait(false);
        var humanTradeMsgs = humanMessages.ToList();
        humanMessages.Clear();
        var botTradeOk = await tradeAction.RequestTradeAsync(human, bot).ConfigureAwait(false);
        var botTradeMsgs = humanMessages.ToList();

        Assert.Multiple(() =>
        {
            Assert.That(botDuelMessages, Is.EqualTo(humanDuelMessages));
            Assert.That(botDuelMessages, Is.Empty);
            Mock.Get(human.ViewPlugIns.GetPlugIn<IShowDuelRequestResultPlugIn>()!)
                .Verify(v => v.ShowDuelRequestResultAsync(DuelStartResult.Refused, bot), Times.Once);

            Assert.That(botMailMessages, Is.EqualTo(humanMailMessages));
            Assert.That(botMailMessages, Is.Empty);
            Assert.That(human.Money, Is.EqualTo(5000));
            Assert.That(mailResults, Is.EqualTo(new[] { LetterSendSuccess.MailboxFull, LetterSendSuccess.MailboxFull }));

            Assert.That(storedBot, Is.False);
            Assert.That(botWhisperStoreCount, Is.Zero);
            Assert.That(botWhisperMessages, Has.Count.EqualTo(1));
            Assert.That(botWhisperMessages.FirstOrDefault()?.Replace("BotHero", "{NAME}", StringComparison.Ordinal), Is.EqualTo(humanWhisperMsg));

            Assert.That(botFriendMessages, Is.EqualTo(humanFriendMessages));
            Assert.That(botFriendMessages, Is.Empty);
            friendServerMock.Verify(f => f.FriendRequestAsync("FriendAsk", "BotHero"), Times.Never);

            Assert.That(botPartyMsgs, Is.EqualTo(humanPartyMsgs));
            Assert.That(humanTradeOk, Is.False);
            Assert.That(botTradeOk, Is.False);
            Assert.That(botTradeMsgs, Is.EqualTo(humanTradeMsgs));
        });
    }

    /// <summary>
    /// Should-Fix #2: Admin Activity Log and ItemTraceRegistry must record bot actions for auditing
    /// even when <see cref="BotConfiguration.HideBotsFromPublicListings"/> is true.
    /// </summary>
    [Test]
    public async ValueTask AdminActivityLogAndItemTrace_RetainBotActionsForAuditingAsync()
    {
        var botConfig = new BotConfiguration { HideBotsFromPublicListings = true };
        var actLogFile = Path.Combine(Path.GetTempPath(), $"act-admin-bots-{Guid.NewGuid():N}.json");
        ActivityLogStore.ResetForTests();
        ItemTraceRegistry.ResetForTests();
        try
        {
            var gameContext = GameContextTestHelper.CreateGameContext(
            [
                new PlugInConfiguration
                {
                    TypeId = typeof(BotFeaturePlugIn).GUID,
                    IsActive = true,
                    CustomConfiguration = JsonSerializer.Serialize(botConfig),
                },
                new PlugInConfiguration
                {
                    TypeId = typeof(ActivityLogPlugIn).GUID,
                    IsActive = true,
                    CustomConfiguration = JsonSerializer.Serialize(new ActivityLogConfiguration { Enabled = true, FileName = actLogFile }),
                },
            ]);
            var actLog = gameContext.PlugInManager.GetActivePlugInsOf<IPeriodicTaskPlugIn>().OfType<ActivityLogPlugIn>().First();

            var bot = await CreateBotOnExistingContextAsync(gameContext, "bot_audit", "BotAuditor").ConfigureAwait(false);
            var jewelDef = new Persistence.BasicModel.ItemDefinition { Group = 14, Number = 13, Name = "Jewel of Bless" };
            var lootedItem = new Persistence.BasicModel.Item { Definition = jewelDef };

            actLog.RecordLoot(bot, lootedItem, "Lorencia");
            actLog.RecordNpcBuy(bot, new Persistence.BasicModel.Item { Definition = jewelDef }, "Hanzo", 5000);
            ItemTraceHelper.RecordOrigin(lootedItem, ItemOriginKinds.MonsterDrop, "Bull Fighter", bot, "Lorencia", "Bull Fighter");
            ItemTraceHelper.RecordMove(lootedItem, ItemMoveKinds.Pickup, bot, details: "Lorencia");
            Assert.That(await ItemTraceRegistry.FlushAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false), Is.True);

            var entries = ActivityLogStore.Open(actLogFile).Query(new ActivityLogQuery { Account = "bot_audit" });
            Assert.Multiple(() =>
            {
                Assert.That(entries.Select(e => e.Kind), Is.EquivalentTo(new[] { ActivityKind.Loot, ActivityKind.NpcBuy }));
                Assert.That(entries.All(e => e.Character == "BotAuditor" && e.Account == "bot_audit" && e.IsBot), Is.True);
            });

            var serial = lootedItem.EnsureSerial();
            Assert.That(await ItemTraceRegistry.GetOriginAsync(serial).ConfigureAwait(false), Is.Not.Null);
            Assert.That(await ItemTraceRegistry.GetTimelineAsync(serial).ConfigureAwait(false), Has.Count.EqualTo(1));
            Assert.That(await ItemTraceRegistry.SearchSerialsAsync("bot_audit").ConfigureAwait(false), Does.Contain(serial));
        }
        finally
        {
            ItemTraceRegistry.ResetForTests();
            ActivityLogStore.ResetForTests();
            if (File.Exists(actLogFile))
            {
                File.Delete(actLogFile);
            }
        }
    }

    /// <summary>
    /// Should-Fix #4: <see cref="StateMachine"/>'s <c>AsyncLocal</c> reentrancy scope (and persistence lock reentrancy)
    /// must not flow into fire-and-forget <c>Task.Run</c> work launched during <c>PlayerStateChangedAsync</c>.
    /// </summary>
    [Test]
    public async ValueTask StateMachineReentrancyScope_DoesNotFlowIntoFireAndForgetTasksAsync()
    {
        var whisperFile = Path.Combine(Path.GetTempPath(), $"whisper-flow-{Guid.NewGuid():N}.json");
        try
        {
            var gameContext = GameContextTestHelper.CreateGameContext(
            [
                new PlugInConfiguration
                {
                    TypeId = typeof(OfflineWhisperPlugIn).GUID,
                    IsActive = true,
                    CustomConfiguration = JsonSerializer.Serialize(new OfflineWhisperConfiguration { FileName = whisperFile }),
                },
            ]);
            var whisperPlugIn = OfflineWhisperPlugIn.Get(gameContext)!;
            whisperPlugIn.Delay = TimeSpan.Zero;
            whisperPlugIn.GetStore().Add("FriendSender", "FlowHero", "hello!", DateTime.UtcNow);

            var chatDelivered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var bgTransitionCompletedInsideOuterScope = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseOuterStateChanged = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var bgTaskHolder = new TaskCompletionSource<Task<bool>>(TaskCreationOptions.RunContinuationsAsynchronously);

            var player = new TestFlowPlayer(gameContext);
            var accountMock = new Mock<Account>();
            accountMock.Setup(mock => mock.Attributes).Returns(new List<StatAttribute>());
            accountMock.Setup(mock => mock.UnlockedCharacterClasses).Returns(new List<CharacterClass>());
            player.Account = accountMock.Object;
            await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
            await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
            await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
            var character = PlayerTestHelper.CreateCharacter(gameContext);
            character.Name = "FlowHero";

            Mock.Get(player.ViewPlugIns.GetPlugIn<IChatViewPlugIn>()!)
                .Setup(v => v.ChatMessageAsync(It.IsAny<string>(), It.IsAny<string>(), ChatMessageType.Whisper))
                .Callback(() =>
                {
                    chatDelivered.TrySetResult();
                    // Attempt a state transition from inside the fire-and-forget OfflineWhisperPlugIn Task.Run.
                    var transitionTask = player.PlayerState.TryAdvanceToAsync(PlayerState.Disconnected).AsTask();
                    bgTaskHolder.TrySetResult(transitionTask);
                    bgTransitionCompletedInsideOuterScope.TrySetResult(transitionTask.IsCompleted);
                })
                .Returns(ValueTask.CompletedTask);

            player.PlayerState.StateChanged += async args =>
            {
                if (args.CurrentStateState == PlayerState.EnteredWorld)
                {
                    // Wait until the fire-and-forget whisper delivery task has run while EnteredWorld's StateChanged lock is still held.
                    await chatDelivered.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
                    await releaseOuterStateChanged.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
                }
            };

            var enterTask = player.SetSelectedCharacterAsync(character).AsTask();
            var completedEarly = await bgTransitionCompletedInsideOuterScope.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            releaseOuterStateChanged.SetResult();
            await enterTask.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            var bgTransitionTask = await bgTaskHolder.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            await bgTransitionTask.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);

            Assert.That(completedEarly, Is.False, "Fire-and-forget Task.Run inside StateChanged must block on StateMachine lock instead of inheriting the reentrancy scope.");
        }
        finally
        {
            if (File.Exists(whisperFile))
            {
                File.Delete(whisperFile);
            }
        }
    }

    /// <summary>
    /// G3 (Owner spec, Classic 0.97d realm): Verifies both states of <see cref="BotConfiguration.IncludeBotsInLoadIndicators"/>
    /// (<c>true</c> default and <c>false</c>) on a <c>0.97d</c> Classic ConnectServer/GameServer pair using the old server list
    /// protocol, covering in-game load, admin totals, Website, Hub/plan limit, and real-player capacity.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async ValueTask Classic097dRealm_IncludeBotsInLoadIndicators_BothStatesRespectLoadAdminWebsiteHubAndCapacityAsync()
    {
        var previousStateFile = DeveloperHub.StateFile;
        DeveloperHub.StateFile = null;
        DeveloperHub.ResetMemoryState();
        LicensedPlayerLimit.ResetVerification();
        LicensedPlayerLimit.Reset();
        DeveloperHub.TakePeak(0);
        try
        {
            var gameConfig = new Persistence.BasicModel.GameConfiguration();
            var mapDef = CreateFlatMap(0);
            gameConfig.Maps.Add(mapDef);
            var classicClient = new Persistence.BasicModel.GameClientDefinition
            {
                Season = 0,
                Episode = 97,
                Language = ClientLanguage.English,
                Description = "MU Classic 0.97d",
            };
            var serverDef = new Persistence.BasicModel.GameServerDefinition
            {
                ServerID = 9,
                Description = "Classic 0.97d Realm",
                GameConfiguration = gameConfig,
                ServerConfiguration = new Persistence.BasicModel.GameServerConfiguration
                {
                    MaximumPlayers = 2,
                    Maps = { mapDef },
                },
            };

            var loginServer = new Mock<ILoginServer>();
            loginServer.Setup(l => l.TryLoginAsync(It.IsAny<string>(), It.IsAny<byte>())).ReturnsAsync(true);
            var playerContext = new Mock<IPlayerContext> { DefaultValue = DefaultValue.Mock };
            playerContext
                .Setup(c => c.AuthenticateAsync(It.IsAny<string>(), "pw", It.IsAny<CancellationToken>()))
                .ReturnsAsync(AccountState.Normal);
            playerContext
                .Setup(c => c.GetAccountByLoginNameAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((string login, CancellationToken _) => new Persistence.BasicModel.Account
                {
                    LoginName = login,
                    IsBot = false,
                });
            var persistence = LoginTestSetup.CreatePersistence(playerContext.Object);

            var plugInManager = new PlugInManager(
                [
                    new PlugInConfiguration
                    {
                        TypeId = typeof(BotFeaturePlugIn).GUID,
                        IsActive = true,
                        CustomConfiguration = JsonSerializer.Serialize(new BotConfiguration()),
                    },
                ],
                NullLoggerFactory.Instance,
                null,
                null);
            await using var gameServer = new HNMO.GameServer.GameServer(
                serverDef,
                Mock.Of<IGuildServer>(),
                Mock.Of<IEventPublisher>(),
                loginServer.Object,
                persistence,
                Mock.Of<IFriendServer>(),
                NullLoggerFactory.Instance,
                plugInManager,
                new ConfigurationChangeMediator());
            var activeBotConfig = BotFeaturePlugIn.GetConfiguration(gameServer.Context)!;
            Assert.That(activeBotConfig.IncludeBotsInLoadIndicators, Is.True);

            var csSettings = new Mock<IConnectServerSettings>();
            csSettings.SetupGet(s => s.ServerId).Returns(1);
            csSettings.SetupGet(s => s.Description).Returns("Classic 0.97d ConnectServer");
            csSettings.SetupGet(s => s.Client).Returns(classicClient);
            csSettings.SetupGet(s => s.MaxConnections).Returns(100);
            csSettings.SetupGet(s => s.Timeout).Returns(TimeSpan.FromMinutes(1));
            var connectServer = new HNMO.ConnectServer.ConnectServer(csSettings.Object, NullLoggerFactory.Instance);
            Assert.That(connectServer.ClientVersion, Is.EqualTo(new ClientVersion(0, 97, ClientLanguage.Invariant)));

            var resolver = new Mock<HNMO.Network.IIpAddressResolver>();
            resolver.Setup(r => r.ResolveIPv4Async()).ReturnsAsync(IPAddress.Loopback);
            var listener = new DefaultTcpGameServerListener(
                new Persistence.BasicModel.GameServerEndpoint
                {
                    NetworkPort = 0,
                    Client = classicClient,
                },
                gameServer.CreateServerInfo(),
                gameServer.Context,
                connectServer,
                resolver.Object,
                NullLoggerFactory.Instance,
                listenerPort: 0,
                idleTimeout: null);

            await listener.StartAsync().ConfigureAwait(false);
            try
            {
                // Spawn 2 bots on the 2-slot Classic realm; plan limit is 1.
                LicensedPlayerLimit.Maximum = 1;
                foreach (var botLogin in new[] { "classic_bot_1", "classic_bot_2" })
                {
                    var bot = new OfflinePlayer(gameServer.Context)
                    {
                        Account = new Persistence.BasicModel.Account { LoginName = botLogin, IsBot = true },
                    };
                    await bot.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
                    await bot.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
                    await gameServer.Context.AddPlayerAsync(bot).ConfigureAwait(false);
                }

                // Real humans still enter up to MaximumPlayers = 2 (even with 2 bots pushing Classic ConnectServer load to 100%).
                var human1 = new LoginTestPlayer(gameServer.Context);
                await gameServer.Context.AddPlayerAsync(human1).ConfigureAwait(false);
                await human1.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
                await new LoginAction().LoginAsync(human1, "c_human1", "pw").ConfigureAwait(false);
                Mock.Get(human1.ViewPlugIns.GetPlugIn<IShowLoginResultPlugIn>()!).Verify(v => v.ShowLoginResultAsync(LoginResult.Ok), Times.Once);

                // Plan limit capped at 1 admits only 1st human (0 bots counted in plan/Hub).
                Assert.That(LicensedPlayerLimit.Count, Is.EqualTo(1));
                Assert.That(LicensedPlayerLimit.TotalCount, Is.EqualTo(1));
                Assert.That(DeveloperHub.TakePeak(0), Is.EqualTo(1));

                var serverProviderMock = new Mock<IServerProvider>();
                serverProviderMock.SetupGet(p => p.Servers).Returns([gameServer]);
                var configSourceMock = new Mock<IDataSource<GameConfiguration>>();
                configSourceMock.Setup(c => c.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(gameConfig);
                var readOperations = new ServerReadOperations(
                    serverProviderMock.Object,
                    loginServer.Object,
                    persistence,
                    configSourceMock.Object,
                    Mock.Of<IAdminReadModel>());
                var websiteController = new WebsiteController(
                    new Dictionary<int, IGameServer> { [9] = gameServer },
                    new WorldRegistryService())
                {
                    ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
                };

                // 1. Switch ON (true, default): bots count in Classic 0.97d ConnectServer load AND admin totals, never Website/Hub/plan.
                var classicEntry = connectServer.RegisteredGameServers.Single();
                var overviewOn = await readOperations.OverviewAsync(CancellationToken.None).ConfigureAwait(false);
                var serverRowOn = overviewOn["servers"]!.AsArray().Single()!.AsObject();
                var webOn = (OkObjectResult)websiteController.Get();
                using (var webDoc = JsonDocument.Parse(JsonSerializer.Serialize(webOn.Value!, JsonSerializerOptions.Web)))
                {
                    Assert.That(webDoc.RootElement.GetProperty("servers")[0].GetProperty("players").GetInt32(), Is.EqualTo(1));
                }

                Assert.Multiple(() =>
                {
                    Assert.That(classicEntry.CurrentConnections, Is.EqualTo(3));
                    Assert.That(classicEntry.ServerLoadPercentage, Is.EqualTo(100));
                    Assert.That(connectServer.CurrentGameServerConnections, Is.EqualTo(3));
                    Assert.That(serverRowOn["currentConnections"]!.GetValue<int>(), Is.EqualTo(3));
                    Assert.That(serverRowOn["loggedInConnections"]!.GetValue<int>(), Is.EqualTo(3));
                    Assert.That(serverRowOn["botConnections"]!.GetValue<int>(), Is.EqualTo(2));
                });

                // Raise plan limit so we also prove 2nd human enters 2-slot Classic server while 2 bots are logged in, and 3rd human gets ServerIsFull.
                LicensedPlayerLimit.Maximum = 10;
                var human2 = new LoginTestPlayer(gameServer.Context);
                await gameServer.Context.AddPlayerAsync(human2).ConfigureAwait(false);
                await human2.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
                await new LoginAction().LoginAsync(human2, "c_human2", "pw").ConfigureAwait(false);
                Mock.Get(human2.ViewPlugIns.GetPlugIn<IShowLoginResultPlugIn>()!).Verify(v => v.ShowLoginResultAsync(LoginResult.Ok), Times.Once);

                var human3 = new LoginTestPlayer(gameServer.Context);
                await gameServer.Context.AddPlayerAsync(human3).ConfigureAwait(false);
                await human3.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
                await new LoginAction().LoginAsync(human3, "c_human3", "pw").ConfigureAwait(false);
                Mock.Get(human3.ViewPlugIns.GetPlugIn<IShowLoginResultPlugIn>()!).Verify(v => v.ShowLoginResultAsync(LoginResult.ServerIsFull), Times.Once);

                // 2. Switch OFF (false): disconnect human2 so 1 human + 2 bots remain and ConnectServer receives push with 0 bots.
                activeBotConfig.IncludeBotsInLoadIndicators = false;
                await human2.DisconnectAsync().ConfigureAwait(false);
                _ = DeveloperHub.TakePeak(LicensedPlayerLimit.TotalCount);

                var overviewOff = await readOperations.OverviewAsync(CancellationToken.None).ConfigureAwait(false);
                var serverRowOff = overviewOff["servers"]!.AsArray().Single()!.AsObject();
                var webOff = (OkObjectResult)websiteController.Get();
                using (var webDocOff = JsonDocument.Parse(JsonSerializer.Serialize(webOff.Value!, JsonSerializerOptions.Web)))
                {
                    Assert.That(webDocOff.RootElement.GetProperty("servers")[0].GetProperty("players").GetInt32(), Is.EqualTo(1));
                }

                // Admit an extra bot to confirm Hub/plan peak stays at human count only (1, never bots).
                var extraBot = new OfflinePlayer(gameServer.Context)
                {
                    Account = new Persistence.BasicModel.Account { LoginName = "classic_bot_extra", IsBot = true },
                };
                Assert.That(LicensedPlayerLimit.TryAdmit(extraBot, "classic_bot_extra"), Is.True);
                Assert.That(LicensedPlayerLimit.Count, Is.EqualTo(1));
                Assert.That(LicensedPlayerLimit.TotalCount, Is.EqualTo(1));
                Assert.That(DeveloperHub.TakePeak(LicensedPlayerLimit.TotalCount), Is.EqualTo(1));

                Assert.Multiple(() =>
                {
                    Assert.That(classicEntry.CurrentConnections, Is.EqualTo(1));
                    Assert.That(classicEntry.ServerLoadPercentage, Is.EqualTo(50));
                    Assert.That(connectServer.CurrentGameServerConnections, Is.EqualTo(1));
                    Assert.That(serverRowOff["currentConnections"]!.GetValue<int>(), Is.EqualTo(1));
                    Assert.That(serverRowOff["loggedInConnections"]!.GetValue<int>(), Is.EqualTo(1));
                    Assert.That(serverRowOff["humanConnections"]!.GetValue<int>(), Is.EqualTo(1));
                    Assert.That(serverRowOff["botConnections"]!.GetValue<int>(), Is.EqualTo(0));
                });
            }
            finally
            {
                listener.Stop();
            }
        }
        finally
        {
            LicensedPlayerLimit.ResetVerification();
            LicensedPlayerLimit.Reset();
            DeveloperHub.TakePeak(0);
            DeveloperHub.ResetMemoryState();
            DeveloperHub.StateFile = previousStateFile;
        }
    }

    private static async ValueTask<OfflinePlayer> CreateBotPlayerWithConfigAsync(
        BotConfiguration botConfig,
        params PlugInConfiguration[] extraPlugIns)
    {
        var configs = new List<PlugInConfiguration>
        {
            new()
            {
                TypeId = typeof(BotFeaturePlugIn).GUID,
                IsActive = true,
                CustomConfiguration = JsonSerializer.Serialize(botConfig),
            },
        };
        configs.AddRange(extraPlugIns);
        var gameContext = GameContextTestHelper.CreateGameContext(configs);
        return await CreateBotOnExistingContextAsync(gameContext, "bot_test", "BotAlpha").ConfigureAwait(false);
    }

    private static async ValueTask<OfflinePlayer> CreateBotOnExistingContextAsync(
        IGameContext gameContext,
        string loginName,
        string characterName)
    {
        var bot = await PlayerTestHelper.CreateOfflineLevelingPlayerAsync(gameContext).ConfigureAwait(false);
        bot.Account!.LoginName = loginName;
        bot.Account.IsBot = true;
        bot.SelectedCharacter!.Name = characterName;
        await bot.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        bot.IsAlive = true;
        return bot;
    }

    private static MonsterDefinition CreateSimpleMonster(short number, string designation, int level)
    {
        var monster = new MonsterDefinition
        {
            Number = number,
            Designation = designation,
            ObjectKind = NpcObjectKind.Monster,
        };
        monster.Attributes.Add(new MonsterAttribute { AttributeDefinition = Stats.Level, Value = level });
        monster.Attributes.Add(new MonsterAttribute { AttributeDefinition = Stats.MaximumHealth, Value = 100 });
        monster.Attributes.Add(new MonsterAttribute { AttributeDefinition = Stats.DefensePvm, Value = 0 });
        monster.Attributes.Add(new MonsterAttribute { AttributeDefinition = Stats.MinimumPhysBaseDmg, Value = 1 });
        monster.Attributes.Add(new MonsterAttribute { AttributeDefinition = Stats.MaximumPhysBaseDmg, Value = 2 });
        monster.Attributes.Add(new MonsterAttribute { AttributeDefinition = Stats.AttackRatePvm, Value = 1 });
        monster.Attributes.Add(new MonsterAttribute { AttributeDefinition = Stats.AttackSpeed, Value = 1 });
        return monster;
    }

    private static GameMapDefinition CreateFlatMap(short number)
    {
        var terrain = new byte[256 * 256];
        var map = new Persistence.BasicModel.GameMapDefinition
        {
            Number = number,
            Name = $"Map{number}",
            TerrainData = terrain,
        };
        return map;
    }

    private sealed class TestFlowPlayer(IGameContext gameContext) : Player(gameContext)
    {
        protected override ICustomPlugInContainer<IViewPlugIn> CreateViewPlugInContainer() =>
            new MockViewPlugInContainer();
    }
}
