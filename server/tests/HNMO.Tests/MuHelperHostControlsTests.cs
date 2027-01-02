// <copyright file="MuHelperHostControlsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Text.Json;
using HNMO.AttributeSystem;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.PlayerActions.MuHelper;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.SeasonNineSystems;
using HNMO.GameLogic.PlugIns.UltimateAutoPlay;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.MuHelper;
using HNMO.GameServer.RemoteView.MuHelper;
using HNMO.Interfaces;
using HNMO.PlugIns;
using Moq;

/// <summary>
/// Regression and server-enforcement tests for host-managed MU Helper &amp; Auto Play controls (<c>i505</c>)
/// and agreed new-character pickup defaults (<c>i504</c>/<c>i505</c>).
/// </summary>
[TestFixture]
public class MuHelperHostControlsTests
{
    /// <summary>Verifies default configuration matches the agreed new-character pickup baseline and Free classic tiers.</summary>
    [Test]
    public void DefaultConfiguration_HasAgreedPickupDefaultsAndFreeClassicTiers()
    {
        var cfg = new MuHelperConfiguration();

        Assert.Multiple(() =>
        {
            Assert.That(cfg.DefaultObtainRange, Is.EqualTo(8));
            Assert.That(cfg.DefaultPickAllItems, Is.True);
            Assert.That(cfg.DefaultPickSelectItems, Is.False);
            Assert.That(cfg.DefaultHuntingRange, Is.EqualTo(6));
            Assert.That(cfg.DefaultUseHealPotion, Is.False);
            Assert.That(cfg.DefaultExtraItemNames, Is.Empty);

            Assert.That(cfg.HuntingRangeMode, Is.EqualTo(UltimateFeatureMode.Free));
            Assert.That(cfg.ObtainRangeMode, Is.EqualTo(UltimateFeatureMode.Free));
            Assert.That(cfg.PickAllItemsMode, Is.EqualTo(UltimateFeatureMode.Free));
            Assert.That(cfg.AutoRepairMode, Is.EqualTo(UltimateFeatureMode.Free));
            Assert.That(cfg.ComboMode, Is.EqualTo(UltimateFeatureMode.Free));
            Assert.That(cfg.AutoAcceptFriendMode, Is.EqualTo(UltimateFeatureMode.Free));
            Assert.That(cfg.AutoAcceptGuildMode, Is.EqualTo(UltimateFeatureMode.Free));
        });

        var uap = new UltimateAutoPlayConfiguration();
        Assert.Multiple(() =>
        {
            Assert.That(uap.StopTimer, Is.EqualTo(UltimateFeatureMode.Free));
            Assert.That(uap.Alerts, Is.EqualTo(UltimateFeatureMode.Free));
            Assert.That(uap.HudBar, Is.EqualTo(UltimateFeatureMode.Free));
            Assert.That(uap.AutoPickSkills, Is.EqualTo(UltimateFeatureMode.Free));
            Assert.That(uap.DefaultPreset, Is.EqualTo("custom"));
            Assert.That(uap.DefaultTargetPriority, Is.EqualTo("nearest"));
            Assert.That(uap.DefaultStopAfterMinutes, Is.EqualTo(0));
        });
    }

    /// <summary>Verifies new characters (<c>MuHelperConfiguration == null</c>) get host defaults while existing saved configs are preserved.</summary>
    [Test]
    public async ValueTask NewCharacterGetsHostDefaults_WhileSavedCharacterIsPreservedAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var plugin = gameContext.FeaturePlugIns.GetPlugIn<MuHelperFeaturePlugIn>()!;
        plugin.Configuration = new MuHelperConfiguration
        {
            DefaultObtainRange = 7,
            DefaultPickAllItems = true,
            DefaultUseHealPotion = true,
            DefaultPotionThresholdPercent = 60,
        };

        // 1. Character with MuHelperConfiguration == null gets host defaults pushed on initialization.
        var newPlayer = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        newPlayer.SelectedCharacter!.MuHelperConfiguration = null;
        newPlayer.MuHelperSettings = null;
        var initPlugIn = new MuHelperSettingsInitializationPlugIn();
        await initPlugIn.PlayerStateChangedAsync(newPlayer, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(newPlayer.SelectedCharacter.MuHelperConfiguration, Is.Null, "DB stays null until the player explicitly saves.");
            Assert.That(newPlayer.MuHelperSettings?.HuntingRange, Is.EqualTo(6));
            Assert.That(newPlayer.MuHelperSettings?.ObtainRange, Is.EqualTo(7));
            Assert.That(newPlayer.MuHelperSettings?.PickAllItems, Is.True);
            Assert.That(newPlayer.MuHelperSettings?.UseHealPotion, Is.True);
            Assert.That(newPlayer.MuHelperSettings?.PotionThresholdPercent, Is.EqualTo(60));
        });

        // 2. Character with explicit saved config (even with range 0 and PickAll = false) is preserved untouched.
        var customSaved = new byte[MuHelperBlobCodec.BlobLength];
        customSaved[2] = 0x13; // HuntingRange=3, ObtainRange=1
        var existingPlayer = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        existingPlayer.SelectedCharacter!.MuHelperConfiguration = customSaved;
        existingPlayer.MuHelperSettings = null;
        await initPlugIn.PlayerStateChangedAsync(existingPlayer, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(existingPlayer.MuHelperSettings?.HuntingRange, Is.EqualTo(3));
            Assert.That(existingPlayer.MuHelperSettings?.ObtainRange, Is.EqualTo(1));
            Assert.That(existingPlayer.MuHelperSettings?.PickAllItems, Is.False);
        });

        // 3. Character with explicit saved huntingRange = 0 stays 0.
        var zeroSaved = new byte[MuHelperBlobCodec.BlobLength];
        zeroSaved[2] = 0x80; // HuntingRange=0, ObtainRange=8
        var zeroPlayer = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        zeroPlayer.SelectedCharacter!.MuHelperConfiguration = zeroSaved;
        zeroPlayer.MuHelperSettings = null;
        await initPlugIn.PlayerStateChangedAsync(zeroPlayer, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(zeroPlayer.MuHelperSettings?.HuntingRange, Is.EqualTo(0));
            Assert.That(zeroPlayer.MuHelperSettings?.ObtainRange, Is.EqualTo(8));
        });
    }

    /// <summary>Verifies <see cref="UpdateMuHelperConfigurationAction"/> clamps Off / Bronze VIP / Silver VIP features server-side.</summary>
    [Test]
    public async ValueTask SaveDataAsync_EnforcesOffBronzeAndSilverVipTiersServerSideAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var plugin = gameContext.FeaturePlugIns.GetPlugIn<MuHelperFeaturePlugIn>()!;
        plugin.Configuration = new MuHelperConfiguration
        {
            Enabled = true,
            AutoRepairMode = UltimateFeatureMode.Off,
            PickAllItemsMode = UltimateFeatureMode.VipOnly,
            ComboMode = UltimateFeatureMode.HigherVip,
            AutoAcceptGuildMode = UltimateFeatureMode.VipOnly,
            HuntingRangeMode = UltimateFeatureMode.Free,
        };

        var action = new UpdateMuHelperConfigurationAction();
        var forged = BuildFullyEnabledBlob();

        // Free player (VIP 0): Repair (Off), PickAll (VIP1), Combo (VIP2), AutoAcceptGuild (VIP1) are all stripped.
        var freePlayer = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        await action.SaveDataAsync(freePlayer, forged.ToArray()).ConfigureAwait(false);
        var freeSaved = MuHelperSettingsSerializer.TryDeserialize(freePlayer.SelectedCharacter!.MuHelperConfiguration)!;
        Assert.Multiple(() =>
        {
            Assert.That(freeSaved.HuntingRange, Is.EqualTo(5));
            Assert.That(freeSaved.RepairItem, Is.False);
            Assert.That(freeSaved.PickAllItems, Is.False);
            Assert.That(freeSaved.UseCombo, Is.False);
            Assert.That(freeSaved.AutoAcceptGuild, Is.False);
        });

        // Bronze VIP (VIP 1): PickAll & AutoAcceptGuild allowed, Combo still stripped, Repair (Off) still stripped.
        var vip1Player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        vip1Player.Attributes!.AddElement(new SimpleElement(1, AggregateType.AddRaw), Stats.IsVip);
        await action.SaveDataAsync(vip1Player, forged.ToArray()).ConfigureAwait(false);
        var vip1Saved = MuHelperSettingsSerializer.TryDeserialize(vip1Player.SelectedCharacter!.MuHelperConfiguration)!;
        Assert.Multiple(() =>
        {
            Assert.That(vip1Saved.RepairItem, Is.False);
            Assert.That(vip1Saved.PickAllItems, Is.True);
            Assert.That(vip1Saved.AutoAcceptGuild, Is.True);
            Assert.That(vip1Saved.UseCombo, Is.False);
        });

        // Silver VIP (VIP 2): Combo allowed, Repair (Off) remains stripped.
        var vip2Player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        vip2Player.Attributes!.AddElement(new SimpleElement(2, AggregateType.AddRaw), Stats.IsVip);
        await action.SaveDataAsync(vip2Player, forged.ToArray()).ConfigureAwait(false);
        var vip2Saved = MuHelperSettingsSerializer.TryDeserialize(vip2Player.SelectedCharacter!.MuHelperConfiguration)!;
        Assert.Multiple(() =>
        {
            Assert.That(vip2Saved.RepairItem, Is.False);
            Assert.That(vip2Saved.PickAllItems, Is.True);
            Assert.That(vip2Saved.AutoAcceptGuild, Is.True);
            Assert.That(vip2Saved.UseCombo, Is.True);
        });
    }

    /// <summary>Verifies <see cref="PartyRequestHandler"/> enforces <c>AutoAcceptGuildMode</c> server-side even when raw settings have it set.</summary>
    [Test]
    public async ValueTask PartyRequestHandler_EnforcesAutoAcceptGuildTierServerSideAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var plugin = gameContext.FeaturePlugIns.GetPlugIn<MuHelperFeaturePlugIn>()!;
        plugin.Configuration = new MuHelperConfiguration
        {
            AutoAcceptGuildMode = UltimateFeatureMode.VipOnly,
        };

        var requester = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var receiver = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        const uint guildId = 42u;
        requester.GuildStatus = new HNMO.Interfaces.GuildMemberStatus(guildId, HNMO.Interfaces.GuildPosition.NormalMember);
        receiver.GuildStatus = new HNMO.Interfaces.GuildMemberStatus(guildId, HNMO.Interfaces.GuildPosition.NormalMember);
        receiver.MuHelperSettings = MuHelperSettingsSerializer.TryDeserialize(BuildFullyEnabledBlob());

        // Non-VIP cannot use VIP-only guild auto-accept.
        Assert.That(await PartyRequestHandler.TryAutoAcceptPartyRequestAsync(receiver, requester).ConfigureAwait(false), Is.False);
        Assert.That(receiver.Party, Is.Null);

        // Once receiver becomes Bronze VIP, server accepts immediately.
        receiver.Attributes!.AddElement(new SimpleElement(1, AggregateType.AddRaw), Stats.IsVip);
        Assert.That(await PartyRequestHandler.TryAutoAcceptPartyRequestAsync(receiver, requester).ConfigureAwait(false), Is.True);
        Assert.That(receiver.Party, Is.Not.Null);
    }

    /// <summary>Verifies <see cref="MuHelperFeaturePolicy.WrapForPlayer"/> enforces live rules for human players while leaving AI bots untouched.</summary>
    [Test]
    public async ValueTask WrapForPlayer_EnforcesHostChangesLiveForPlayersAndPreservesBotsAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var plugin = gameContext.FeaturePlugIns.GetPlugIn<MuHelperFeaturePlugIn>()!;
        plugin.Configuration = new MuHelperConfiguration
        {
            AutoRepairMode = UltimateFeatureMode.HigherVip,
            ObtainRangeMode = UltimateFeatureMode.Off,
        };

        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var raw = MuHelperSettingsSerializer.TryDeserialize(BuildFullyEnabledBlob());
        var wrapped = MuHelperFeaturePolicy.WrapForPlayer(raw, player)!;

        Assert.That(wrapped.RepairItem, Is.False);
        Assert.That(wrapped.ObtainRange, Is.EqualTo(0));

        // Grant Silver VIP -> RepairItem unlocks live without re-wrapping.
        player.Attributes!.AddElement(new SimpleElement(2, AggregateType.AddRaw), Stats.IsVip);
        Assert.That(wrapped.RepairItem, Is.True);
        Assert.That(wrapped.ObtainRange, Is.EqualTo(0));

        // Bot account bypasses player helper gates.
        var bot = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        bot.Account!.IsBot = true;
        var botSettings = new BotMuHelperSettings();
        Assert.That(MuHelperFeaturePolicy.WrapForPlayer(botSettings, bot), Is.SameAs(botSettings));
    }

    /// <summary>Verifies <see cref="UltimateAutoPlayPolicyWriter"/> includes new feature tiers &amp; defaults cleanly.</summary>
    [Test]
    public void UltimatePolicyWriter_IncludesStopTimerAlertsHudBarAutoPickSkillsAndDefaults()
    {
        var cfg = new UltimateAutoPlayConfiguration
        {
            StopTimer = UltimateFeatureMode.VipOnly,
            Alerts = UltimateFeatureMode.HigherVip,
            HudBar = UltimateFeatureMode.Off,
            AutoPickSkills = UltimateFeatureMode.VipOnly,
            DefaultPreset = "balanced",
            DefaultStopAfterMinutes = 45,
            DefaultShowUltimateHud = true,
            DefaultAlertOnDeath = true,
        };

        using var vip1 = JsonDocument.Parse(UltimateAutoPlayPolicyWriter.Write(cfg, plugInActive: true, vipLevel: 1));
        var features = vip1.RootElement.GetProperty("features");
        var defaults = vip1.RootElement.GetProperty("defaults");

        Assert.Multiple(() =>
        {
            Assert.That(features.GetProperty("stopTimer").GetProperty("allowed").GetBoolean(), Is.True);
            Assert.That(features.GetProperty("autoPickSkills").GetProperty("allowed").GetBoolean(), Is.True);
            Assert.That(features.GetProperty("alerts").GetProperty("allowed").GetBoolean(), Is.False);
            Assert.That(features.GetProperty("alerts").GetProperty("vipRequired").GetBoolean(), Is.True);
            Assert.That(features.GetProperty("hudBar").GetProperty("allowed").GetBoolean(), Is.False);
            Assert.That(features.GetProperty("hudBar").GetProperty("vipRequired").GetBoolean(), Is.False);

            Assert.That(defaults.GetProperty("preset").GetString(), Is.EqualTo("balanced"));
            Assert.That(defaults.GetProperty("stopAfterMinutes").GetInt32(), Is.EqualTo(45));
            Assert.That(defaults.GetProperty("showUltimateHud").GetBoolean(), Is.True);
            Assert.That(defaults.GetProperty("alertOnDeath").GetBoolean(), Is.True);
        });
    }

    /// <summary>Verifies <see cref="SeasonNineSystemsPlugIn.BuildRealmClientStateJson(IGameContext, IReadOnlySet{string}?, int)"/> emits <c>muHelperPolicy</c> across all 4 realms.</summary>
    [TestCase("s6", false)]
    [TestCase("s9", false)]
    [TestCase("arena", false)]
    [TestCase("classic", true)]
    public void BuildRealmClientStateJson_EmitsMuHelperPolicyAcrossAllRealms(string realm, bool isClassic)
    {
        var previousClassic = ClassicRules.ActiveOverride;
        var previousArena = HNMO.GameLogic.PlugIns.Arena.ArenaRules.ActiveForTests.Value;
        try
        {
            ClassicRules.ActiveOverride = isClassic;
            HNMO.GameLogic.PlugIns.Arena.ArenaRules.ActiveForTests.Value = realm == "arena";

            var plugs = new List<PlugInConfiguration>();
            if (realm == "s9")
            {
                plugs.Add(new PlugInConfiguration
                {
                    TypeId = typeof(SeasonNineSystemsPlugIn).GUID,
                    IsActive = true,
                    CustomConfiguration = JsonSerializer.Serialize(new SeasonNineSystemsConfiguration { Enabled = true, SeasonNineOnly = false }),
                });
            }

            var gameContext = GameContextTestHelper.CreateGameContext(plugs);
            var muHelper = gameContext.FeaturePlugIns.GetPlugIn<MuHelperFeaturePlugIn>()!;
            muHelper.Configuration = new MuHelperConfiguration
            {
                Enabled = true,
                ComboMode = UltimateFeatureMode.HigherVip,
                DefaultObtainRange = 8,
                DefaultPickAllItems = true,
            };

            using var docVip0 = JsonDocument.Parse(SeasonNineSystemsPlugIn.BuildRealmClientStateJson(gameContext, hidden: null, vipLevel: 0));
            var policy0 = docVip0.RootElement.GetProperty("muHelperPolicy");
            Assert.Multiple(() =>
            {
                Assert.That(policy0.GetProperty("enabled").GetBoolean(), Is.True);
                Assert.That(policy0.GetProperty("features").GetProperty("combo").GetProperty("allowed").GetBoolean(), Is.False);
                Assert.That(policy0.GetProperty("features").GetProperty("combo").GetProperty("vipRequired").GetBoolean(), Is.True);
                Assert.That(policy0.GetProperty("defaults").GetProperty("obtainRange").GetInt32(), Is.EqualTo(8));
                Assert.That(policy0.GetProperty("defaults").GetProperty("pickAllItems").GetBoolean(), Is.True);
            });

            using var docVip2 = JsonDocument.Parse(SeasonNineSystemsPlugIn.BuildRealmClientStateJson(gameContext, hidden: null, vipLevel: 2));
            Assert.That(docVip2.RootElement.GetProperty("muHelperPolicy").GetProperty("features").GetProperty("combo").GetProperty("allowed").GetBoolean(), Is.True);
        }
        finally
        {
            ClassicRules.ActiveOverride = previousClassic;
            HNMO.GameLogic.PlugIns.Arena.ArenaRules.ActiveForTests.Value = previousArena;
        }
    }

    private static byte[] BuildFullyEnabledBlob()
    {
        var cfg = new MuHelperConfiguration
        {
            DefaultHuntingRange = 5,
            DefaultLongRangeCounterAttack = true,
            DefaultReturnToOriginalPosition = true,
            DefaultMaxSecondsAway = 15,
            DefaultUseCombo = true,
            DefaultFallbackBasicAttack = true,
            DefaultUseSelfDefense = true,
            DefaultBuffOnDuration = true,
            DefaultBuffDurationForParty = true,
            DefaultBuffCastIntervalSeconds = 10,
            DefaultSupportParty = true,
            DefaultAutoHealParty = true,
            DefaultHealPartyThresholdPercent = 50,
            DefaultUseHealPotion = true,
            DefaultPotionThresholdPercent = 50,
            DefaultAutoHeal = true,
            DefaultHealThresholdPercent = 40,
            DefaultUseDrainLife = true,
            DefaultUseDarkRaven = true,
            DefaultDarkRavenBehavior = 1,
            DefaultRepairItem = true,
            DefaultObtainRange = 8,
            DefaultPickAllItems = true,
            DefaultPickJewel = true,
            DefaultPickZen = true,
            DefaultPickAncient = true,
            DefaultPickExcellent = true,
            DefaultPickExtraItems = true,
            DefaultExtraItemNames = ["Jewel"],
            DefaultAutoAcceptFriend = true,
            DefaultAutoAcceptGuild = true,
        };
        return MuHelperBlobCodec.BuildDefaultBlob(cfg, vipLevel: 2, vipFeatureAllowed: true);
    }

    /// <summary>Verifies saving while <c>BuffsMode</c> is VIP-only preserves saved buff slots and <see cref="MuHelperFeaturePolicy.WrapForPlayer"/> unlocks them live when opened to Free.</summary>
    [Test]
    public async ValueTask SaveDataAsync_PreservesBuffSlotsWhenVipOnly_AndUnlocksLiveWhenOpenedAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var plugin = gameContext.FeaturePlugIns.GetPlugIn<MuHelperFeaturePlugIn>()!;
        plugin.Configuration = new MuHelperConfiguration
        {
            Enabled = true,
            BuffsMode = UltimateFeatureMode.VipOnly,
        };

        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var blob = new byte[MuHelperBlobCodec.BlobLength];
        blob[15] = 10; // CastingBuffMin
        blob[17] = 27;
        blob[19] = 28;
        blob[21] = 26;
        blob[26] = 0x04; // BuffDurationFlag

        var action = new UpdateMuHelperConfigurationAction();
        await action.SaveDataAsync(player, blob).ConfigureAwait(false);

        var savedRaw = MuHelperSettingsSerializer.TryDeserialize(player.SelectedCharacter!.MuHelperConfiguration)!;
        Assert.Multiple(() =>
        {
            Assert.That(savedRaw.BuffSkill0Id, Is.EqualTo(27));
            Assert.That(savedRaw.BuffSkill1Id, Is.EqualTo(28));
            Assert.That(savedRaw.BuffSkill2Id, Is.EqualTo(26));
            Assert.That(savedRaw.BuffCastIntervalSeconds, Is.EqualTo(10));
            Assert.That(savedRaw.BuffOnDuration, Is.True);
        });

        var wrapped = MuHelperFeaturePolicy.WrapForPlayer(savedRaw, player)!;
        Assert.Multiple(() =>
        {
            Assert.That(wrapped.BuffSkill0Id, Is.EqualTo(0));
            Assert.That(wrapped.BuffSkill1Id, Is.EqualTo(0));
            Assert.That(wrapped.BuffSkill2Id, Is.EqualTo(0));
        });

        plugin.Configuration.BuffsMode = UltimateFeatureMode.Free;
        Assert.Multiple(() =>
        {
            Assert.That(wrapped.BuffSkill0Id, Is.EqualTo(27));
            Assert.That(wrapped.BuffSkill1Id, Is.EqualTo(28));
            Assert.That(wrapped.BuffSkill2Id, Is.EqualTo(26));
            Assert.That(wrapped.BuffCastIntervalSeconds, Is.EqualTo(10));
            Assert.That(wrapped.BuffOnDuration, Is.True);
        });
    }
}
