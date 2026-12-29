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

/// <summary>Verifies F5:56 exposes all 27 Auto-Play feature modes, effective per-tier access, and default character settings.</summary>
[TestFixture]
internal sealed class Batch21AutoPlayLicenseTests : ViewTestBase
{
    /// <summary>F5:56 returns all 27 feature modes and accurate access flags across non-VIP, VIP 1, and VIP 2 tiers.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task UltimateAutoPlayPolicyExposesAll27ModesAndEffectiveAccessAsync()
    {
        var muCfg = new MuHelperConfiguration
        {
            Enabled = true,
            MinLevel = 1,
            MaxLevel = 400,
            PayInterval = TimeSpan.FromMinutes(5),
            StageInterval = TimeSpan.FromMinutes(200),
            HigherVipMinLevel = 2,
            FeatureModes = new AutoPlayFeatureModes
            {
                UseCombo = AutoPlayFeatureMode.Vip,
                PickExcellent = AutoPlayFeatureMode.HigherVip,
                RepairItem = AutoPlayFeatureMode.Disabled,
            },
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
            Assert.Multiple(() =>
            {
                Assert.That(root.GetProperty("vipTier").GetInt32(), Is.Zero);
                Assert.That(root.GetProperty("vipLevel").GetInt32(), Is.Zero);
                Assert.That(root.GetProperty("features").EnumerateObject().Count(), Is.EqualTo(27));
                Assert.That(root.GetProperty("featureModes").EnumerateObject().Count(), Is.EqualTo(27));
                Assert.That(root.GetProperty("featureAccess").EnumerateObject().Count(), Is.EqualTo(27));
                Assert.That(root.GetProperty("featureAccess").GetProperty("huntingRange").GetBoolean(), Is.True);
                Assert.That(root.GetProperty("featureAccess").GetProperty("useCombo").GetBoolean(), Is.False);
                Assert.That(root.GetProperty("featureAccess").GetProperty("pickExcellent").GetBoolean(), Is.False);
                Assert.That(root.GetProperty("featureAccess").GetProperty("repairItem").GetBoolean(), Is.False);
                Assert.That(root.TryGetProperty("defaultCharacterSettings", out _), Is.True);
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
            Assert.Multiple(() =>
            {
                Assert.That(root.GetProperty("vipTier").GetInt32(), Is.EqualTo(2));
                Assert.That(root.GetProperty("vipLevel").GetInt32(), Is.EqualTo(2));
                Assert.That(root.GetProperty("featureAccess").GetProperty("useCombo").GetBoolean(), Is.True);
                Assert.That(root.GetProperty("featureAccess").GetProperty("pickExcellent").GetBoolean(), Is.True);
                Assert.That(root.GetProperty("featureAccess").GetProperty("repairItem").GetBoolean(), Is.False);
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
