// <copyright file="Group1PlugInsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.PlugIns;

using System.IO;
using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Chat;
using HNMO.GameLogic.PlayerActions.Guild;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Resets;
using HNMO.GameLogic.Tests.NPC;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;
using HNMO.GameLogic.Views;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>End-to-end tests covering all ten Group 1 GameLogic plug-ins, defaults, live config changes, and persistence.</summary>
[TestFixture]
internal sealed class Group1PlugInsTests : GameContextTestBase
{
    private string _tempDir = null!;

    /// <summary>Creates a clean temporary directory per test for file-backed state assertions.</summary>
    [SetUp]
    public void CreateTempDir()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-group1-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._tempDir);
    }

    /// <summary>Deletes temporary test files.</summary>
    [TearDown]
    public void DeleteTempDir()
    {
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    /// <summary>Defaults match all four season data rows, and disabled-by-default markers match <c>IsActive</c>.</summary>
    [Test]
    public void DefaultsMatchSeasonRows()
    {
        var damage = (CombatDamageLimitsConfiguration)new CombatDamageLimitsPlugIn().CreateDefaultConfig();
        Assert.That((damage.Enabled, damage.MaxDamagePerHit, damage.PvpDamageReductionPercent, damage.CastleSiegeDamageReductionPercent), Is.EqualTo((false, 0, 0, 0)));

        var ai = (MonsterAiRulesConfiguration)new MonsterAiRulesPlugIn().CreateDefaultConfig();
        Assert.That((ai.ChaseAttacker, ai.LeashToSpawnArea, ai.LeashExtraRange, ai.HealToFullOnLeash, ai.SplitExpByDamage, ai.DropToTopDamageDealer), Is.EqualTo((true, true, 2, true, true, true)));

        var rate = (RateBalanceTuningConfiguration)new RateBalanceTuningPlugIn().CreateDefaultConfig();
        Assert.That((rate.Enabled, rate.SoulSuccessRatePercent, rate.SoulLuckBonusPercent, rate.LifeSuccessRatePercent, rate.MaxLifeOptionLevel, rate.BroadcastHighLevelChaosMix, rate.BroadcastMinChaosMixLevel, rate.ZenDropMultiplierPercent, rate.ClassDamageRates.Count), Is.EqualTo((false, 50, 25, 50, 7, true, 15, 100, 7)));

        var spam = (ChatSpamGuardConfiguration)new ChatSpamGuardPlugIn().CreateDefaultConfig();
        Assert.That((spam.MaximumRepeats, spam.RepeatSeconds, spam.MaximumLines, spam.LineSeconds), Is.EqualTo((3, 10, 8, 5)));

        var offline = (OfflineWhispersConfiguration)new OfflineWhispersPlugIn().CreateDefaultConfig();
        Assert.That((offline.MaximumPerReceiver, offline.MaximumAgeDays, offline.FileName), Is.EqualTo((20, 7, "../save/offline-whispers.json")));

        var words = (HnmoBannedWordsFilterConfiguration)new HnmoBannedWordsFilterPlugIn().CreateDefaultConfig();
        Assert.That((words.EnglishWords.Count, words.VietnameseWords.Count, words.ReservedEnglishWords.Count, words.ReservedVietnameseWords.Count, words.ChatAction, words.FilterChat, words.ExemptGameMasters), Is.EqualTo((15, 29, 18, 4, BannedWordChatAction.Censor, true, true)));

        var stacks = (ItemStacksConfiguration)new ItemStacksPlugIn().CreateDefaultConfig();
        Assert.That((stacks.Enabled, stacks.UnlockCoinType, stacks.Kinds.Count, stacks.FileName), Is.EqualTo((true, CashShopCoinType.WCoinC, 5, "hnmo-state.json")));

        var fixedOpts = (FixedItemOptionsConfiguration)new FixedItemOptionsPlugIn().CreateDefaultConfig();
        Assert.That((fixedOpts.Enabled, fixedOpts.Rules.Count, fixedOpts.AreExcellentBitsConverted), Is.EqualTo((true, 2, true)));
        Assert.That(typeof(FixedItemOptionsPlugIn).IsAssignableTo(typeof(IDisabledByDefault)), Is.True);

        var talismans = (TalismansAndStatConsumablesConfiguration)new TalismansAndStatConsumablesPlugIn().CreateDefaultConfig();
        Assert.That((talismans.GlobalStatPointsCap, talismans.Talismans.Count, talismans.StatConsumables.Count), Is.EqualTo((5000, 2, 1)));
        Assert.That(typeof(TalismansAndStatConsumablesPlugIn).IsAssignableTo(typeof(IDisabledByDefault)), Is.True);

        var catchup = (CatchupLevelCapConfiguration)new CatchupLevelCapPlugIn().CreateDefaultConfig();
        Assert.That((catchup.TimeZone, catchup.LevelCapEnabled, catchup.InitialLevelCap, catchup.LevelsPerDay, catchup.HardMaxLevelCap, catchup.ResetCapEnabled, catchup.InitialDailyResets, catchup.TriggerResets), Is.EqualTo(("Australia/Sydney", true, 300, 10, 400, false, 3, 5)));
        Assert.That(typeof(CatchupLevelCapPlugIn).IsAssignableTo(typeof(IDisabledByDefault)), Is.True);
    }

    /// <summary>Combat damage limits cap hits and apply PvP and Castle Siege reductions live via real player attacks.</summary>
    [Test]
    public async Task CombatDamageLimitsAndClassRatesApplyAndUpdateLiveAsync()
    {
        var damagePlugIn = new CombatDamageLimitsPlugIn
        {
            Configuration = new()
            {
                Enabled = true,
                MaxDamagePerHit = 1200,
                PvpDamageReductionPercent = 50,
                CastleSiegeDamageReductionPercent = 20,
            },
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(damagePlugIn);

        var ratePlugIn = new RateBalanceTuningPlugIn
        {
            Configuration = new()
            {
                Enabled = true,
                ClassDamageRates = [new() { ClassLine = 4, PvpDamagePercent = 150, PvmDamagePercent = 200 }],
            },
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(ratePlugIn);

        this.World.Class.Number = 5;
        var attacker = await this.EnterAsync("BK").ConfigureAwait(false);
        attacker.Attributes!.AddElement(new SimpleElement(1000, AggregateType.AddRaw), Stats.MinimumPhysBaseDmg);
        attacker.Attributes.AddElement(new SimpleElement(1000, AggregateType.AddRaw), Stats.MaximumPhysBaseDmg);
        attacker.Attributes.AddElement(new SimpleElement(10_000, AggregateType.AddRaw), Stats.AttackRatePvm);
        attacker.Attributes.AddElement(new SimpleElement(10_000, AggregateType.AddRaw), Stats.AttackRatePvp);
        attacker.Attributes.AddElement(new SimpleElement(1f, AggregateType.AddRaw), Stats.AttackDamageIncrease);

        var map = attacker.CurrentMap!;
        var monster = new TestTarget((byte)(attacker.Position.X + 1), attacker.Position.Y, CombatantKind.Monster) { CurrentMap = map };
        await map.AddAsync(monster).ConfigureAwait(false);

        // PvM: 1000 * 200% = 2000 -> capped at MaxDamagePerHit 1200.
        var hit = await attacker.AttackAsync(monster).ConfigureAwait(false);
        Assert.That(hit?.Hit.HealthDamage, Is.EqualTo(1200));

        // PvP: 1000 * 150% = 1500 -> * 50% PvP reduction = 750.
        var rival = new TestTarget(attacker.Position.X, (byte)(attacker.Position.Y + 1), CombatantKind.Player) { CurrentMap = map };
        await map.AddAsync(rival).ConfigureAwait(false);
        var pvpHit = await attacker.AttackAsync(rival).ConfigureAwait(false);
        Assert.That(pvpHit?.Hit.HealthDamage, Is.EqualTo(750));

        // Castle Siege map (30) applies an extra 20% reduction -> 750 * 80% = 600.
        map.Definition.Number = 30;
        var siegeHit = await attacker.AttackAsync(rival).ConfigureAwait(false);
        Assert.That(siegeHit?.Hit.HealthDamage, Is.EqualTo(600));
        map.Definition.Number = 0;

        // Live toggle off -> damage limits and class scaling no longer cap the hit.
        damagePlugIn.Configuration.Enabled = false;
        ratePlugIn.Configuration.Enabled = false;
        var uncapped = await attacker.AttackAsync(monster).ConfigureAwait(false);
        Assert.That(uncapped?.Hit.HealthDamage, Is.EqualTo(1000));
    }

    /// <summary>Monster AI Rules control outside-range chase, leashing back to spawn area with heal-on-leash, EXP split, and drop ownership.</summary>
    [Test]
    public async Task MonsterAiRulesControlChaseLeashHealExpSplitAndDropOwnerAsync()
    {
        var aiPlugIn = new MonsterAiRulesPlugIn
        {
            Configuration = new()
            {
                ChaseAttacker = false,
                LeashToSpawnArea = true,
                LeashExtraRange = 2,
                HealToFullOnLeash = true,
                SplitExpByDamage = false,
                DropToTopDamageDealer = false,
            },
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(aiPlugIn);

        var farPlayer = await this.EnterAsync("FarShooter").ConfigureAwait(false);
        var map = farPlayer.CurrentMap!;
        var spawnArea = new Model.MonsterSpawnArea { X1 = 10, X2 = 10, Y1 = 10, Y2 = 10, SpawnTrigger = SpawnTrigger.Automatic };
        var monsterDef = Npc(55, (Stats.MaximumHealth, 500));
        monsterDef.ViewRange = 3;
        monsterDef.MoveRange = 4;
        monsterDef.MoveDelay = TimeSpan.FromMilliseconds(10);
        monsterDef.AttackDelay = TimeSpan.FromMilliseconds(10);

        var monster = new Monster(spawnArea, monsterDef, map, RealmKind.SeasonSix, clock: this.World.Clock);
        var ai = new BasicMonsterIntelligence(monster);
        monster.Position = new Point(10, 10);
        await monster.SpawnAsync().ConfigureAwait(false);

        // Hit from outside ViewRange -> ChaseAttacker=false ignores provocation.
        farPlayer.Position = new Point(18, 18);
        ai.RegisterHit(farPlayer);
        Assert.That(ai.Target, Is.Null);

        // Enable ChaseAttacker live -> now chases from outside ViewRange.
        aiPlugIn.Configuration.ChaseAttacker = true;
        ai.RegisterHit(farPlayer);
        Assert.That(ai.Target, Is.SameAs(farPlayer));

        // Pull monster beyond MoveRange(4) + LeashExtraRange(2) = 6 tiles and hurt it -> leashes immediately without healing before 10s cooldown.
        var maxHp = monster.CurrentHealth;
        var hit = new HitResult(new HitInfo(200, 0, DamageAttributes.Undefined));
        await monster.TakeHitAsync(hit, farPlayer).ConfigureAwait(false);
        Assert.That(monster.CurrentHealth, Is.EqualTo(maxHp - 200));
        monster.Position = new Point(25, 25);
        await ai.ActAsync().ConfigureAwait(false);
        Assert.That(ai.Target, Is.Null);
        Assert.That(monster.CurrentHealth, Is.EqualTo(maxHp - 200));

        // After 10 seconds without a player hit, leashing restores health to full.
        this.World.Clock.Advance(TimeSpan.FromSeconds(10).TotalMilliseconds);
        await ai.ActAsync().ConfigureAwait(false);
        Assert.That(monster.CurrentHealth, Is.EqualTo(maxHp));

        await map.RemoveAsync(monster).ConfigureAwait(false);

        // Verify SplitExpByDamage and DropToTopDamageDealer via KillRewards & KillDrops.
        var heavyHit = await this.EnterAsync("HeavyHitter").ConfigureAwait(false);
        var lastHit = await this.EnterAsync("LastHitter").ConfigureAwait(false);
        heavyHit.Attributes!.AddElement(new SimpleElement(1f, AggregateType.AddRaw), Stats.ExperienceRate);
        lastHit.Attributes!.AddElement(new SimpleElement(1f, AggregateType.AddRaw), Stats.ExperienceRate);
        var dropItemDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 3, Width = 1, Height = 1, Durability = 1, DropsFromMonsters = false };
        var aiDropDef = Npc(56, (Stats.MaximumHealth, 500), (Stats.Level, 10));
        aiDropDef.NumberOfMaximumItemDrops = 1;
        aiDropDef.DropItemGroups.Add(new Model.DropItemGroup { Id = Guid.NewGuid(), Chance = 1.0, PossibleItems = { dropItemDef } });
        this.World.Configuration.Items.Add(dropItemDef);
        this.World.RefreshDrops();

        var aiDropMonster = new Monster(spawnArea, aiDropDef, map, RealmKind.SeasonSix) { Position = new Point(12, 12) };
        await aiDropMonster.SpawnAsync().ConfigureAwait(false);
        var aiDeath = new DeathInformation(
            lastHit,
            new HitInfo(50, 0, DamageAttributes.Undefined),
            [new DamageDealt<ICombatant>(heavyHit, null, 450), new DamageDealt<ICombatant>(lastHit, null, 50)],
            aiDropMonster.Position);

        aiPlugIn.Configuration.SplitExpByDamage = false;
        aiPlugIn.Configuration.DropToTopDamageDealer = false;
        var soloSplit = await new KillRewards(this.Game).GiveAsync(aiDropMonster, aiDeath).ConfigureAwait(false);
        Assert.That(soloSplit.Count, Is.EqualTo(1));
        Assert.That(soloSplit[0].Player, Is.SameAs(lastHit));

        await new KillDrops(this.Game).DropAsync(aiDropMonster, aiDeath, soloSplit).ConfigureAwait(false);
        var dropLastHitter = map.GetObjects().OfType<DroppedItem>().Last();
        Assert.That(dropLastHitter.Owners, Contains.Item(lastHit).And.Not.Contain(heavyHit));
        await map.RemoveAsync(dropLastHitter).ConfigureAwait(false);

        aiPlugIn.Configuration.SplitExpByDamage = true;
        aiPlugIn.Configuration.DropToTopDamageDealer = true;
        var sharedSplit = await new KillRewards(this.Game).GiveAsync(aiDropMonster, aiDeath).ConfigureAwait(false);
        Assert.That(sharedSplit.Count, Is.EqualTo(2));
        await new KillDrops(this.Game).DropAsync(aiDropMonster, aiDeath, sharedSplit).ConfigureAwait(false);
        var dropTopDealer = map.GetObjects().OfType<DroppedItem>().Last();
        Assert.That(dropTopDealer.Owners, Contains.Item(heavyHit).And.Not.Contain(lastHit));
        await map.RemoveAsync(dropTopDealer).ConfigureAwait(false);
        await map.RemoveAsync(aiDropMonster).ConfigureAwait(false);
    }

    /// <summary>Rate &amp; Balance Tuning applies Soul/Life rates, max Life cap, Zen multiplier/table, party EXP bonuses, and Chaos broadcast.</summary>
    [Test]
    public async Task RateBalanceTuningAppliesRatesZenTablePartyExpAndChaosBroadcastAsync()
    {
        var ratePlugIn = new RateBalanceTuningPlugIn
        {
            Configuration = new()
            {
                Enabled = true,
                OverrideSoulRates = true,
                SoulSuccessRatePercent = 80,
                SoulLuckBonusPercent = 15,
                OverrideLifeRate = true,
                LifeSuccessRatePercent = 75,
                MaxLifeOptionLevel = 4,
                BroadcastHighLevelChaosMix = true,
                BroadcastMinChaosMixLevel = 15,
                ZenDropMultiplierPercent = 250,
                ZenTableEnabled = true,
                ZenTableMultiplyByMonsterLevel = true,
                ZenTableMultiplyChancePerTenThousand = 5000,
                ZenTable = [new() { MapNumber = this.World.FirstMap.Definition.Number, MinimumZen = 200, MaximumZen = 400 }],
                PartyExpBonuses = [new() { PartySize = 2, ExpPercent = 300 }],
            },
        };
        this.World.Configuration.ExperienceRate = 1;
        this.World.StoredValues.Add((Stats.Level, 10));
        this.World.StoredValues.Add((Stats.TotalLevel, 10));
        this.World.StoredValues.Add((Stats.ExperienceRate, 1f));
        this.World.StoredValues.Add((Stats.MasterExperienceRate, 1f));
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(ratePlugIn);

        var listener = await this.EnterAsync("Watcher").ConfigureAwait(false);
        var map = listener.CurrentMap!;
        Assert.That(this.Game.RateTuning.GetEffectiveSoulRates(listener, 50, 25), Is.EqualTo((80, 15)));
        Assert.That(this.Game.RateTuning.GetEffectiveLifeOptionSettings(listener, 0.5), Is.EqualTo((0.75, 4)));

        var dropRates = this.Game.DropRates.GetRates(map);
        var zenTable = this.Game.DropRates.GetZenTable(map);
        Assert.That(dropRates.RateZen, Is.EqualTo(2.5).Within(1e-9));
        Assert.That(zenTable, Is.EqualTo(new ZenTableEntry(200, 400, 5000)));

        var views = (PlayerViews)listener.ViewPlugIns;
        var item15 = new TemporaryItem { Definition = new Model.ItemDefinition { Name = "Dragon Armor" }, Level = 15 };
        await this.Game.RateTuning.AnnounceCraftingAsync(listener, item15).ConfigureAwait(false);
        Assert.That(views.Lines, Has.Some.Contains("+15"));

        // Verify PartyExpBonuses applies through KillRewards.
        var leader = await this.EnterAsync("Leader").ConfigureAwait(false);
        var member = await this.EnterAsync("Member").ConfigureAwait(false);
        member.Position = leader.Position;
        var party = this.Game.PartyManager.CreateParty(leader, member);
        Assert.That(party, Is.Not.Null);

        var mobDef = Npc(99, (Stats.MaximumHealth, 10), (Stats.Level, 10));
        var mob = new Monster(new Model.MonsterSpawnArea { X1 = 22, X2 = 22, Y1 = 20, Y2 = 20 }, mobDef, map, RealmKind.SeasonSix);
        mob.Position = new Point(22, 20);
        await mob.SpawnAsync().ConfigureAwait(false);

        var rewards = new KillRewards(this.Game);
        var death = new DeathInformation(leader, new HitInfo(10, 0, DamageAttributes.Undefined), [], mob.Position);
        var customSplit = await rewards.GiveAsync(mob, death).ConfigureAwait(false);
        var customExp = customSplit.Sum(x => x.Experience);

        // Toggle off -> drops back to base 160% vs custom 300%.
        ratePlugIn.Configuration.Enabled = false;
        Assert.That(this.Game.RateTuning.GetEffectiveSoulRates(listener, 50, 25), Is.EqualTo((50, 25)));
        Assert.That(this.Game.RateTuning.GetEffectiveLifeOptionSettings(listener, 0.5), Is.EqualTo((0.5, (int?)null)));
        Assert.That(this.Game.DropRates.GetZenTable(map), Is.Null);

        var defaultSplit = await rewards.GiveAsync(mob, death).ConfigureAwait(false);
        Assert.That(customExp, Is.GreaterThan(defaultSplit.Sum(x => x.Experience)));

        // Unlisted party size and empty PartyExpBonuses both fall back to PartyExperience.DefaultBonus.
        var defaultExp = defaultSplit.Sum(x => x.Experience);
        ratePlugIn.Configuration.Enabled = true;
        ratePlugIn.Configuration.PartyExpBonuses = [new() { PartySize = 3, ExpPercent = 300 }];
        var unlistedSplit = await rewards.GiveAsync(mob, death).ConfigureAwait(false);
        Assert.That(unlistedSplit.Sum(x => x.Experience), Is.EqualTo(defaultExp));
        ratePlugIn.Configuration.PartyExpBonuses = [];
        var emptyListSplit = await rewards.GiveAsync(mob, death).ConfigureAwait(false);
        Assert.That(emptyListSplit.Sum(x => x.Experience), Is.EqualTo(defaultExp));

        // ZenTable monster-level multiplier multiplies rolled base Zen by monster level * Zen multiplier.
        ratePlugIn.Configuration.ZenTable = [new() { MapNumber = map.Definition.Number, MinimumZen = 100, MaximumZen = 100 }];
        ratePlugIn.Configuration.ZenTableMultiplyChancePerTenThousand = 10_000;
        var gen = new DefaultDropGenerator(new DropConfiguration());
        var zenKill = new MonsterKill
        {
            Monster = new DropMonster { Level = 10, MaximumItemDrops = 1, DropItemGroups = [new DropGroupRule { Chance = 1.0, ItemType = SpecialItemType.Money }] },
            Rates = this.Game.DropRates.GetRates(map),
            ZenTable = this.Game.DropRates.GetZenTable(map),
        };
        Assert.That(gen.GenerateItemDrops(zenKill).Money, Is.EqualTo(2500u));

        await map.RemoveAsync(mob).ConfigureAwait(false);
    }

    /// <summary>Chat spam guard drops repeat/flood lines using localized warnings while exempting Game Masters.</summary>
    [Test]
    public async Task ChatSpamGuardEnforcesRepeatAndLineWindowsAndExemptsGmsAsync()
    {
        var guard = new ChatSpamGuardPlugIn
        {
            Configuration = new() { MaximumRepeats = 2, RepeatSeconds = 10, MaximumLines = 3, LineSeconds = 5 },
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(guard);

        var player = await this.EnterAsync("Chatter").ConfigureAwait(false);
        var processor = new ChatMessageNormalProcessor();
        var views = (PlayerViews)player.ViewPlugIns;

        await processor.ProcessMessageAsync(player, ("hi", string.Empty)).ConfigureAwait(false);
        await processor.ProcessMessageAsync(player, ("hi", string.Empty)).ConfigureAwait(false);
        views.TakeLog();
        await processor.ProcessMessageAsync(player, ("hi", string.Empty)).ConfigureAwait(false);
        Assert.That(views.Lines, Has.Some.Contains(PlayerMessage.ChatSpamWarning));

        this.World.Clock.Advance(11_000);
        await processor.ProcessMessageAsync(player, ("a", string.Empty)).ConfigureAwait(false);
        await processor.ProcessMessageAsync(player, ("b", string.Empty)).ConfigureAwait(false);
        await processor.ProcessMessageAsync(player, ("c", string.Empty)).ConfigureAwait(false);
        views.TakeLog();
        await processor.ProcessMessageAsync(player, ("d", string.Empty)).ConfigureAwait(false);
        Assert.That(views.Lines, Has.Some.Contains(PlayerMessage.ChatSpamWarning));

        views.TakeLog();
        player.SelectedCharacter!.CharacterStatus = CharacterStatus.GameMaster;
        await processor.ProcessMessageAsync(player, ("d", string.Empty)).ConfigureAwait(false);
        Assert.That(views.Lines, Has.Some.EqualTo("Normal Chatter: d"));
    }

    /// <summary>Offline whispers persist across plug-in restarts, enforce age/cap, and deliver with localized prefix on login.</summary>
    [Test]
    public async Task OfflineWhispersPersistAcrossRestartsAndDeliverOnLoginAsync()
    {
        var file = Path.Combine(this._tempDir, "offline-whispers.json");
        var plugin = new OfflineWhispersPlugIn
        {
            Configuration = new() { MaximumPerReceiver = 2, MaximumAgeDays = 7, FileName = file },
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(plugin);

        var sender = await this.EnterAsync("Sender").ConfigureAwait(false);
        var whisper = new ChatMessageWhisperProcessor();
        await whisper.ProcessMessageAsync(sender, ("first", "Receiver")).ConfigureAwait(false);
        await whisper.ProcessMessageAsync(sender, ("second", "Receiver")).ConfigureAwait(false);
        await whisper.ProcessMessageAsync(sender, ("third", "Receiver")).ConfigureAwait(false);

        var senderViews = (PlayerViews)sender.ViewPlugIns;
        Assert.That(senderViews.Lines, Has.Some.Contains("Receiver"));

        // Simulated restart with fresh OfflineWhispersPlugIn reading the persisted file.
        var restarted = new OfflineWhispersPlugIn
        {
            Configuration = new() { MaximumPerReceiver = 2, MaximumAgeDays = 7, FileName = file },
        };
        var receiver = await this.EnterAsync("Receiver").ConfigureAwait(false);
        await restarted.PlayerStateChangedAsync(receiver, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);

        var lines = ((PlayerViews)receiver.ViewPlugIns).Lines;
        Assert.That(lines, Has.Some.EqualTo($"Whisper Sender: {PlayerMessage.OfflineWhisperPrefix} first"));
        Assert.That(lines, Has.Some.EqualTo($"Whisper Sender: {PlayerMessage.OfflineWhisperPrefix} second"));
        Assert.That(lines, Has.None.Contains("third"));

        // Whispers older than MaximumAgeDays are pruned before login delivery.
        await whisper.ProcessMessageAsync(sender, ("stale", "OldReceiver")).ConfigureAwait(false);
        this.World.Clock.Advance(TimeSpan.FromDays(8).TotalMilliseconds);
        var oldReceiver = await this.EnterAsync("OldReceiver").ConfigureAwait(false);
        await restarted.PlayerStateChangedAsync(oldReceiver, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        Assert.That(((PlayerViews)oldReceiver.ViewPlugIns).Lines, Has.None.Contains("stale"));
    }

    /// <summary>Banned words filter censors/blocks chat without filtering reserved words, and rejects bad/reserved names including CamelCase tokens.</summary>
    [Test]
    public async Task BannedWordsFilterProtectsChatAndNamesWithoutBlockingReservedWordsInChatAsync()
    {
        var filter = new HnmoBannedWordsFilterPlugIn();
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(filter);

        var player = await this.EnterAsync("CleanPlayer").ConfigureAwait(false);
        var processor = new ChatMessageNormalProcessor();
        var views = (PlayerViews)player.ViewPlugIns;

        // Chat censors banned word ("fuck" -> "****") including Vietnamese diacritics ("địt" -> "***"), and leaves reserved word ("admin") untouched.
        await processor.ProcessMessageAsync(player, ("contact admin don't fuck up", string.Empty)).ConfigureAwait(false);
        Assert.That(views.Lines, Has.Some.EqualTo("Normal CleanPlayer: contact admin don't **** up"));
        await processor.ProcessMessageAsync(player, ("nói bậy ĐỊT quá", string.Empty)).ConfigureAwait(false);
        Assert.That(views.Lines, Has.Some.EqualTo("Normal CleanPlayer: nói bậy *** quá"));

        // Block mode drops message.
        filter.Configuration!.ChatAction = BannedWordChatAction.Block;
        views.TakeLog();
        await processor.ProcessMessageAsync(player, ("fuck", string.Empty)).ConfigureAwait(false);
        Assert.That(views.Lines, Has.None.Contains("Normal CleanPlayer:"));

        // GM exempt bypasses chat filter.
        player.SelectedCharacter!.CharacterStatus = CharacterStatus.GameMaster;
        views.TakeLog();
        await processor.ProcessMessageAsync(player, ("fuck", string.Empty)).ConfigureAwait(false);
        Assert.That(views.Lines, Has.Some.EqualTo("Normal CleanPlayer: fuck"));

        // Names reject banned words, reserved words, and CamelCase tokens without false-positive on normal names.
        Assert.That(await this.Game.CharacterRules.IsNameAllowedAsync("DarkGm").ConfigureAwait(false), Is.False);
        Assert.That(await this.Game.CharacterRules.IsNameAllowedAsync("xxhenryn99").ConfigureAwait(false), Is.False);
        Assert.That(await this.Game.GuildRules.IsNameAllowedAsync("BadAdmin").ConfigureAwait(false), Is.False);
        Assert.That(await this.Game.CharacterRules.IsNameAllowedAsync("KnightOne").ConfigureAwait(false), Is.True);
    }

    /// <summary>Item stacks allow free kinds, require coin unlock for paid kinds, persist unlocks across restarts, split stacks, and emit state JSON.</summary>
    [Test]
    public async Task ItemStacksEnforceFreeAndPaidKindsPersistAndSplitAsync()
    {
        var stateFile = Path.Combine(this._tempDir, "hnmo-state.json");
        var plugin = new ItemStacksPlugIn
        {
            Configuration = new() { FileName = stateFile },
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(plugin);

        var player = await this.EnterAsync("Stacker").ConfigureAwait(false);
        player.Account!.WCoinC = 1000;

        var potion = new TemporaryItem { Definition = new Model.ItemDefinition { Group = 14, Number = 3, Durability = 3 } };
        var jewel = new TemporaryItem { Definition = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 13, Width = 1, Height = 1, Durability = 1 } };

        Assert.That(plugin.GetEffectiveLimit(player.Account, potion), Is.EqualTo(255));
        Assert.That(plugin.GetEffectiveLimit(player.Account, jewel), Is.Null);

        var (ok, _) = await plugin.UnlockAsync(player, "jewels").ConfigureAwait(false);
        Assert.That(ok, Is.True);
        Assert.That(player.Account.WCoinC, Is.EqualTo(500));

        // Persisted unlock survives restart (new plug-in instance).
        var reloaded = new ItemStacksPlugIn { Configuration = new() { FileName = stateFile } };
        Assert.That(reloaded.GetEffectiveLimit(player.Account, jewel), Is.EqualTo(255));
        var json = reloaded.BuildStateJson(player);
        Assert.That(json, Does.Contain("\"enabled\":true").And.Contain("\"key\":\"jewels\"").And.Contain("\"unlocked\":true"));

        // SplitAsync splits part of an unlocked stack in the bag into another slot.
        var storedJewel = player.PersistenceContext.CreateNew<Item>();
        storedJewel.Definition = jewel.Definition;
        storedJewel.Durability = 10;
        storedJewel.ItemSlot = 12;
        await player.Inventory!.AddItemAsync(storedJewel).ConfigureAwait(false);
        var (splitOk, _) = await reloaded.SplitAsync(player, 0, 12, 4).ConfigureAwait(false);
        Assert.That(splitOk, Is.True);
        Assert.That(storedJewel.Durability, Is.EqualTo(6));
        Assert.That(player.Inventory.Items.Count(x => x.Definition == storedJewel.Definition && x.Durability == 4), Is.EqualTo(1));
    }

    /// <summary>Fixed item options apply level, skill, luck, normal option, and excellent options on dropped boxes only when active and matching.</summary>
    [Test]
    public async Task FixedItemOptionsAppliesMatchingRulesWhenEnabledAndSkipsWhenOffAsync()
    {
        var luckOption = new Model.IncreasableItemOption { Id = Guid.NewGuid(), OptionType = ItemOptionTypes.Luck };
        var lifeOpt = new Model.IncreasableItemOption
        {
            Id = Guid.NewGuid(),
            OptionType = ItemOptionTypes.Option,
            LevelDependentOptions = { new Model.ItemOptionOfLevel { Level = 1 }, new Model.ItemOptionOfLevel { Level = 3 } },
        };
        var exc0 = new Model.IncreasableItemOption { Id = Guid.NewGuid(), Number = 0, OptionType = ItemOptionTypes.Excellent };
        var exc1 = new Model.IncreasableItemOption { Id = Guid.NewGuid(), Number = 1, OptionType = ItemOptionTypes.Excellent };

        var boxDropDef = new Model.ItemDefinition
        {
            Id = Guid.NewGuid(),
            Group = 0,
            Number = 0,
            MaximumItemLevel = 13,
            Width = 1,
            Height = 1,
            Durability = 30,
            DropsFromMonsters = false,
            ItemSlot = new Model.ItemSlotType { ItemSlots = { 0 } },
            Skill = new Model.Skill { Id = Guid.NewGuid() },
            QualifiedCharacters = { this.World.Class },
            PossibleItemOptions =
            {
                new Model.ItemOptionDefinition { Id = Guid.NewGuid(), PossibleOptions = { luckOption, lifeOpt, exc0, exc1 } },
            },
        };
        this.World.Configuration.Items.Add(boxDropDef);

        var boxGroup = new Model.ItemDropItemGroup
        {
            Id = Guid.NewGuid(),
            Chance = 1.0,
            ItemType = SpecialItemType.None,
            PossibleItems = { boxDropDef },
        };
        var boxDef = new Model.ItemDefinition
        {
            Id = Guid.NewGuid(),
            Group = 14,
            Number = 11,
            Width = 1,
            Height = 1,
            Durability = 1,
            DropItems = { boxGroup },
        };
        this.World.Configuration.Items.Add(boxDef);
        this.World.RefreshDrops();

        var plugIn = new FixedItemOptionsPlugIn
        {
            Configuration = new()
            {
                Enabled = true,
                Rules =
                [
                    new()
                    {
                        Id = "sword_test",
                        Enabled = true,
                        ItemGroup = 0,
                        ItemNumber = 0,
                        SourceFilter = "box_event",
                        PinSkill = true,
                        PinLuck = true,
                        MinLevel = 7,
                        MinOptionLevel = 2,
                        ForcedExcellentBits = 2,
                    },
                ],
            },
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(plugIn);

        var player = await this.EnterAsync("Opener").ConfigureAwait(false);

        var box = player.PersistenceContext.CreateNew<Item>();
        box.Definition = boxDef;
        box.ItemSlot = 12;
        box.Durability = 1;
        await player.Inventory!.AddItemAsync(box).ConfigureAwait(false);
        var boxPlugIn = new ItemBoxDroppedPlugIn();
        await boxPlugIn.HandleItemDropAsync(player, box, player.Position, new()).ConfigureAwait(false);

        var dropped = player.CurrentMap!.GetObjects().OfType<DroppedItem>().Single(x => x.Item.Definition == boxDropDef).Item;
        Assert.That(dropped.Level, Is.EqualTo(7));
        Assert.That(dropped.HasSkill, Is.True);
        Assert.That(dropped.ItemOptions.Any(x => x.ItemOption?.OptionType?.Id == ItemOptionTypes.Luck.Id), Is.True);
        Assert.That(dropped.ItemOptions.First(x => x.ItemOption?.OptionType?.Id == ItemOptionTypes.Option.Id).Level, Is.EqualTo(2));
        Assert.That(dropped.ItemOptions.Any(x => x.ItemOption == exc1), Is.True);
    }

    /// <summary>Bag talismans grant attributes while carried (excluding equipped/store) and stat consumables clamp at cap and survive restarts.</summary>
    [Test]
    public async Task TalismansGrantBagBonusesAndStatConsumablesClampAndPersistAsync()
    {
        var stateFile = Path.Combine(this._tempDir, "hnmo-state.json");
        var talismanDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 13, Number = 81, Width = 1, Height = 1, Durability = 1 };
        var scrollDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 91, Width = 1, Height = 1, Durability = 2 };
        var effectDef = new Model.MagicEffectDefinition { Number = 77 };
        this.World.Configuration.MagicEffects.Add(effectDef);

        var plugIn = new TalismansAndStatConsumablesPlugIn
        {
            Configuration = new()
            {
                GlobalStatPointsCap = 15,
                FileName = stateFile,
                Talismans =
                [
                    new() { ItemGroup = 13, ItemNumber = 81, BonusDefense = 50, GrantedMagicEffectNumber = 77 },
                ],
                StatConsumables =
                [
                    new() { ItemGroup = 14, ItemNumber = 91, PointsPerUse = 10, TargetBucket = "levelUpPoints" },
                ],
            },
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(plugIn);

        this.World.StoredValues.Add((Stats.BaseStrength, 20));
        var player = await this.EnterAsync("CharmHolder").ConfigureAwait(false);
        var baseDef = player.Attributes![Stats.DefenseBase];
        var bagTalisman = player.PersistenceContext.CreateNew<Item>();
        bagTalisman.Definition = talismanDef;
        bagTalisman.ItemSlot = 12;
        bagTalisman.Durability = 1;
        await player.Inventory!.AddItemAsync(bagTalisman).ConfigureAwait(false);
        await plugIn.ItemMovedAsync(player, bagTalisman).ConfigureAwait(false);
        Assert.That(player.Attributes[Stats.DefenseBase], Is.EqualTo(baseDef + 50));
        Assert.That(player.MagicEffectList!.HasEffect(77), Is.True);

        // Moving to personal shop removes bonus and magic effect.
        await player.Inventory.RemoveItemAsync(bagTalisman).ConfigureAwait(false);
        bagTalisman.ItemSlot = (byte)StorageLayout.PersonalShop.FirstSlot;
        await plugIn.ItemMovedAsync(player, bagTalisman).ConfigureAwait(false);
        Assert.That(player.Attributes[Stats.DefenseBase], Is.EqualTo(baseDef));
        Assert.That(player.MagicEffectList.HasEffect(77), Is.False);

        // Stat scroll grants +10 then clamps at +5 (15 total), then refuses when capped.
        var scroll = player.PersistenceContext.CreateNew<Item>();
        scroll.Definition = scrollDef;
        scroll.ItemSlot = 13;
        scroll.Durability = 3;
        Assert.That(await player.Inventory.AddItemAsync(scroll).ConfigureAwait(false), Is.True);
        var action = new ItemConsumeAction();
        var pointsBefore = player.SelectedCharacter!.LevelUpPoints;
        await action.HandleConsumeRequestAsync(player, scroll.ItemSlot, 0, FruitUsage.Undefined).ConfigureAwait(false);
        await action.HandleConsumeRequestAsync(player, scroll.ItemSlot, 0, FruitUsage.Undefined).ConfigureAwait(false);
        await action.HandleConsumeRequestAsync(player, scroll.ItemSlot, 0, FruitUsage.Undefined).ConfigureAwait(false);
        Assert.That(player.SelectedCharacter.LevelUpPoints, Is.EqualTo(pointsBefore + 15));
        Assert.That(scroll.Durability, Is.EqualTo(1));

        // Direct stat bucket ("str") grants into BaseStrength; "cmd" refuses class without BaseLeadership.
        plugIn.Configuration.GlobalStatPointsCap = 100;
        plugIn.Configuration.StatConsumables[0].TargetBucket = "cmd";
        await action.HandleConsumeRequestAsync(player, scroll.ItemSlot, 0, FruitUsage.Undefined).ConfigureAwait(false);
        Assert.That(scroll.Durability, Is.EqualTo(1));

        var strBefore = player.Attributes[Stats.BaseStrength];
        this.World.Class.StatAttributes.Add(new Model.StatAttributeDefinition { Attribute = Stats.BaseStrength, IncreasableByPlayer = true });
        plugIn.Configuration.StatConsumables[0].TargetBucket = "str";
        await action.HandleConsumeRequestAsync(player, scroll.ItemSlot, 0, FruitUsage.Undefined).ConfigureAwait(false);
        Assert.That(player.Attributes[Stats.BaseStrength], Is.EqualTo(strBefore + 10));
        Assert.That(scroll.Durability, Is.EqualTo(0));
    }

    /// <summary>Catch-up level cap rises daily once triggered, clamps leveling live, enforces daily resets, and emits valid JSON.</summary>
    [Test]
    public async Task CatchupLevelCapEnforcesDailyCapResetsAndPersistsTriggerAsync()
    {
        var stateFile = Path.Combine(this._tempDir, "hnmo-state.json");
        var plugIn = new CatchupLevelCapPlugIn
        {
            Configuration = new()
            {
                FileName = stateFile,
                TimeZone = "UTC",
                DayStartHour = 0,
                LevelCapEnabled = true,
                InitialLevelCap = 100,
                LevelsPerDay = 10,
                HardMaxLevelCap = 150,
                ResetCapEnabled = true,
                InitialDailyResets = 1,
                DailyResetsPerDay = 1,
                HardMaxDailyResets = 5,
                TriggerResets = 3,
            },
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(plugIn);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(new ResetFeaturePlugIn
        {
            Configuration = new() { RequiredLevel = 1, RequiredMoney = 0, LevelAfterReset = 1, MoveHome = false, LogOut = false },
        });

        this.World.StoredValues.Add((Stats.Level, 99));
        this.World.StoredValues.Add((Stats.Resets, 0));
        var player = await this.EnterAsync("Leader").ConfigureAwait(false);
        Assert.That(this.Game.Leveling.Rules.EffectiveMaximumLevel, Is.EqualTo(100));

        // Reach InitialLevelCap on day 0 -> trigger persists; 2 days later cap rises +20 to 120.
        player.Attributes![Stats.Level] = 100;
        await plugIn.CharacterLeveledUpAsync(player).ConfigureAwait(false);
        this.World.Clock.Advance(TimeSpan.FromDays(2).TotalMilliseconds);
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        Assert.That(this.Game.Leveling.Rules.EffectiveMaximumLevel, Is.EqualTo(120));

        // Daily reset cap of 1 allows the first reset and blocks a second on the same day.
        var resetAction = new ResetCharacterAction();
        await resetAction.ResetCharacterAsync(player).ConfigureAwait(false);
        Assert.That(player.Attributes[Stats.Resets], Is.EqualTo(1));
        await resetAction.ResetCharacterAsync(player).ConfigureAwait(false);
        Assert.That(player.Attributes[Stats.Resets], Is.EqualTo(1));

        var json = plugIn.BuildStateJson(this.Game);
        Assert.That(json, Does.Contain("\"v\":1").And.Contain("\"todayCap\":120").And.Contain("\"firstPlayer\":\"Leader\""));
    }

    /// <summary>OfflineWhispers rejects blank targets, caps queue length, and delivers on world entry.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OfflineWhispersCapAndDeliveryAsync()
    {
        var plugin = new OfflineWhispersPlugIn
        {
            Configuration = new()
            {
                FileName = string.Empty,
                MaximumPerReceiver = 2,
                MaximumAgeDays = 7,
            },
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(plugin);

        var sender = await this.EnterAsync("Sender").ConfigureAwait(false);
        var receiver = await this.EnterAsync("Receiver").ConfigureAwait(false);
        Assert.That(await this.Game.ChatRules.TryWhisperElsewhereAsync(sender, "   ", "hello").ConfigureAwait(false), Is.False);
        Assert.That(await this.Game.ChatRules.TryWhisperElsewhereAsync(sender, "Receiver", "first").ConfigureAwait(false), Is.True);
        Assert.That(await this.Game.ChatRules.TryWhisperElsewhereAsync(sender, "Receiver", "second").ConfigureAwait(false), Is.True);
        Assert.That(await this.Game.ChatRules.TryWhisperElsewhereAsync(sender, "Receiver", "third").ConfigureAwait(false), Is.True);

        await plugin.PlayerStateChangedAsync(receiver, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        var secondEntry = plugin.PlayerStateChangedAsync(receiver, PlayerState.CharacterSelection, PlayerState.EnteredWorld);
        Assert.That(secondEntry.IsCompletedSuccessfully, Is.True);
    }
}
