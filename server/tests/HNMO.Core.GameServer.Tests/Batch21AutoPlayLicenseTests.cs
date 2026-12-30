// <copyright file="Batch21AutoPlayLicenseTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.MessageHandler;

using System.Text;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.GameServer.MessageHandler.Originals;
using HNMO.GameServer.Tests.RemoteView;

/// <summary>Verifies F5:56 / F5:57 v2 wire format, wire mode enum (0=Off,1=Free,2=VipOnly,3=HigherVip), VIP defaults, string preset/targetPriority, and clamping.</summary>
[TestFixture]
internal sealed class Batch21AutoPlayLicenseTests : ViewTestBase
{
    private static readonly string[] ExpectedFeatureKeys =
    [
        "sparkleGuide", "extrasTown", "manaSdPotions", "jewelDeposit", "targetPriority",
        "patrol", "survival", "bossFocus", "presetsStats", "stopTimer",
        "alerts", "hudBar", "autoPickSkills",
    ];

    private static readonly string[] ExpectedDefaultKeys =
    [
        "preset", "returnWhenBagFull", "returnWhenOutOfPotions", "potionsToBuy", "sellJunk",
        "stopAfterMinutes", "alertOnDeath", "alertOnBagFull", "useManaPotion", "manaThreshold",
        "manaPotionsToBuy", "useSdPotion", "sdThreshold", "autoDepositJewels", "targetPriority",
        "prioritizeRareDrops", "patrolEnabled", "patrolIdleSeconds", "retreatHpPercent", "autoReturnAfterDeath",
        "showUltimateHud", "sparkleGuide", "bossFocus",
    ];

    /// <summary>Disabled or unavailable F5:57 emits the exact v2 disabled payload string.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task UltimateAutoPlayPolicyEmitsExactDisabledPayloadAsync()
    {
        await this.EnterAsync(Extended).ConfigureAwait(false);
        var handler = new HnmoUltimateAutoPlayRequestHandlerPlugIn();
        var pkt = new byte[] { 0xC1, 4, 0xF5, 0x56 };

        this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, pkt).ConfigureAwait(false);
        Assert.That(this.DecodeJson(0x57), Is.EqualTo("{\"v\":2,\"enabled\":false,\"isVip\":false,\"vipLevel\":0,\"features\":{}}"));

        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(new MuHelperFeaturePlugIn
        {
            Configuration = new MuHelperConfiguration { Enabled = false },
        });
        this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, pkt).ConfigureAwait(false);
        Assert.That(this.DecodeJson(0x57), Is.EqualTo("{\"v\":2,\"enabled\":false,\"isVip\":false,\"vipLevel\":0,\"features\":{}}"));
    }

    /// <summary>Default unconfigured F5:57 applies exact VIP gates (extrasTown=2, 7 HigherVip=3, 5 Free=1) and string preset/targetPriority.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task UltimateAutoPlayPolicyAppliesExactDefaultVipGatesAndStringDefaultsAsync()
    {
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(new MuHelperFeaturePlugIn
        {
            Configuration = new MuHelperConfiguration { Enabled = true },
        });
        await this.EnterAsync(Extended).ConfigureAwait(false);
        var handler = new HnmoUltimateAutoPlayRequestHandlerPlugIn();

        this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, new byte[] { 0xC1, 4, 0xF5, 0x56 }).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(this.DecodeJson(0x57));
        var feat = doc.RootElement.GetProperty("features");
        var def = doc.RootElement.GetProperty("defaults");

        Assert.Multiple(() =>
        {
            Assert.That(feat.GetProperty("extrasTown").GetProperty("mode").GetInt32(), Is.EqualTo(2));
            Assert.That(feat.GetProperty("extrasTown").GetProperty("requiredVipLevel").GetInt32(), Is.EqualTo(1));
            Assert.That(feat.GetProperty("extrasTown").GetProperty("allowed").GetBoolean(), Is.False);
            Assert.That(feat.GetProperty("extrasTown").GetProperty("vipRequired").GetBoolean(), Is.True);

            foreach (var key in new[] { "manaSdPotions", "jewelDeposit", "targetPriority", "patrol", "survival", "bossFocus", "presetsStats" })
            {
                Assert.That(feat.GetProperty(key).GetProperty("mode").GetInt32(), Is.EqualTo(3), key);
                Assert.That(feat.GetProperty(key).GetProperty("requiredVipLevel").GetInt32(), Is.EqualTo(2), key);
                Assert.That(feat.GetProperty(key).GetProperty("allowed").GetBoolean(), Is.False, key);
                Assert.That(feat.GetProperty(key).GetProperty("vipRequired").GetBoolean(), Is.True, key);
            }

            foreach (var key in new[] { "sparkleGuide", "stopTimer", "alerts", "hudBar", "autoPickSkills" })
            {
                Assert.That(feat.GetProperty(key).GetProperty("mode").GetInt32(), Is.EqualTo(1), key);
                Assert.That(feat.GetProperty(key).GetProperty("requiredVipLevel").GetInt32(), Is.Zero, key);
                Assert.That(feat.GetProperty(key).GetProperty("allowed").GetBoolean(), Is.True, key);
                Assert.That(feat.GetProperty(key).GetProperty("vipRequired").GetBoolean(), Is.False, key);
            }

            Assert.That(def.GetProperty("preset").ValueKind, Is.EqualTo(JsonValueKind.String));
            Assert.That(def.GetProperty("preset").GetString(), Is.EqualTo("custom"));
            Assert.That(def.GetProperty("targetPriority").ValueKind, Is.EqualTo(JsonValueKind.String));
            Assert.That(def.GetProperty("targetPriority").GetString(), Is.EqualTo("nearest"));
        });
    }

    /// <summary>F5:57 honors saved 0..3 wire mode overrides, string defaults, and clamps all numeric default ranges across VIP tiers.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task UltimateAutoPlayPolicyExposesExact13FeaturesAnd23ClampedDefaultsAsync()
    {
        var modes = new AutoPlayFeatureModes
        {
            RepairItem = AutoPlayFeatureMode.Disabled, // maps to wire Off (0)
            ExtensionData = new Dictionary<string, JsonElement>
            {
                ["sparkleGuide"] = JsonSerializer.Deserialize<JsonElement>("2"), // VipOnly
                ["bossFocus"] = JsonSerializer.Deserialize<JsonElement>("3"), // HigherVip
            },
        };
        var defaults = new MuHelperDefaultSettings
        {
            ExtensionData = new Dictionary<string, JsonElement>
            {
                ["preset"] = JsonSerializer.Deserialize<JsonElement>("\"bossHunt\""),
                ["targetPriority"] = JsonSerializer.Deserialize<JsonElement>("\"lowestHp\""),
                ["potionsToBuy"] = JsonSerializer.Deserialize<JsonElement>("999"),
                ["stopAfterMinutes"] = JsonSerializer.Deserialize<JsonElement>("5000"),
                ["manaThreshold"] = JsonSerializer.Deserialize<JsonElement>("150"),
                ["manaPotionsToBuy"] = JsonSerializer.Deserialize<JsonElement>("-5"),
                ["sdThreshold"] = JsonSerializer.Deserialize<JsonElement>("120"),
                ["patrolIdleSeconds"] = JsonSerializer.Deserialize<JsonElement>("300"),
                ["retreatHpPercent"] = JsonSerializer.Deserialize<JsonElement>("100"),
            },
        };
        var muCfg = new MuHelperConfiguration
        {
            Enabled = true,
            MinLevel = 1,
            MaxLevel = 400,
            PayInterval = TimeSpan.FromMinutes(5),
            StageInterval = TimeSpan.FromMinutes(200),
            HigherVipMinLevel = 2,
            FeatureModes = modes,
            DefaultCharacterSettings = defaults,
        };
        var vipPlugIn = new VipPlugIn
        {
            Configuration = new VipConfiguration
            {
                Enabled = true,
                Levels =
                [
                    new VipLevelDefinition { LevelId = 1, NameEn = "VIP 1", NameVi = "VIP 1" },
                    new VipLevelDefinition { LevelId = 2, NameEn = "VIP 2", NameVi = "VIP 2" },
                ],
            },
            StateStore = new MemoryStateStore(),
        };

        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(new MuHelperFeaturePlugIn { Configuration = muCfg });
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(vipPlugIn);
        await this.EnterAsync(Extended).ConfigureAwait(false);
        this.Player.Account!.LoginName = "f56user";

        var handler = new HnmoUltimateAutoPlayRequestHandlerPlugIn();
        var pkt = new byte[] { 0xC1, 4, 0xF5, 0x56 };

        // Tier 0 (non-VIP)
        _ = this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, pkt).ConfigureAwait(false);
        using (var doc0 = JsonDocument.Parse(this.DecodeJson(0x57)))
        {
            var root = doc0.RootElement;
            var feat = root.GetProperty("features");
            var def = root.GetProperty("defaults");
            Assert.Multiple(() =>
            {
                Assert.That(root.GetProperty("v").GetInt32(), Is.EqualTo(2));
                Assert.That(root.GetProperty("enabled").GetBoolean(), Is.True);
                Assert.That(root.GetProperty("isVip").GetBoolean(), Is.False);
                Assert.That(root.GetProperty("vipLevel").GetInt32(), Is.Zero);
                Assert.That(feat.EnumerateObject().Select(p => p.Name), Is.EquivalentTo(ExpectedFeatureKeys));
                Assert.That(def.EnumerateObject().Select(p => p.Name), Is.EquivalentTo(ExpectedDefaultKeys));

                var sparkle = feat.GetProperty("sparkleGuide");
                Assert.That(sparkle.GetProperty("mode").GetInt32(), Is.EqualTo(2));
                Assert.That(sparkle.GetProperty("requiredVipLevel").GetInt32(), Is.EqualTo(1));
                Assert.That(sparkle.GetProperty("allowed").GetBoolean(), Is.False);
                Assert.That(sparkle.GetProperty("vipRequired").GetBoolean(), Is.True);

                var boss = feat.GetProperty("bossFocus");
                Assert.That(boss.GetProperty("mode").GetInt32(), Is.EqualTo(3));
                Assert.That(boss.GetProperty("requiredVipLevel").GetInt32(), Is.EqualTo(2));
                Assert.That(boss.GetProperty("allowed").GetBoolean(), Is.False);
                Assert.That(boss.GetProperty("vipRequired").GetBoolean(), Is.True);

                var town = feat.GetProperty("extrasTown");
                Assert.That(town.GetProperty("mode").GetInt32(), Is.Zero);
                Assert.That(town.GetProperty("requiredVipLevel").GetInt32(), Is.Zero);
                Assert.That(town.GetProperty("allowed").GetBoolean(), Is.False);
                Assert.That(town.GetProperty("vipRequired").GetBoolean(), Is.False);

                Assert.That(def.GetProperty("preset").GetString(), Is.EqualTo("bossHunt"));
                Assert.That(def.GetProperty("targetPriority").GetString(), Is.EqualTo("lowestHp"));
                Assert.That(def.GetProperty("potionsToBuy").GetInt32(), Is.EqualTo(255));
                Assert.That(def.GetProperty("stopAfterMinutes").GetInt32(), Is.EqualTo(1440));
                Assert.That(def.GetProperty("manaThreshold").GetInt32(), Is.EqualTo(99));
                Assert.That(def.GetProperty("manaPotionsToBuy").GetInt32(), Is.Zero);
                Assert.That(def.GetProperty("sdThreshold").GetInt32(), Is.EqualTo(99));
                Assert.That(def.GetProperty("patrolIdleSeconds").GetInt32(), Is.EqualTo(120));
                Assert.That(def.GetProperty("retreatHpPercent").GetInt32(), Is.EqualTo(90));
            });
        }

        // Tier 2 (HigherVip)
        vipPlugIn.StateStore.Update<VipPlugIn.VipState>(vipPlugIn.Configuration.FileName, VipPlugIn.SectionKey, cur =>
        {
            var state = cur ?? new VipPlugIn.VipState();
            state.Memberships["f56user"] = new VipPlugIn.VipMembership { LevelId = 2, UntilUtc = this.World.Clock.UtcNow.AddDays(1) };
            return state;
        });

        _ = this.Connection.TakePackets();
        await handler.HandlePacketAsync(this.Player, pkt).ConfigureAwait(false);
        using (var doc2 = JsonDocument.Parse(this.DecodeJson(0x57)))
        {
            var root = doc2.RootElement;
            var feat = root.GetProperty("features");
            Assert.Multiple(() =>
            {
                Assert.That(root.GetProperty("isVip").GetBoolean(), Is.True);
                Assert.That(root.GetProperty("vipLevel").GetInt32(), Is.EqualTo(2));
                Assert.That(feat.GetProperty("sparkleGuide").GetProperty("allowed").GetBoolean(), Is.True);
                Assert.That(feat.GetProperty("sparkleGuide").GetProperty("vipRequired").GetBoolean(), Is.False);
                Assert.That(feat.GetProperty("bossFocus").GetProperty("allowed").GetBoolean(), Is.True);
                Assert.That(feat.GetProperty("bossFocus").GetProperty("vipRequired").GetBoolean(), Is.False);
                Assert.That(feat.GetProperty("extrasTown").GetProperty("allowed").GetBoolean(), Is.False);
            });
        }
    }

    private string DecodeJson(byte expectedSubCode)
    {
        var packets = this.Connection.TakePackets();
        var pkt = packets.FirstOrDefault(p => p.Length >= 5 && p[0] == 0xC2 && p[3] == 0xF5 && p[4] == expectedSubCode);
        Assert.That(pkt, Is.Not.Null, $"Expected F5:{expectedSubCode:X2} response packet.");
        return Encoding.UTF8.GetString(pkt!, 5, pkt!.Length - 5).TrimEnd('\0');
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
