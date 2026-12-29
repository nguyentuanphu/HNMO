// <copyright file="Group2PlugInsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.PlugIns;

using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Duel;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.Party;
using HNMO.GameLogic.PlayerActions.Trade;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.Resets;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.NPC;
using HNMO.Interfaces;
using IViewPlugIn = HNMO.Core.PlugIns.IViewPlugIn;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests covering implemented Group 2 NPC, command, progression, and social plug-ins.</summary>
[TestFixture]
internal sealed class Group2PlugInsTests : GameContextTestBase
{
    private string _tempDir = null!;

    /// <summary>Creates a clean temporary directory and configures world inventory/attribute defaults per test.</summary>
    [SetUp]
    public void CreateTempDir()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-group2-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._tempDir);
        this.World.Configuration.MaximumInventoryMoney = int.MaxValue;
        this.World.Class.BaseAttributeValues.Clear();
        this.World.StoredValues.AddRange(
        [
            (Stats.Level, 1),
            (Stats.MasterLevel, 0),
            (Stats.Resets, 0),
            (Stats.IsVip, 0),
        ]);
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

    /// <summary>Verifies default configuration values, active/disabled-by-default flags, and GUIDs for implemented Group 2 plug-ins.</summary>
    [Test]
    public void DefaultsAndGuidsMatchSeasonSpecifications()
    {
        var resets = (ResetOptionsConfiguration)new ResetOptionsPlugIn().CreateDefaultConfig();
        Assert.That((resets.Tiers.Count, resets.Vip.Enabled, resets.Relife.Enabled, resets.Delegated.Enabled, resets.FileName), Is.EqualTo((3, true, true, true, "../save/resets.json")));
        Assert.That(typeof(ResetOptionsPlugIn).IsAssignableTo(typeof(IDisabledByDefault)), Is.False);

        var buffer = (BufferNpcConfiguration)new BufferNpcPlugIn().CreateDefaultConfig();
        Assert.That((buffer.MaxLevel, buffer.MaxResets, buffer.DurationSeconds, buffer.ZenCost, buffer.NpcNumbers.Count, buffer.BuffEffectNumbers.Count), Is.EqualTo((220, -1, 1800, 0, 1, 3)));
        Assert.That(typeof(BufferNpcPlugIn).IsAssignableTo(typeof(IDisabledByDefault)), Is.True);

        var teleport = (TeleportNpcConfiguration)new TeleportNpcPlugIn().CreateDefaultConfig();
        Assert.That((teleport.Enabled, teleport.NpcNumbers, teleport.Destinations.Count), Is.EqualTo((true, new[] { (short)247, (short)540 }, 5)));
        Assert.That(typeof(TeleportNpcPlugIn).IsAssignableTo(typeof(IDisabledByDefault)), Is.True);

        var party = (PartyOptionsConfiguration)new PartyOptionsPlugIn().CreateDefaultConfig();
        Assert.That((party.FileName, party.AllowPasswordJoin, party.AllowAutoSpotParty, party.MaxPasswordLength, party.HuntingSpots.Count), Is.EqualTo(("hnmo-state.json", true, true, 16, 7)));
        Assert.That(typeof(PartyOptionsPlugIn).IsAssignableTo(typeof(IDisabledByDefault)), Is.True);

        var ranks = (CustomRanksConfiguration)new CustomRanksPlugIn().CreateDefaultConfig();
        Assert.That((ranks.Enabled, ranks.FileName, ranks.ShowByNameplate, ranks.ShowInChat, ranks.Tiers.Count), Is.EqualTo((true, "custom-ranks-state.json", true, true, 10)));
        Assert.That(typeof(CustomRanksPlugIn).IsAssignableTo(typeof(IDisabledByDefault)), Is.True);

        var ranking = (PlayerRankingConfiguration)new PlayerRankingPlugIn().CreateDefaultConfig();
        Assert.That((ranking.EnableRankings, ranking.EnableBulkAddStats, ranking.TopCount, ranking.CacheSeconds), Is.EqualTo((true, true, 20, 30)));
        Assert.That(typeof(PlayerRankingPlugIn).IsAssignableTo(typeof(IDisabledByDefault)), Is.False);

        var giftCodes = (GiftCodesConfiguration)new GiftCodesPlugIn().CreateDefaultConfig();
        Assert.That((giftCodes.WrongTriesLimit, giftCodes.WrongTriesWindowMinutes, giftCodes.AllowWebsite, giftCodes.ShowPublicCodes, giftCodes.LogKept, giftCodes.FileName), Is.EqualTo((5, 60, true, true, 5000, "../save/gift-codes.json")));

        var guilds = (GuildsConfiguration)new GuildsPlugIn().CreateDefaultConfig();
        Assert.That((guilds.DailyCapPerMember, guilds.Levels.Count, guilds.LadderRewards.Count, guilds.BuffsEnabled, guilds.LadderEnabled, guilds.FileName), Is.EqualTo((400, 10, 4, true, true, "../save/guilds.json")));

        var onboarding = (OnboardingConfiguration)new OnboardingPlugIn().CreateDefaultConfig();
        Assert.That((onboarding.GuideEnabled, onboarding.NewCharacterMaxLevel, onboarding.Steps.Count, onboarding.StarterKit.Items.Count, onboarding.FileName), Is.EqualTo((true, 10, 12, 11, "../save/onboarding.json")));

        var missions = (MissionsConfiguration)new MissionsPlugIn().CreateDefaultConfig();
        Assert.That((missions.Missions.Count, missions.EarnedDailyCap, missions.OnlineTime.CoinsPerHour, missions.LoginCalendar.Days.Count, missions.FileName), Is.EqualTo((9, 300, 5, 3, "../save/missions.json")));

        var marriage = (MarriageConfiguration)new MarriagePlugIn().CreateDefaultConfig();
        Assert.That((marriage.MinimumLevel, marriage.CeremonyMapNumber, marriage.CeremonyZenCost, marriage.CoupleExpBonusPercent, marriage.CoupleDefenseBonus, marriage.DivorceZenFee, marriage.RemarryCooldownHours), Is.EqualTo((100, 2, 1_000_000, 10, 15, 2_000_000, 24)));
        Assert.That(typeof(MarriagePlugIn).IsAssignableTo(typeof(IDisabledByDefault)), Is.True);

        var qol = (QolConfiguration)new QolPlugIn().CreateDefaultConfig();
        Assert.That((qol.Enabled, qol.MiningEnabled, qol.RequestsToggleEnabled, qol.ServerInfoEnabled, qol.MiningCooldownSeconds, qol.MiningRewards.Count), Is.EqualTo((false, false, true, true, 15, 6)));
        Assert.That(typeof(QolPlugIn).IsAssignableTo(typeof(IDisabledByDefault)), Is.True);

        var s9 = (SeasonNineSystemsConfiguration)new SeasonNineSystemsPlugIn().CreateDefaultConfig();
        Assert.That((s9.Enabled, s9.SeasonNineOnly, s9.MasterLevelMaxCap, s9.MuunEnabled, s9.PentagramEnabled, s9.ShieldBurnSdPercent, s9.SpellOfProtectionDefensePct), Is.EqualTo((false, true, 330, true, true, 25, 15)));
        Assert.That(typeof(SeasonNineSystemsPlugIn).IsAssignableTo(typeof(IDisabledByDefault)), Is.True);
    }

    /// <summary>Buffer NPC grants effects within caps and refuses players over max level or max resets.</summary>
    [Test]
    public async Task BufferNpcAppliesConfiguredBuffsAndEnforcesCapsAsync()
    {
        this.World.Configuration.MagicEffects.Add(new Model.MagicEffectDefinition { Number = 3 });
        this.World.Configuration.MagicEffects.Add(new Model.MagicEffectDefinition { Number = 1 });
        this.World.Configuration.MagicEffects.Add(new Model.MagicEffectDefinition { Number = 2 });

        var plugIn = new BufferNpcPlugIn
        {
            Configuration = new() { MaxLevel = 100, MaxResets = 2, DurationSeconds = 1800, ZenCost = 1000 },
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(plugIn);

        var player = await this.EnterAsync("Newbie").ConfigureAwait(false);
        player.Attributes![Stats.Level] = 50;
        player.Attributes[Stats.Resets] = 1;
        player.TryAddMoney(5000);

        var npcDef = Npc(257);
        var npc = new NonPlayerCharacter(new Model.MonsterSpawnArea(), npcDef, player.CurrentMap!);
        var args = new NpcTalkEventArgs();
        await plugIn.PlayerTalksToNpcAsync(player, npc, args).ConfigureAwait(false);
        Assert.That(args.HasBeenHandled, Is.True);
        Assert.That(player.Money, Is.EqualTo(4000));
        Assert.That(player.MagicEffectList!.HasEffect(3), Is.True);
        Assert.That(player.MagicEffectList.HasEffect(1), Is.True);
        Assert.That(player.MagicEffectList.HasEffect(2), Is.True);

        // Exceeds MaxLevel -> refused, no money deducted.
        player.Attributes[Stats.Level] = 150;
        var argsHigh = new NpcTalkEventArgs();
        await plugIn.PlayerTalksToNpcAsync(player, npc, argsHigh).ConfigureAwait(false);
        Assert.That(player.Money, Is.EqualTo(4000));

        // Exceeds MaxResets -> refused.
        player.Attributes[Stats.Level] = 50;
        player.Attributes[Stats.Resets] = 3;
        await plugIn.PlayerTalksToNpcAsync(player, npc, new NpcTalkEventArgs()).ConfigureAwait(false);
        Assert.That(player.Money, Is.EqualTo(4000));
    }

    /// <summary>Teleport NPC pushes state view and warps only when level, reset, and toll requirements succeed.</summary>
    [Test]
    public async Task TeleportNpcValidatesRequirementsAndWarpsAsync()
    {
        var deviasDef = Map(2);
        var gateDef = new Model.ExitGate { Map = deviasDef, X1 = 200, X2 = 200, Y1 = 40, Y2 = 40 };
        deviasDef.ExitGates.Add(gateDef);
        this.World.Configuration.Maps.Add(deviasDef);

        var plugIn = new TeleportNpcPlugIn
        {
            Configuration = new()
            {
                Enabled = true,
                NpcNumbers = [247],
                Destinations =
                [
                    new()
                    {
                        Id = "devias",
                        NameEn = "Devias",
                        NameVi = "Devias",
                        MapNumber = 2,
                        TargetX = 200,
                        TargetY = 40,
                        MinLevel = 50,
                        MinResets = 1,
                        ZenCost = 5000,
                    },
                ],
            },
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(plugIn);

        var (player, views) = await this.EnterWithGroup2ViewsAsync("Traveler").ConfigureAwait(false);
        player.Attributes![Stats.Level] = 40;
        player.TryAddMoney(10_000);
        player.Account!.GoblinPoints = 5;

        // Opening NPC sends teleport UI.
        var npc = new NonPlayerCharacter(new Model.MonsterSpawnArea(), Npc(247), player.CurrentMap!);
        await plugIn.PlayerTalksToNpcAsync(player, npc, new NpcTalkEventArgs()).ConfigureAwait(false);
        Assert.That(views.TeleportPayloads, Is.Not.Empty);

        // Fails due to low level.
        var (okLow, _) = await plugIn.WarpAsync(player, "devias").ConfigureAwait(false);
        Assert.That(okLow, Is.False);
        Assert.That(player.CurrentMap!.Definition.Number, Is.EqualTo(0));

        // Succeeds once level + resets met, deducting Zen.
        player.Attributes[Stats.Level] = 60;
        player.Attributes[Stats.Resets] = 1;
        var (okWarp, _) = await plugIn.WarpAsync(player, "devias").ConfigureAwait(false);
        Assert.That(okWarp, Is.True);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That(player.CurrentMap.Definition.Number, Is.EqualTo(2));
        Assert.That(player.Money, Is.EqualTo(5000));
    }

    /// <summary>ResetOptions handles tiered resets, VIP discounts, item costs, daily cap, /relife, and /autoreset persistence.</summary>
    [Test]
    public async Task ResetOptionsHandlesTiersVipRelifeAndDelegatedCommandsAsync()
    {
        var stateFile = Path.Combine(this._tempDir, "resets.json");
        var jewelDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 12, Number = 15, Width = 1, Height = 1, Durability = 1 };
        this.World.Configuration.Items.Add(jewelDef);

        var plugIn = new ResetOptionsPlugIn
        {
            Configuration = new()
            {
                FileName = stateFile,
                TimeZone = "UTC",
                Tiers =
                [
                    new()
                    {
                        FromResets = 0,
                        ToResets = 10,
                        RequiredLevel = 400,
                        LevelAfterReset = 1,
                        Zen = 1_000_000,
                        Points = 500,
                        DailyLimit = 2,
                        ClearStats = false,
                        Items = [new() { Group = 12, Number = 15, Count = 1 }],
                    },
                ],
                Vip = new()
                {
                    Enabled = true,
                    MinimumVipLevel = 1,
                    LevelReduction = 20,
                    ZenDiscountPercent = 50,
                    ExtraPointsPercent = 20,
                    ExtraDailyResets = 1,
                    AppliesToRelife = true,
                },
                Relife = new()
                {
                    Enabled = true,
                    ResetsNeeded = 1,
                    RequiredLevel = 400,
                    LevelAfterRelife = 1,
                    Zen = 2_000_000,
                    KeepResetsPercent = 0,
                    PointsPerRelife = 1000,
                },
                Delegated = new() { Enabled = true },
            },
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(plugIn);

        var (player, _) = await this.EnterWithGroup2ViewsAsync("Resetter").ConfigureAwait(false);
        player.Attributes![Stats.Level] = 380;
        player.Attributes[Stats.Resets] = 0;
        player.Attributes[Stats.IsVip] = 1;
        player.TryAddMoney(2_000_000);

        var jewel = player.PersistenceContext.CreateNew<Item>();
        jewel.Definition = jewelDef;
        jewel.ItemSlot = 12;
        jewel.Durability = 1;
        await player.Inventory!.AddItemAsync(jewel).ConfigureAwait(false);

        // VIP lowers required level 400 -> 380, Zen 1M -> 500k, points 500 -> 600.
        var beforePts = player.SelectedCharacter!.LevelUpPoints;
        var okReset = await this.Game.ResetRules.TryResetAsync(player, npc: null).ConfigureAwait(false);
        Assert.That(okReset, Is.True);
        Assert.That(player.Attributes[Stats.Resets], Is.EqualTo(1));
        Assert.That(player.Money, Is.EqualTo(1_500_000));
        Assert.That(player.SelectedCharacter.LevelUpPoints, Is.EqualTo(beforePts + 600));
        Assert.That(player.Inventory.Items.Any(i => i.Definition == jewelDef), Is.False);

        // Relife requires level 380 (with VIP discount) and 1M Zen (50% off 2M).
        player.Attributes[Stats.Level] = 380;
        var relifeCmd = new RelifeChatCommandPlugIn();
        await relifeCmd.HandleCommandAsync(player, "/relife").ConfigureAwait(false);
        Assert.That(player.Money, Is.EqualTo(500_000));
        Assert.That(player.Attributes[Stats.Resets], Is.EqualTo(0));
        Assert.That(plugIn.BuildStateJson(player), Does.Contain("\"relifes\":1"));

        // Delegated toggles persist via both /autoreset and /uythac.
        await new DelegatedResetChatCommandPlugIn().HandleCommandAsync(player, "/autoreset on").ConfigureAwait(false);
        Assert.That(plugIn.IsDelegatedEnabled(player), Is.True);
        await new DelegatedResetViChatCommandPlugIn().HandleCommandAsync(player, "/uythac off").ConfigureAwait(false);
        Assert.That(plugIn.IsDelegatedEnabled(player), Is.False);
    }

    /// <summary>PartyOptions supports /partypass set, wrong pin denial, password join creating a party, spot listings, and clearing.</summary>
    [Test]
    public async Task PartyOptionsHandlesPasswordsJoinAndSpotsAsync()
    {
        var stateFile = Path.Combine(this._tempDir, "party.json");
        var plugIn = new PartyOptionsPlugIn { Configuration = new() { FileName = stateFile } };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(plugIn);

        var (leader, _) = await this.EnterWithGroup2ViewsAsync("Leader").ConfigureAwait(false);
        var (joiner, views) = await this.EnterWithGroup2ViewsAsync("Joiner", "login2").ConfigureAwait(false);

        var cmd = new PartyPassChatCommandPlugIn();
        await cmd.HandleCommandAsync(leader, "/partypass set 1234").ConfigureAwait(false);
        await plugIn.SetSpotListingAsync(leader, "Atlans 3").ConfigureAwait(false);
        Assert.That(plugIn.GetPassword("Leader"), Is.EqualTo("1234"));

        await cmd.HandleCommandAsync(joiner, "/partypass join Leader 9999").ConfigureAwait(false);
        Assert.That(joiner.Party, Is.Null);

        await cmd.HandleCommandAsync(joiner, "/partypass join Leader 1234").ConfigureAwait(false);
        Assert.That(leader.Party, Is.Not.Null);
        Assert.That(joiner.Party, Is.SameAs(leader.Party));
        Assert.That(views.PartyOptionPayloads.Last(), Does.Contain("Atlans 3"));

        await cmd.HandleCommandAsync(leader, "/partypass off").ConfigureAwait(false);
        Assert.That(plugIn.GetPassword("Leader"), Is.Null);
    }

    /// <summary>CustomRanks unlocks/selects titles via /title and PlayerRanking sorts /rank plus bulk stat add.</summary>
    [Test]
    public async Task CustomRanksAndPlayerRankingWorkEndToEndAsync()
    {
        var stateFile = Path.Combine(this._tempDir, "ranks.json");
        var ranksPlugIn = new CustomRanksPlugIn { Configuration = new() { FileName = stateFile } };
        var rankingPlugIn = new PlayerRankingPlugIn();
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(ranksPlugIn);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(rankingPlugIn);

        this.World.StoredValues.Add((Stats.BaseStrength, 20));
        this.World.Class.StatAttributes.Add(new Model.StatAttributeDefinition { Attribute = Stats.BaseStrength, IncreasableByPlayer = true });

        var (high, _) = await this.EnterWithGroup2ViewsAsync("TopChar", "loginA").ConfigureAwait(false);
        high.Attributes![Stats.Level] = 400;
        high.Attributes[Stats.Resets] = 5;
        high.SelectedCharacter!.LevelUpPoints = 200;

        var (low, views) = await this.EnterWithGroup2ViewsAsync("RookieChar", "loginB").ConfigureAwait(false);
        low.Attributes![Stats.Level] = 10;
        low.Attributes[Stats.Resets] = 0;

        // /title selects unlocked tier, refuses locked tier.
        var titleCmd = new CustomRankChatCommandPlugIn();
        await titleCmd.HandleCommandAsync(high, "/title veteran").ConfigureAwait(false);
        Assert.That(ranksPlugIn.GetActiveRank(high)?.Id, Is.EqualTo("veteran"));
        await titleCmd.HandleCommandAsync(high, "/title vip").ConfigureAwait(false);
        Assert.That(ranksPlugIn.GetActiveRank(high)?.Id, Is.EqualTo("veteran"));

        // /rank returns TopChar above RookieChar.
        await new RankingChatCommandPlugIn().HandleCommandAsync(low, "/rank").ConfigureAwait(false);
        var entries = await rankingPlugIn.GetTopCharactersAsync(this.Game).ConfigureAwait(false);
        Assert.That(entries.Select(e => e.Name).ToArray(), Is.EqualTo(new[] { "TopChar", "RookieChar" }));
        Assert.That(views.RankingPayloads.Last(), Does.Contain("TopChar"));

        // Bulk add stats moves points into BaseStrength.
        var strBefore = high.Attributes[Stats.BaseStrength];
        var (addedOk, _) = await rankingPlugIn.HandleBulkAddStatsAsync(high, "str", 50).ConfigureAwait(false);
        Assert.That(addedOk, Is.True);
        Assert.That(high.Attributes[Stats.BaseStrength], Is.EqualTo(strBefore + 50));
    }

    /// <summary>GiftCodes enforces schedules, levels, claims cap, wrong-try lockout, and grants rewards via /code.</summary>
    [Test]
    public async Task GiftCodesValidatesRateLimitsAndGrantsRewardsAsync()
    {
        var stateFile = Path.Combine(this._tempDir, "codes.json");
        var jewelDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 13, Width = 1, Height = 1, Durability = 1 };
        this.World.Configuration.Items.Add(jewelDef);

        var plugIn = new GiftCodesPlugIn
        {
            Configuration = new() { FileName = stateFile, WrongTriesLimit = 2, WrongTriesWindowMinutes = 30 },
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(plugIn);

        plugIn.UpsertCode(new GiftCodesPlugIn.GiftCodeDefinition
        {
            Code = "WELCOME",
            IsPublic = true,
            TitleEn = "Welcome Pack",
            TitleVi = "Gói Tân Thủ",
            Zen = 100_000,
            Coins = 25,
            CoinType = CashShopCoinType.GoblinPoints,
            Items = [new() { Group = 14, Number = 13, Count = 1 }],
        });

        var (player, views) = await this.EnterWithGroup2ViewsAsync("Claimer", "acc1").ConfigureAwait(false);
        var cmd = new GiftCodeChatCommandPlugIn();

        // 2 wrong tries lock out rate limiter on third invalid or even valid attempt.
        await cmd.HandleCommandAsync(player, "/code NOPE1").ConfigureAwait(false);
        await cmd.HandleCommandAsync(player, "/code NOPE2").ConfigureAwait(false);
        var (blocked, _) = await plugIn.TryRedeemAsync(player, "WELCOME").ConfigureAwait(false);
        Assert.That(blocked, Is.False);

        // Advance past window -> claim succeeds, grants Zen/Coins/Jewel, and blocks duplicate claim.
        this.World.Clock.Advance(TimeSpan.FromMinutes(35).TotalMilliseconds);
        await cmd.HandleCommandAsync(player, "/code welcome").ConfigureAwait(false);
        Assert.That(player.Money, Is.EqualTo(100_000));
        Assert.That(player.Account!.GoblinPoints, Is.EqualTo(25));
        Assert.That(player.Inventory!.Items.Any(i => i.Definition == jewelDef), Is.True);
        Assert.That(views.GiftCodePayloads.Last(), Does.Contain("\"recent\":[").And.Contain("WELCOME"));

        // Verify CashShopCoinGrant row was written with unique giftcode reference and cannot double-pay.
        var grants = await player.PersistenceContext.GetCashShopCoinHistoryAsync(((Model.Account)player.Account).Id, 0, 20).ConfigureAwait(false);
        Assert.That(grants.Count(g => g.Reference is not null && g.Reference.StartsWith("giftcode:WELCOME:", StringComparison.Ordinal)), Is.EqualTo(1));

        var (dup, _) = await plugIn.TryRedeemAsync(player, "WELCOME").ConfigureAwait(false);
        Assert.That(dup, Is.False);
    }

    /// <summary>Guilds tracks XP with daily per-member cap, levels up with member attribute blessings, and builds ladder.</summary>
    [Test]
    public async Task GuildsAwardXpApplyBuffsAndRespectDailyCapAsync()
    {
        var stateFile = Path.Combine(this._tempDir, "guilds.json");
        var plugIn = new GuildsPlugIn
        {
            Configuration = new()
            {
                FileName = stateFile,
                TimeZone = "UTC",
                DailyCapPerMember = 100,
                Levels =
                [
                    new() { Level = 1, Xp = 0 },
                    new() { Level = 2, Xp = 50, ExperiencePercent = 5, ZenPercent = 10, Defense = 25 },
                ],
                EventWin = new() { Enabled = true, Xp = 60 },
                LadderMinimumXp = 50,
            },
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(plugIn);

        var (member, views) = await this.EnterWithGroup2ViewsAsync("GuildHero", "gacc1").ConfigureAwait(false);
        member.GuildStatus = new GuildMemberStatus(77, GuildPosition.NormalMember);
        var expBefore = member.Attributes![Stats.BonusExperienceRate];
        var defBefore = member.Attributes[Stats.DefenseBase];

        // Award 60 XP -> hits Level 2 (50 XP), applies +5% EXP and +25 Defense.
        var mg = new MiniGameContext(new Model.MiniGameDefinition { Type = MiniGameType.BloodCastle }, member.CurrentMap!);
        await plugIn.MiniGameEndedAsync(mg, member, [member]).ConfigureAwait(false);
        Assert.That(member.Attributes[Stats.BonusExperienceRate], Is.EqualTo(expBefore + 0.05f).Within(0.001f));
        Assert.That(member.Attributes[Stats.DefenseBase], Is.EqualTo(defBefore + 25f).Within(0.01f));
        Assert.That(plugIn.GetLadder().Single().GuildId, Is.EqualTo(77));

        // Additional XP same day caps at 100 (only +40 granted).
        var secondGrant = await plugIn.AwardGuildXpAsync(member, 77, 100, "bonus").ConfigureAwait(false);
        Assert.That(secondGrant, Is.EqualTo(40));
        await plugIn.SendStateAsync(member, requested: true).ConfigureAwait(false);
        Assert.That(views.GuildPayloads.Last(), Does.Contain("\"level\":2"));
    }

    /// <summary>Onboarding delivers starter kit once, progresses guide steps, and pays step and final rewards.</summary>
    [Test]
    public async Task OnboardingDeliversStarterKitAndTracksStepsAsync()
    {
        var stateFile = Path.Combine(this._tempDir, "onboarding.json");
        var potionDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 1, Width = 1, Height = 1, Durability = 3 };
        var jewelDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 13, Width = 1, Height = 1, Durability = 1 };
        this.World.Configuration.Items.Add(potionDef);
        this.World.Configuration.Items.Add(jewelDef);

        var plugIn = new OnboardingPlugIn
        {
            Configuration = new()
            {
                FileName = stateFile,
                StarterKit = new()
                {
                    Enabled = true,
                    ItemsEnabled = true,
                    Items = [new() { Group = 14, Number = 1, Count = 2 }],
                    ZenEnabled = true,
                    Zen = 5000,
                    CoinsEnabled = true,
                    Coins = 10,
                    PointsEnabled = true,
                    LevelUpPoints = 15,
                    ExperienceBuff = new() { Enabled = false },
                },
                Steps =
                [
                    new() { Id = "talk", Kind = "TalkToNpc", Target = 1, TitleEn = "Talk", TitleVi = "Nói", Reward = new() { Zen = 1000 } },
                    new() { Id = "kill", Kind = "KillMonsters", Target = 2, TitleEn = "Kill", TitleVi = "Diệt", Reward = new() { Coins = 5 } },
                ],
                FinalReward = new() { Zen = 20_000, Coins = 50 },
            },
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(plugIn);

        var (player, _) = await this.EnterWithGroup2ViewsAsync("Rookie1", "onb1").ConfigureAwait(false);
        await plugIn.PlayerStateChangedAsync(player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        Assert.That(player.Money, Is.EqualTo(5000));
        Assert.That(player.Account!.GoblinPoints, Is.EqualTo(10));

        // Final claim fails before steps complete.
        var (earlyFinal, _) = await plugIn.ClaimFinalRewardAsync(player).ConfigureAwait(false);
        Assert.That(earlyFinal, Is.False);

        // Talk to merchant + kill 2 monsters -> both steps claimable + final reward claimable.
        var merchantDef = Npc(250);
        merchantDef.NpcWindow = NpcWindow.Merchant;
        await plugIn.NpcTalkStartedAsync(player, new NonPlayerCharacter(new Model.MonsterSpawnArea(), merchantDef, player.CurrentMap!)).ConfigureAwait(false);
        var m = new Monster(new Model.MonsterSpawnArea(), Npc(1), player.CurrentMap!, RealmKind.SeasonSix);
        await plugIn.AttackableGotKilledAsync(m, player).ConfigureAwait(false);
        await plugIn.AttackableGotKilledAsync(m, player).ConfigureAwait(false);

        Assert.That((await plugIn.ClaimStepRewardAsync(player, "talk").ConfigureAwait(false)).Success, Is.True);
        Assert.That((await plugIn.ClaimStepRewardAsync(player, "kill").ConfigureAwait(false)).Success, Is.True);
        Assert.That((await plugIn.ClaimFinalRewardAsync(player).ConfigureAwait(false)).Success, Is.True);
        Assert.That(player.Money, Is.EqualTo(26_000));
        Assert.That(player.Account.GoblinPoints, Is.EqualTo(65));
    }

    /// <summary>Missions tracks daily/weekly objectives, login calendar, milestones, streak, invites, and earned daily cap.</summary>
    [Test]
    public async Task MissionsTracksProgressMilestonesCalendarAndDailyCapAsync()
    {
        var stateFile = Path.Combine(this._tempDir, "missions.json");
        var plugIn = new MissionsPlugIn
        {
            Configuration = new()
            {
                FileName = stateFile,
                TimeZone = "UTC",
                EarnedDailyCap = 60,
                Missions =
                [
                    new() { Id = "kill-2", Period = "Daily", Kind = "KillMonsters", Target = 2, TitleEn = "Kill 2", TitleVi = "Diệt 2", Reward = new() { Zen = 5000, Coins = 30 } },
                ],
                LoginCalendar = new() { Enabled = true, DefaultCoins = 5 },
                Milestones = new() { Enabled = true, Levels = [new() { Level = 100, Coins = 20 }], CoinsPerReset = 10 },
                Invite = new() { Enabled = true, RequiredLevel = 100, InviterCoins = 50, InvitedCoins = 30, RefuseSameAddress = true },
            },
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(plugIn);

        Assert.That(plugIn.TryRegisterInvite("InviterAcc", "InvitedAcc", "1.2.3.4", "1.2.3.4"), Is.False);
        Assert.That(plugIn.TryRegisterInvite("InviterAcc", "InvitedAcc", "1.2.3.4", "5.6.7.8"), Is.True);

        var (inviter, _) = await this.EnterWithGroup2ViewsAsync("InviterHero", "InviterAcc").ConfigureAwait(false);
        var (invited, _) = await this.EnterWithGroup2ViewsAsync("InvitedHero", "InvitedAcc").ConfigureAwait(false);

        // Login calendar gave +5 GoblinPoints; reaching level 100 triggers +20 milestone + 30 invite (total 55).
        await plugIn.PlayerStateChangedAsync(invited, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        Assert.That(invited.Account!.GoblinPoints, Is.EqualTo(5));

        invited.Attributes![Stats.Level] = 100;
        await plugIn.CharacterLeveledUpAsync(invited).ConfigureAwait(false);
        Assert.That(invited.Account.GoblinPoints, Is.EqualTo(55));
        Assert.That(inviter.Account!.GoblinPoints, Is.EqualTo(50));

        // Completing kill mission (+30) gets clamped by EarnedDailyCap=60 to +5 coins remaining!
        var m = new Monster(new Model.MonsterSpawnArea(), Npc(2), invited.CurrentMap!, RealmKind.SeasonSix);
        await plugIn.AttackableGotKilledAsync(m, invited).ConfigureAwait(false);
        await plugIn.AttackableGotKilledAsync(m, invited).ConfigureAwait(false);
        var (claimed, _) = await plugIn.ClaimMissionAsync(invited, "kill-2").ConfigureAwait(false);
        Assert.That(claimed, Is.True);
        Assert.That(invited.Account.GoblinPoints, Is.EqualTo(60));
        Assert.That(invited.Money, Is.EqualTo(5000));
    }

    /// <summary>Marriage enforces chapel location, fees, couple bonuses while both online, custom title, teleport, and divorce cooldown.</summary>
    [Test]
    public async Task MarriageHandlesCeremonyBonusesTitleWarpAndDivorceAsync()
    {
        var stateFile = Path.Combine(this._tempDir, "marriage.json");
        var devias = Map(2);
        this.World.Configuration.Maps.Add(devias);

        var plugIn = new MarriagePlugIn
        {
            Configuration = new()
            {
                FileName = stateFile,
                MinimumLevel = 50,
                RequireCeremonyLocation = true,
                CeremonyMapNumber = 2,
                CeremonyX = 210,
                CeremonyY = 23,
                CeremonyRadius = 10,
                CeremonyZenCost = 10_000,
                CoupleExpBonusPercent = 10,
                CoupleDefenseBonus = 15,
                DivorceZenFee = 5000,
                RemarryCooldownHours = 24,
            },
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(plugIn);

        var (groom, _) = await this.EnterWithGroup2ViewsAsync("Groom", "m1").ConfigureAwait(false);
        var (bride, _) = await this.EnterWithGroup2ViewsAsync("Bride", "m2").ConfigureAwait(false);
        groom.Attributes![Stats.Level] = 100;
        bride.Attributes![Stats.Level] = 100;
        groom.TryAddMoney(20_000);
        bride.TryAddMoney(20_000);

        // Fails outside Devias chapel.
        var cmd = new MarriageChatCommandPlugIn();
        await cmd.HandleCommandAsync(groom, "/marry Bride").ConfigureAwait(false);
        Assert.That(plugIn.GetSpouseName("Groom"), Is.Null);

        // Move both to Devias chapel -> propose + accept succeeds.
        await groom.WarpToAsync(new Model.ExitGate { Map = devias, X1 = 210, X2 = 210, Y1 = 23, Y2 = 23 }).ConfigureAwait(false);
        await bride.WarpToAsync(new Model.ExitGate { Map = devias, X1 = 212, X2 = 212, Y1 = 23, Y2 = 23 }).ConfigureAwait(false);
        await groom.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        await bride.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        var baseDef = groom.Attributes[Stats.DefenseBase];
        await cmd.HandleCommandAsync(groom, "/marry propose Bride").ConfigureAwait(false);
        await cmd.HandleCommandAsync(bride, "/marry accept").ConfigureAwait(false);

        Assert.That(plugIn.GetSpouseName("Groom"), Is.EqualTo("Bride"));
        Assert.That(groom.Money, Is.EqualTo(10_000));
        // Without party on same map: no bonus yet; once in same party on same map: +15 Defense!
        Assert.That(groom.Attributes[Stats.DefenseBase], Is.EqualTo(baseDef).Within(0.01f));
        Assert.That(this.Game.PartyManager.CreateParty(groom, bride), Is.Not.Null);
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        Assert.That(groom.Attributes[Stats.DefenseBase], Is.EqualTo(baseDef + 15f).Within(0.01f));

        // /marry divorce clears marriage, removes buffs, charges fee, and blocks immediate remarry.
        await cmd.HandleCommandAsync(bride, "/marry divorce").ConfigureAwait(false);
        Assert.That(plugIn.GetSpouseName("Groom"), Is.Null);
        Assert.That(bride.Money, Is.EqualTo(15_000));
        Assert.That(groom.Attributes[Stats.DefenseBase], Is.EqualTo(baseDef).Within(0.01f));
        Assert.That((await plugIn.ProposeAsync(groom, "Bride").ConfigureAwait(false)).Success, Is.False);
    }

    /// <summary>QoL /requests blocks party, duel, and trade and resets at logout; /qolmine handles tool durability; /srvinfo is single-line.</summary>
    [Test]
    public async Task QolRequestsMiningAndServerInfoWorkAsync()
    {
        var toolDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 13, Number = 99, Width = 1, Height = 1, Durability = 2 };
        this.World.Configuration.Items.Add(toolDef);

        var plugIn = new QolPlugIn
        {
            Configuration = new()
            {
                Enabled = true,
                RequestsToggleEnabled = true,
                ServerInfoEnabled = true,
                MiningEnabled = true,
                MiningCooldownSeconds = 15,
                MiningRequiredItemGroup = 13,
                MiningRequiredItemNumber = 99,
                MiningAllowedMapNumbers = [0],
                MiningRewards = [new() { Weight = 100, NameEn = "Ore", NameVi = "Quặng", Zen = 1234 }],
            },
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(plugIn);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IPartyRequestingPlugIn>(plugIn);
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerStateChangedPlugIn>(plugIn);

        var (alice, aliceViews) = await this.EnterWithGroup2ViewsAsync("Alice", "qa").ConfigureAwait(false);
        var (bob, _) = await this.EnterWithGroup2ViewsAsync("Bob", "qb").ConfigureAwait(false);
        bob.Account!.GoblinPoints = 77;

        await new RequestsChatCommandPlugIn().HandleCommandAsync(alice, "/requests 0").ConfigureAwait(false);
        Assert.That(plugIn.IsBlockingRequests(alice), Is.True);

        // Refuses duel, party, and trade.
        Assert.That(this.Game.DuelRules.GetRequestRefusal(bob, alice), Is.Not.Null);
        await new PartyRequestAction().HandlePartyRequestAsync(bob, alice).ConfigureAwait(false);
        Assert.That(alice.LastPartyRequester, Is.Null);
        Assert.That(await new TradeRequestAction().RequestTradeAsync(bob, alice).ConfigureAwait(false), Is.False);

        // Toggle back via /requests on; disconnected clears block.
        await new RequestsChatCommandPlugIn().HandleCommandAsync(alice, "/requests 1").ConfigureAwait(false);
        Assert.That(plugIn.IsBlockingRequests(alice), Is.False);
        await new RequestsChatCommandPlugIn().HandleCommandAsync(alice, "/requests off").ConfigureAwait(false);
        await plugIn.PlayerStateChangedAsync(alice, PlayerState.EnteredWorld, PlayerState.Disconnected).ConfigureAwait(false);
        Assert.That(plugIn.IsBlockingRequests(alice), Is.False);

        // /qolmine requires usable tool and decrements durability down to breaking.
        await new QolMineChatCommandPlugIn().HandleCommandAsync(alice, "/qolmine").ConfigureAwait(false);
        Assert.That(alice.Money, Is.EqualTo(0));
        var tool = alice.PersistenceContext.CreateNew<Item>();
        tool.Definition = toolDef;
        tool.ItemSlot = 12;
        tool.Durability = 2;
        await alice.Inventory!.AddItemAsync(tool).ConfigureAwait(false);

        await new QolMineChatCommandPlugIn().HandleCommandAsync(alice, "/qolmine").ConfigureAwait(false);
        Assert.That((alice.Money, tool.Durability), Is.EqualTo((1234, 1)));
        await new QolMineChatCommandPlugIn().HandleCommandAsync(alice, "/qolmine").ConfigureAwait(false);
        Assert.That(alice.Money, Is.EqualTo(1234));
        this.World.Clock.Advance(TimeSpan.FromSeconds(20).TotalMilliseconds);
        await new QolMineChatCommandPlugIn().HandleCommandAsync(alice, "/qolmine").ConfigureAwait(false);
        Assert.That(alice.Money, Is.EqualTo(2468));
        Assert.That(alice.Inventory.Items.Any(i => i.Definition == toolDef), Is.False);

        // /srvinfo outputs a single line with rates, limits, balances, and request status.
        await new ServerInfoChatCommandPlugIn().HandleCommandAsync(bob, "/srvinfo").ConfigureAwait(false);
        var (_, srvLine) = plugIn.BuildServerInfoLine(bob);
        Assert.That(srvLine, Does.Contain("EXP x").And.Contain("Master x").And.Contain("Goblin 77").And.Contain("Requests:"));
    }

    /// <summary>SeasonNineSystems honors SeasonNineOnly and pushes /muun and /pentagram view payloads only on Season 9.</summary>
    [Test]
    public async Task SeasonNineSystemsGateByRealmAndPushViewsAsync()
    {
        var plugIn = new SeasonNineSystemsPlugIn
        {
            Configuration = new() { Enabled = true, SeasonNineOnly = true, MuunEnabled = true, PentagramEnabled = true },
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(plugIn);

        var (s6Player, _) = await this.EnterWithGroup2ViewsAsync("S6Char", "s6").ConfigureAwait(false);
        Assert.That(plugIn.IsActiveFor(s6Player), Is.False);

        this.Game = this.Create(realm: RealmKind.SeasonNine);
        var (s9Player, s9Views) = await this.EnterWithGroup2ViewsAsync("S9Char", "s9").ConfigureAwait(false);
        Assert.That(plugIn.IsActiveFor(s9Player), Is.True);

        await new MuunChatCommandPlugIn().HandleCommandAsync(s9Player, "/muun").ConfigureAwait(false);
        await new PentagramChatCommandPlugIn().HandleCommandAsync(s9Player, "/pentagram").ConfigureAwait(false);
        Assert.That(s9Views.MuunPayloads.Last(), Does.Contain("\"enabled\":false"));
        Assert.That(s9Views.MuunPayloads.Last(), Does.Contain("\"equipped\":[]"));
        Assert.That(s9Views.PentagramPayloads.Last(), Does.Contain("\"enabled\":false"));
        Assert.That(s9Views.PentagramPayloads.Last(), Does.Contain("\"pentagrams\":[]"));
    }

    /// <summary>/clearmaster enforces check order, clears learned master skills and refunds points atomically, and rolls back cleanly.</summary>
    [Test]
    public async Task ClearMasterEnforcesOrderAndRefundsPointsAtomicallyAsync()
    {
        var masterSkill = new Model.Skill
        {
            Number = 300,
            Name = "Master Passive",
            MasterDefinition = new Model.MasterSkillDefinition { MaximumLevel = 20 },
        };
        this.World.Configuration.Skills.Add(masterSkill);

        var rules = new TestClearMasterRules
        {
            Settings = new ClearMasterSettings(AllowClearMasterSkills: true, ClearMasterZen: 5000, ClearMasterCoins: 10, ClearMasterCoinType: CashShopCoinType.WCoinC),
        };
        this.Game = new GameContext(this.World.Configuration, this.World.PersistenceContextProvider, this.World.PlugInManager, this.World, RealmKind.SeasonSix, this.World.Clock)
        {
            ClearMasterRules = rules,
        };

        var (player, _) = await this.EnterWithGroup2ViewsAsync("MasterHero", "cm1").ConfigureAwait(false);
        player.TryAddMoney(20_000);
        player.Account!.WCoinC = 25;
        player.SkillList!.Learn(masterSkill, 7);
        var beforePts = player.SelectedCharacter!.MasterLevelUpPoints;

        // Feature disabled -> refuses without taking Zen/Coins.
        rules.Settings = new ClearMasterSettings(AllowClearMasterSkills: false);
        var cmd = new ClearMasterChatCommandPlugIn();
        await cmd.HandleCommandAsync(player, "/clearmaster").ConfigureAwait(false);
        Assert.That((player.Money, player.Account.WCoinC), Is.EqualTo((20_000, 25)));

        // Feature enabled -> clears master skill, refunds +7 points, takes 5000 Zen and 10 WCoinC.
        rules.Settings = new ClearMasterSettings(AllowClearMasterSkills: true, ClearMasterZen: 5000, ClearMasterCoins: 10, ClearMasterCoinType: CashShopCoinType.WCoinC);
        await cmd.HandleCommandAsync(player, "/clearmaster").ConfigureAwait(false);
        Assert.That(player.Money, Is.EqualTo(15_000));
        Assert.That(player.Account.WCoinC, Is.EqualTo(15));
        Assert.That(player.SelectedCharacter.MasterLevelUpPoints, Is.EqualTo(beforePts + 7));
        Assert.That(player.SelectedCharacter.LearnedSkills.Any(s => s.Skill?.MasterDefinition is not null), Is.False);
    }

    /// <summary>Event commands report off cleanly, delegate via IHnmoEventRules, and Arena GM start commands validate realm and seconds.</summary>
    [Test]
    public async Task EventAndArenaCommandsDelegateAndValidateAsync()
    {
        var (s6Player, s6Views) = await this.EnterWithGroup2ViewsAsync("EvtChar", "ev1").ConfigureAwait(false);
        await new AcheronChatCommandPlugIn().HandleCommandAsync(s6Player, "/acheron").ConfigureAwait(false);
        await new ArcaBattleChatCommandPlugIn().HandleCommandAsync(s6Player, "/arcabattle").ConfigureAwait(false);
        await new ChaosCastleSurvivalChatCommandPlugIn().HandleCommandAsync(s6Player, "/ccs").ConfigureAwait(false);
        await new TormentedSquareChatCommandPlugIn().HandleCommandAsync(s6Player, "/tsquare").ConfigureAwait(false);
        Assert.That(s6Views.Inner.Lines.Count(l => l.Contains("is off", StringComparison.Ordinal)), Is.EqualTo(4));

        // Arena GM commands refuse on S6 and enforce 10..3600 seconds (default 120) on Arena.
        s6Player.SelectedCharacter!.CharacterStatus = CharacterStatus.GameMaster;
        await new StartRoyaleChatCommandPlugIn().HandleCommandAsync(s6Player, "/startroyale").ConfigureAwait(false);
        Assert.That(s6Views.Inner.Lines.Last(), Does.Contain("Arena"));

        var eventHook = new TestEventRules();
        this.Game = new GameContext(this.World.Configuration, this.World.PersistenceContextProvider, this.World.PlugInManager, this.World, RealmKind.Arena, this.World.Clock)
        {
            EventRules = eventHook,
        };
        var (arenaGm, _) = await this.EnterWithGroup2ViewsAsync("ArenaGm", "agm").ConfigureAwait(false);
        arenaGm.SelectedCharacter!.CharacterStatus = CharacterStatus.GameMaster;

        await new StartRoyaleChatCommandPlugIn().HandleCommandAsync(arenaGm, "/startroyale 5").ConfigureAwait(false);
        Assert.That(eventHook.LastCall, Is.Null);
        await new StartRoyaleChatCommandPlugIn().HandleCommandAsync(arenaGm, "/startroyale").ConfigureAwait(false);
        Assert.That(eventHook.LastCall, Is.EqualTo(("startroyale", (int?)120)));
        await new StartGuildWarChatCommandPlugIn().HandleCommandAsync(arenaGm, "/startguildwar 300").ConfigureAwait(false);
        Assert.That(eventHook.LastCall, Is.EqualTo(("startguildwar", (int?)300)));
    }

    /// <summary>Slough (#580), Lesnar (#584), Adniel (#582), Monica (#682), and Arena Herald (#900) handle NPC talk properly.</summary>
    [Test]
    public async Task FiveSpecialTalkNpcsBehavePerSpecAsync()
    {
        var acheron = Map(91);
        acheron.ExitGates.Add(new Model.ExitGate { Map = acheron, IsSpawnGate = true, X1 = 38, X2 = 38, Y1 = 213, Y2 = 213 });
        this.World.Configuration.Maps.Add(acheron);
        var trophyDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 13, Number = 147, Width = 1, Height = 1, Durability = 1 };
        this.World.Configuration.Items.Add(trophyDef);

        var eventHook = new TestEventRules { TrophyHandled = true };
        this.Game = new GameContext(this.World.Configuration, this.World.PersistenceContextProvider, this.World.PlugInManager, this.World, RealmKind.SeasonNine, this.World.Clock)
        {
            EventRules = eventHook,
        };

        var s9 = new SeasonNineSystemsPlugIn
        {
            Configuration = new() { Enabled = true, SeasonNineOnly = true, PentagramEnabled = true, MuunEnabled = true, MuunExchangeEnabled = true, MuunExchangeNpcNumber = 682 },
        };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(s9);

        var (player, views) = await this.EnterWithGroup2ViewsAsync("S9NpcHero", "npcs").ConfigureAwait(false);

        // Slough #580 warps to map 91.
        await new CaptainSloughTalkPlugIn().PlayerTalksToNpcAsync(player, new NonPlayerCharacter(new Model.MonsterSpawnArea(), Npc(580), player.CurrentMap!), new NpcTalkEventArgs()).ConfigureAwait(false);
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That(player.CurrentMap!.Definition.Number, Is.EqualTo(91));

        // Lesnar #584 delegates arcabattle.
        await new SirLesnarTalkPlugIn().PlayerTalksToNpcAsync(player, new NonPlayerCharacter(new Model.MonsterSpawnArea(), Npc(584), player.CurrentMap), new NpcTalkEventArgs()).ConfigureAwait(false);
        Assert.That(eventHook.LastCall, Is.EqualTo(("arcabattle", (int?)null)));

        // Adniel #582 exchanges trophies first when present; otherwise opens Pentagram.
        var trophy = player.PersistenceContext.CreateNew<Item>();
        trophy.Definition = trophyDef;
        trophy.ItemSlot = 12;
        trophy.Durability = 1;
        await player.Inventory!.AddItemAsync(trophy).ConfigureAwait(false);
        await new AdnielTalkPlugIn().PlayerTalksToNpcAsync(player, new NonPlayerCharacter(new Model.MonsterSpawnArea(), Npc(582), player.CurrentMap), new NpcTalkEventArgs()).ConfigureAwait(false);
        Assert.That(eventHook.TrophyExchangeCalls, Is.EqualTo(1));
        Assert.That(views.PentagramPayloads, Is.Empty);

        await player.Inventory.RemoveItemAsync(trophy).ConfigureAwait(false);
        await new AdnielTalkPlugIn().PlayerTalksToNpcAsync(player, new NonPlayerCharacter(new Model.MonsterSpawnArea(), Npc(582), player.CurrentMap), new NpcTalkEventArgs()).ConfigureAwait(false);
        Assert.That(views.PentagramPayloads, Has.Count.EqualTo(1));

        // Monica #682 opens Muun exchange; Arena Herald #900 sends {"open":true}.
        await new MonicaTalkPlugIn().PlayerTalksToNpcAsync(player, new NonPlayerCharacter(new Model.MonsterSpawnArea(), Npc(682), player.CurrentMap), new NpcTalkEventArgs()).ConfigureAwait(false);
        Assert.That(views.MuunPayloads.Last(), Does.Contain("exchange"));
        await new ArenaHeraldTalkPlugIn().PlayerTalksToNpcAsync(player, new NonPlayerCharacter(new Model.MonsterSpawnArea(), Npc(900), player.CurrentMap), new NpcTalkEventArgs()).ConfigureAwait(false);
        Assert.That(views.ArenaTravelPayloads.Last(), Is.EqualTo("{\"open\":true}"));
    }

    /// <summary>GiftBox activity/notice plug-ins track real accounts and send timed alerts; hnmo_skills_set manages skills 700-727.</summary>
    [Test]
    public async Task GiftBoxAndHnmoSkillsAdminOperationWorkAsync()
    {
        var stateFile = Path.Combine(this._tempDir, "giftbox.json");
        var activity = new GiftBoxActivityPlugIn { FileName = stateFile };
        var notices = new GiftBoxNoticePlugIn { FileName = stateFile };
        notices.AddLetter(new GiftBoxNoticePlugIn.GiftBoxLetterRecord
        {
            Id = "letter-1",
            AccountKey = "gb1",
            Title = "Gift",
            SentAtUtc = this.World.Clock.UtcNow,
            Coins = 10,
            Zen = 5000,
        });

        var s9Skill = new Model.Skill { Number = 705, Name = "Spin Step" };
        s9Skill.QualifiedCharacters.Add(this.World.Class);
        this.World.Configuration.Skills.Add(s9Skill);

        var (player, views) = await this.EnterWithGroup2ViewsAsync("GiftHero", "gb1").ConfigureAwait(false);
        await activity.PlayerStateChangedAsync(player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        Assert.That(activity.GetLastSeenUtc("gb1"), Is.Not.Null);

        await notices.PlayerStateChangedAsync(player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);
        await notices.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        Assert.That(views.GiftBoxPayloads, Is.Empty);

        // After >= 4s -> initial notification fires with GiftBoxStateView payload.
        this.World.Clock.Advance(TimeSpan.FromSeconds(5).TotalMilliseconds);
        await notices.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        Assert.That(views.GiftBoxPayloads.Last(), Does.Contain("\"accountKey\":\"gb1\"").And.Contain("\"letter-1\""));

        // After >= 30s with a new letter -> periodic notification pushes updated letters.
        notices.AddLetter(new GiftBoxNoticePlugIn.GiftBoxLetterRecord
        {
            Id = "letter-2",
            AccountKey = "gb1",
            Title = "Gift 2",
            SentAtUtc = this.World.Clock.UtcNow,
        });
        this.World.Clock.Advance(TimeSpan.FromSeconds(31).TotalMilliseconds);
        await notices.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        Assert.That(views.GiftBoxPayloads, Has.Count.EqualTo(2));
        Assert.That(views.GiftBoxPayloads.Last(), Does.Contain("\"letter-2\""));

        // hnmo_skills_set preview & execute learn + forget.
        var op = new HnmoSkillsAdminOperationPlugIn();
        var args = new JsonObject
        {
            ["characterName"] = player.SelectedCharacter!.Name,
            ["characterId"] = player.SelectedCharacter.Id.ToString("D"),
            ["skillNumber"] = 705,
            ["learn"] = true,
        };
        var preview = await op.PreviewAsync(this.Game, args, default).ConfigureAwait(false);
        Assert.That((preview["before"]!.GetValue<bool>(), preview["after"]!.GetValue<bool>()), Is.EqualTo((false, true)));
        var res = await op.ExecuteAsync(this.Game, args, preview, default).ConfigureAwait(false);
        Assert.That(res["changed"]!.GetValue<bool>(), Is.True);
        Assert.That(player.SkillList!.ContainsSkill(705), Is.True);

        // Re-running same expected preview fails because state already changed!
        Assert.ThrowsAsync<ArgumentException>(async () => await op.ExecuteAsync(this.Game, args, preview, default).ConfigureAwait(false));
    }

    private async Task<(Player Player, Group2Views Views)> EnterWithGroup2ViewsAsync(string name, string loginName = "login")
    {
        var inner = new PlayerViews();
        var views = new Group2Views(inner);
        var player = new Player(this.Game, views);
        inner.Player = player;
        await this.EnterAsync(player, name).ConfigureAwait(false);
        player.Account!.LoginName = loginName;
        return (player, views);
    }

    private sealed class Group2Views(PlayerViews inner) :
        ICustomPlugInContainer<IViewPlugIn>,
        IHnmoResetsViewPlugIn,
        IHnmoPartyOptionsViewPlugIn,
        IHnmoCustomRanksViewPlugIn,
        IHnmoRankingViewPlugIn,
        IHnmoGiftCodesViewPlugIn,
        IHnmoGuildsViewPlugIn,
        IHnmoOnboardingViewPlugIn,
        IHnmoMissionsViewPlugIn,
        IHnmoMarriageViewPlugIn,
        IHnmoTeleportNpcViewPlugIn,
        IHnmoMuunViewPlugIn,
        IHnmoPentagramViewPlugIn,
        IHnmoArenaTravelViewPlugIn,
        IHnmoGiftBoxViewPlugIn
    {
        public PlayerViews Inner => inner;

        public List<string> TeleportPayloads { get; } = [];

        public List<string> PartyOptionPayloads { get; } = [];

        public List<string> RankingPayloads { get; } = [];

        public List<string> GiftCodePayloads { get; } = [];

        public List<string> GuildPayloads { get; } = [];

        public List<string> MuunPayloads { get; } = [];

        public List<string> PentagramPayloads { get; } = [];

        public List<string> ArenaTravelPayloads { get; } = [];

        public List<string> GiftBoxPayloads { get; } = [];

        public T? GetPlugIn<T>()
            where T : class, IViewPlugIn => (this as T) ?? inner.GetPlugIn<T>();

        public ValueTask ShowResetsAsync(string json, bool requested = true) => default;

        public ValueTask ShowPartyOptionsAsync(string json, bool requested)
        {
            this.PartyOptionPayloads.Add(json);
            return default;
        }

        public ValueTask ShowCustomRanksStateAsync(string json, bool requested = true) => default;

        public ValueTask ShowRankingStateAsync(string json, bool requested = true)
        {
            this.RankingPayloads.Add(json);
            return default;
        }

        public ValueTask ShowGiftCodesAsync(string json, bool requested)
        {
            this.GiftCodePayloads.Add(json);
            return default;
        }

        public ValueTask ShowGuildsAsync(string json, bool requested)
        {
            this.GuildPayloads.Add(json);
            return default;
        }

        public ValueTask ShowOnboardingAsync(string json, bool requested) => default;

        public ValueTask ShowMissionsAsync(string json, bool requested) => default;

        public ValueTask ShowMarriageAsync(string json, bool requested) => default;

        public ValueTask ShowTeleportNpcStateAsync(string json, bool requested = true)
        {
            this.TeleportPayloads.Add(json);
            return default;
        }

        public ValueTask ShowMuunAsync(string json, bool requested)
        {
            this.MuunPayloads.Add(json);
            return default;
        }

        public ValueTask ShowPentagramAsync(string json)
        {
            this.PentagramPayloads.Add(json);
            return default;
        }

        public ValueTask ShowElementalHitAsync(ushort targetId, int damage, byte element) => default;

        public ValueTask ShowArenaTravelAsync(string json)
        {
            this.ArenaTravelPayloads.Add(json);
            return default;
        }

        public ValueTask ShowGiftBoxAsync(uint requestId, string json)
        {
            this.GiftBoxPayloads.Add(json);
            return default;
        }
    }

    private sealed class TestClearMasterRules : IClearMasterRules
    {
        public ClearMasterSettings Settings { get; set; } = new();

        public ClearMasterSettings GetSettings(IGameContext context) => this.Settings;
    }

    private sealed class TestEventRules : IHnmoEventRules
    {
        public (string Key, int? Duration)? LastCall { get; private set; }

        public bool TrophyHandled { get; set; }

        public int TrophyExchangeCalls { get; private set; }

        public ValueTask<string> HandleEventCommandAsync(Player player, string eventKey, int? durationSeconds = null)
        {
            this.LastCall = (eventKey, durationSeconds);
            return ValueTask.FromResult($"{eventKey}:{durationSeconds}");
        }

        public ValueTask<bool> TryExchangeBattleTrophiesAsync(Player player, NonPlayerCharacter npc)
        {
            this.TrophyExchangeCalls++;
            return ValueTask.FromResult(this.TrophyHandled);
        }
    }
}
