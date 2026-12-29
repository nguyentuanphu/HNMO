// <copyright file="Batch21AutoPlayLicenseTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Buffers.Binary;
using System.Text.Json;
using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.PlayerActions.Guild;
using HNMO.GameLogic.PlayerActions.MuHelper;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views.Guild;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for Batch #21: 27 host Auto-Play feature modes, new-character defaults, server-side sanitization, and plan/license feature switches.</summary>
[TestFixture]
internal sealed class Batch21AutoPlayLicenseTests
{
    /// <summary>All 27 Auto-Play feature modes default to Free, enforce Free/Vip/HigherVip/Disabled across tiers, and preserve unknown JSON fields.</summary>
    [Test]
    public void All27FeatureModesDefaultFreeAndEnforceAccessMatrix()
    {
        var modes = new AutoPlayFeatureModes();
        var map = modes.ToDictionary();
        Assert.Multiple(() =>
        {
            Assert.That(map, Has.Count.EqualTo(27));
            Assert.That(map.Values, Is.All.EqualTo(AutoPlayFeatureMode.Free));

            // Access matrix (higherVipMinTier = 2)
            Assert.That(AutoPlayFeatureModes.IsAllowed(AutoPlayFeatureMode.Free, 0, 2), Is.True);
            Assert.That(AutoPlayFeatureModes.IsAllowed(AutoPlayFeatureMode.Vip, 0, 2), Is.False);
            Assert.That(AutoPlayFeatureModes.IsAllowed(AutoPlayFeatureMode.Vip, 1, 2), Is.True);
            Assert.That(AutoPlayFeatureModes.IsAllowed(AutoPlayFeatureMode.HigherVip, 1, 2), Is.False);
            Assert.That(AutoPlayFeatureModes.IsAllowed(AutoPlayFeatureMode.HigherVip, 2, 2), Is.True);
            Assert.That(AutoPlayFeatureModes.IsAllowed(AutoPlayFeatureMode.Disabled, 3, 2), Is.False);
        });

        const string Json = """{"useCombo":"Vip","pickExcellent":"HigherVip","repairItem":"Disabled","futureMode":"keep-me"}""";
        var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        opts.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
        var parsed = JsonSerializer.Deserialize<AutoPlayFeatureModes>(Json, opts)!;
        Assert.Multiple(() =>
        {
            Assert.That(parsed.UseCombo, Is.EqualTo(AutoPlayFeatureMode.Vip));
            Assert.That(parsed.PickExcellent, Is.EqualTo(AutoPlayFeatureMode.HigherVip));
            Assert.That(parsed.RepairItem, Is.EqualTo(AutoPlayFeatureMode.Disabled));
            Assert.That(parsed.ExtensionData?["futureMode"].GetString(), Is.EqualTo("keep-me"));
        });
    }

    /// <summary>UpdateMuHelperConfigurationAction strips Vip/HigherVip/Disabled flags for non-VIP, allows Vip for tier 1, and allows HigherVip for tier 2+.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task UpdateConfigurationSanitizesCraftedBlobByVipTierAsync()
    {
        var world = new PlayerWorld();
        var cfg = new MuHelperConfiguration
        {
            Enabled = true,
            MinLevel = 1,
            MaxLevel = 400,
            PayInterval = TimeSpan.FromMinutes(5),
            HigherVipMinLevel = 2,
            FeatureModes = new AutoPlayFeatureModes
            {
                HuntingRange = AutoPlayFeatureMode.Free,
                UseCombo = AutoPlayFeatureMode.Vip,
                PickExcellent = AutoPlayFeatureMode.HigherVip,
                RepairItem = AutoPlayFeatureMode.Disabled,
                BuffSkills = AutoPlayFeatureMode.HigherVip,
            },
        };
        var feature = new MuHelperFeaturePlugIn { Configuration = cfg };
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(feature);

        var vipCfg = new VipConfiguration
        {
            Enabled = true,
            Levels =
            [
                new VipLevelDefinition { LevelId = 1, NameEn = "VIP 1", NameVi = "VIP 1" },
                new VipLevelDefinition { LevelId = 2, NameEn = "VIP 2", NameVi = "VIP 2" },
            ],
        };
        var vipPlugIn = new VipPlugIn { Configuration = vipCfg, StateStore = new MemoryStateStore() };
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(vipPlugIn);

        var (player, views) = await world.EnterAsync(world.Character(100, 100)).ConfigureAwait(false);
        try
        {
            player.Account!.LoginName = "ap_user";
            var action = new UpdateMuHelperConfigurationAction();

            // Crafted blob enabling HuntingRange=6, Combo, PickExcellent, RepairItem, BuffSkill0=42.
            var crafted = new byte[69];
            crafted[1] |= 1 << 5; // PickExcellent
            crafted[2] = 6; // HuntingRange = 6
            BinaryPrimitives.WriteUInt16LittleEndian(crafted.AsSpan(17), 42); // BuffSkill0
            crafted[25] |= 1 << 5; // UseCombo
            crafted[27] |= 1 << 5; // RepairItem

            // Non-VIP (tier 0): runtime update strips VIP/HigherVip/Disabled, stored player blob stays untouched.
            await action.SaveDataAsync(player, crafted).ConfigureAwait(false);
            var runtime0 = views.MuHelperSettings.ToArray();
            var stored0 = player.SelectedCharacter!.MuHelperConfiguration!;
            Assert.Multiple(() =>
            {
                Assert.That(runtime0[2] & 0x0F, Is.EqualTo(6));
                Assert.That((runtime0[25] & (1 << 5)) != 0, Is.False);
                Assert.That((runtime0[1] & (1 << 5)) != 0, Is.False);
                Assert.That((runtime0[27] & (1 << 5)) != 0, Is.False);
                Assert.That(BinaryPrimitives.ReadUInt16LittleEndian(runtime0.AsSpan(17)), Is.Zero);
                Assert.That(stored0, Is.EqualTo(crafted));
            });

            // VIP 1: Combo allowed in runtime copy, PickExcellent/BuffSkills/RepairItem stripped; stored blob intact.
            SetVipTier(vipPlugIn, "ap_user", 1, world.Clock.UtcNow.AddDays(1));
            await action.SaveDataAsync(player, crafted).ConfigureAwait(false);
            var runtime1 = views.MuHelperSettings.ToArray();
            Assert.Multiple(() =>
            {
                Assert.That((runtime1[25] & (1 << 5)) != 0, Is.True);
                Assert.That((runtime1[1] & (1 << 5)) != 0, Is.False);
                Assert.That((runtime1[27] & (1 << 5)) != 0, Is.False);
                Assert.That(BinaryPrimitives.ReadUInt16LittleEndian(runtime1.AsSpan(17)), Is.Zero);
                Assert.That(player.SelectedCharacter.MuHelperConfiguration, Is.EqualTo(crafted));
            });

            // VIP 2 (HigherVip): Combo + PickExcellent + BuffSkills allowed, RepairItem (Disabled) still stripped; stored blob intact.
            SetVipTier(vipPlugIn, "ap_user", 2, world.Clock.UtcNow.AddDays(1));
            await action.SaveDataAsync(player, crafted).ConfigureAwait(false);
            var runtime2 = views.MuHelperSettings.ToArray();
            Assert.Multiple(() =>
            {
                Assert.That((runtime2[25] & (1 << 5)) != 0, Is.True);
                Assert.That((runtime2[1] & (1 << 5)) != 0, Is.True);
                Assert.That(BinaryPrimitives.ReadUInt16LittleEndian(runtime2.AsSpan(17)), Is.EqualTo(42));
                Assert.That((runtime2[27] & (1 << 5)) != 0, Is.False);
                Assert.That(player.SelectedCharacter.MuHelperConfiguration, Is.EqualTo(crafted));
            });
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Starting MU Helper re-sanitizes saved blobs so an expired VIP cannot keep running VIP-only flags.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MuHelperStartReSanitizesWhenVipExpiresAsync()
    {
        var world = new PlayerWorld();
        world.Class.StatAttributes.Add(new Model.StatAttributeDefinition(Stats.Level, 0, false) { Id = Guid.NewGuid() });
        world.StoredValues.Add((Stats.Level, 100));
        world.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(new MuHelperFeaturePlugIn
        {
            Configuration = new MuHelperConfiguration
            {
                Enabled = true,
                MinLevel = 1,
                MaxLevel = 400,
                PayInterval = TimeSpan.FromMinutes(5),
                StageInterval = TimeSpan.FromMinutes(200),
                CostPerStage = [10],
                FeatureModes = new AutoPlayFeatureModes { PickExcellent = AutoPlayFeatureMode.Vip },
            },
        });

        var (player, views) = await world.EnterAsync(world.Character(100, 100)).ConfigureAwait(false);
        try
        {
            player.SelectedCharacter!.Attributes.First(a => a.Definition == Stats.Level).Value = 100;
            player.TryAddMoney(1000);
            var blob = new byte[69];
            blob[1] |= 1 << 5; // PickExcellent
            player.SelectedCharacter.MuHelperConfiguration = blob;

            await player.MuHelper.TryStartAsync().ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                // Runtime copy pushed to client is sanitized; saved blob remains untouched for when VIP is renewed.
                Assert.That((views.MuHelperSettings.ToArray()[1] & (1 << 5)) != 0, Is.False);
                Assert.That((player.SelectedCharacter.MuHelperConfiguration![1] & (1 << 5)) != 0, Is.True);
            });
        }
        finally
        {
            await player.MuHelper.StopAsync().ConfigureAwait(false);
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>New-character default Auto-Play settings start OFF and encode cleanly into a 69-byte blob preserving unknown JSON fields.</summary>
    [Test]
    public void MuHelperDefaultSettingsStartOffAndEncodeBlob()
    {
        var defaults = new MuHelperDefaultSettings();
        var blob = defaults.ToConfigurationBlob();
        Assert.Multiple(() =>
        {
            Assert.That(blob, Has.Length.EqualTo(69));
            Assert.That(blob.All(b => b == 0), Is.True);
        });

        var custom = JsonSerializer.Deserialize<MuHelperDefaultSettings>(
            """{"huntingRange":6,"obtainRange":8,"pickJewel":true,"useHealPotion":true,"potionThresholdPercent":50,"extraDefault":123}""",
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        var encoded = custom.ToConfigurationBlob();
        Assert.Multiple(() =>
        {
            Assert.That(encoded[2] & 0x0F, Is.EqualTo(6));
            Assert.That((encoded[2] >> 4) & 0x0F, Is.EqualTo(8));
            Assert.That((encoded[1] & (1 << 3)) != 0, Is.True);
            Assert.That((encoded[25] & 1) != 0, Is.True);
            Assert.That(encoded[23] & 0x0F, Is.EqualTo(5));
            Assert.That(custom.ExtensionData?["extraDefault"].GetInt32(), Is.EqualTo(123));
        });
    }

    /// <summary>HostFeatureSwitches defaults all enabled, preserves unknown JSON fields, and gates GuildWar / GuildSoccer cleanly.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task HostFeatureSwitchesGateGuildWarAndPreserveUnknownFieldsAsync()
    {
        var parsed = JsonSerializer.Deserialize<HostFeatureSwitches>(
            """{"guildWar":false,"guildSoccer":false,"futurePlanKey":"keep"}""",
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        Assert.Multiple(() =>
        {
            Assert.That(HostFeatureSwitches.Default.GuildWar, Is.True);
            Assert.That(HostFeatureSwitches.Default.GuildSoccer, Is.True);
            Assert.That(HostFeatureSwitches.Default.CastleSiege, Is.True);
            Assert.That(HostFeatureSwitches.Default.ItemMarket, Is.True);
            Assert.That(HostFeatureSwitches.Default.MultiVault, Is.True);
            Assert.That(HostFeatureSwitches.Default.OffLevel, Is.True);
            Assert.That(HostFeatureSwitches.Default.UltimateAutoPlay, Is.True);
            Assert.That(HostFeatureSwitches.Default.VipSystem, Is.True);
            Assert.That(parsed.GuildWar, Is.False);
            Assert.That(parsed.GuildSoccer, Is.False);
            Assert.That(parsed.ExtensionData?["futurePlanKey"].GetString(), Is.EqualTo("keep"));
        });

        var world = new PlayerWorld();
        var (player, views) = await world.EnterAsync(world.Character(100, 100)).ConfigureAwait(false);
        try
        {
            var action = new GuildWarRequestAction();

            // Disabled: refused cleanly with localized message and Failed result without touching guild state.
            HostFeatureSwitches.SetFor(world, new HostFeatureSwitches { GuildWar = false, GuildSoccer = false });
            await action.RequestWarAsync(player, "OtherGuild").ConfigureAwait(false);
            Assert.That(views.TakeLog(), Has.Some.Contains("Guild War is disabled"));

            await action.RequestBattleSoccerAsync(player, "OtherGuild").ConfigureAwait(false);
            Assert.That(views.TakeLog(), Has.Some.Contains("Battle Soccer is disabled"));

            // Re-enabled: passes license gate and hits normal guild membership check.
            HostFeatureSwitches.SetFor(world, null);
            await action.RequestWarAsync(player, "OtherGuild").ConfigureAwait(false);
            Assert.That(views.TakeLog(), Has.None.Contains("disabled by the server plan"));
        }
        finally
        {
            HostFeatureSwitches.SetFor(world, null);
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static void SetVipTier(VipPlugIn vipPlugIn, string login, int tier, DateTime untilUtc)
    {
        vipPlugIn.StateStore.Update<VipPlugIn.VipState>(vipPlugIn.Configuration!.FileName, VipPlugIn.SectionKey, existing =>
        {
            var state = existing ?? new VipPlugIn.VipState();
            state.Memberships[login] = new VipPlugIn.VipMembership { LevelId = tier, UntilUtc = untilUtc };
            return state;
        });
    }

    private sealed class MemoryStateStore : IHnmoStateStore
    {
        private readonly Dictionary<string, string> _data = new(StringComparer.OrdinalIgnoreCase);

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._data.TryGetValue($"{fileName}::{sectionKey}", out var json)
                ? JsonSerializer.Deserialize<T>(json)
                : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> mutator)
            where T : class
        {
            var current = this.Read<T>(fileName, sectionKey);
            var next = mutator(current);
            this._data[$"{fileName}::{sectionKey}"] = JsonSerializer.Serialize(next);
            return next;
        }
    }
}
