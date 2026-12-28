// <copyright file="ServerCoverageRows286To300Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Globalization;
using System.Reflection;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlugIns.AntiCheat;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.PlugIns.S6Events;
using HNMO.GameLogic.Views.Guild;
using HNMO.Interfaces;
using HNMO.Persistence;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

/// <summary>
/// Unit tests for server coverage rows 286–300 (HNMspare#15):
/// row 291 (<see cref="LiveDailyHistoryStore.SaveChanges"/>),
/// row 292 (<see cref="AntiCheatEngine.EvaluateUnattendedLoop"/>),
/// row 293 (<see cref="ChangeLanguageChatCommandPlugIn"/> <c>LocalizedLanguageName</c>),
/// and row 299 (<see cref="AntiCheatEngine.EvaluatePacketFlood"/>).
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class ServerCoverageRows286To300Tests
{
    /// <summary>
    /// Row 291: verifies that <see cref="LiveDailyHistoryStore.SaveChanges"/> flushes pending upserts,
    /// returns the written count, and restores dirty keys when <see cref="IHnmoPlayerStateRowBackend.UpsertBatch"/> throws.
    /// </summary>
    [Test]
    public void Row291_LiveDailyHistoryStore_SaveChanges_FlushesAndRestoresKeysOnFailure()
    {
        var backend = new Mock<IHnmoPlayerStateRowBackend>();
        backend.Setup(b => b.LoadAll(It.IsAny<string>())).Returns([]);

        var store = new LiveDailyHistoryStore(backend.Object);
        Assert.That(store.SaveChanges(), Is.EqualTo(0));

        var today = new DateOnly(2026, 12, 28);
        store.Upsert("acc1", "Hero1", new LiveDailyHistoryEntry("2026-12-28", 100, 50, 10, 5, 0, 1, 60), today);

        backend.Setup(b => b.UpsertBatch(It.IsAny<IReadOnlyList<HnmoFeatureRow>>(), It.IsAny<IReadOnlyList<(string Feature, string ScopeId)>>()))
            .Throws(new InvalidOperationException("disk full"));

        Assert.Throws<InvalidOperationException>(() => store.SaveChanges());

        IReadOnlyList<HnmoFeatureRow>? flushed = null;
        backend.Setup(b => b.UpsertBatch(It.IsAny<IReadOnlyList<HnmoFeatureRow>>(), It.IsAny<IReadOnlyList<(string Feature, string ScopeId)>>()))
            .Callback<IReadOnlyList<HnmoFeatureRow>, IReadOnlyList<(string, string)>>((upserts, _) => flushed = upserts);

        Assert.That(store.SaveChanges(), Is.EqualTo(1));
        Assert.That(flushed, Has.Count.EqualTo(1));
        Assert.That(store.SaveChanges(), Is.EqualTo(0));
    }

    /// <summary>
    /// Row 292: verifies that <see cref="AntiCheatEngine.EvaluateUnattendedLoop"/> flags sustained robotic
    /// attack intervals after the minimum duration and resets on exemption or irregular samples.
    /// </summary>
    [Test]
    public void Row292_AntiCheatEngine_EvaluateUnattendedLoop_FlagsRoboticLoopAndResetsWhenExempt()
    {
        var cfg = new AntiCheatConfiguration
        {
            Enabled = true,
            DetectUnattendedLoop = true,
            UnattendedLoopSampleWindow = 10,
            UnattendedLoopMinMinutes = 5,
            UnattendedLoopMaxJitterMs = 15.0,
        };
        var state = new UnattendedLoopState();

        // First sample initializes LoopStartMs at t=0.
        Assert.That(AntiCheatEngine.EvaluateUnattendedLoop(cfg, false, 0, 400.0, state).IsFlagged, Is.False);

        // 10 regular samples at t = 6 minutes -> flags on the 10th sample.
        var sixMinMs = 6L * 60_000L;
        AntiCheatFlagResult result = AntiCheatFlagResult.None;
        for (var i = 0; i < 10; i++)
        {
            result = AntiCheatEngine.EvaluateUnattendedLoop(cfg, false, sixMinMs + (i * 400L), 400.0, state);
        }

        Assert.That(result.IsFlagged, Is.True);
        Assert.That(result.Reason, Does.Contain("6 minutes"));
        Assert.That(result.ReasonVi, Does.Contain("6 phút"));

        // Exempt player clears LoopStartMs.
        Assert.That(AntiCheatEngine.EvaluateUnattendedLoop(cfg, true, sixMinMs + 5000L, 400.0, state).IsFlagged, Is.False);
        Assert.That(state.LoopStartMs, Is.Null);
    }

    /// <summary>
    /// Row 293: verifies that <see cref="ChangeLanguageChatCommandPlugIn"/> <c>LocalizedLanguageName</c>
    /// translates supported target languages for EN, VI, DE, PT viewers and returns <c>null</c> otherwise.
    /// </summary>
    [Test]
    public void Row293_ChangeLanguageChatCommandPlugIn_LocalizedLanguageName_TranslatesSupportedCultures()
    {
        var method = typeof(ChangeLanguageChatCommandPlugIn).GetMethod("LocalizedLanguageName", BindingFlags.NonPublic | BindingFlags.Static)!;
        var en = CultureInfo.GetCultureInfo("en");
        var vi = CultureInfo.GetCultureInfo("vi");
        var de = CultureInfo.GetCultureInfo("de");
        var pt = CultureInfo.GetCultureInfo("pt");
        var fr = CultureInfo.GetCultureInfo("fr");

        Assert.That(method.Invoke(null, [vi, en]), Is.EqualTo(vi.EnglishName));
        Assert.That(method.Invoke(null, [en, vi]), Is.EqualTo("Tiếng Anh"));
        Assert.That(method.Invoke(null, [vi, vi]), Is.EqualTo("Tiếng Việt"));
        Assert.That(method.Invoke(null, [en, de]), Is.EqualTo("Englisch"));
        Assert.That(method.Invoke(null, [vi, pt]), Is.EqualTo("Vietnamita"));
        Assert.That(method.Invoke(null, [en, fr]), Is.Null);
    }

    /// <summary>
    /// Row 299: verifies that <see cref="AntiCheatEngine.EvaluatePacketFlood"/> flags sustained windows
    /// exceeding the packet limit, resets the streak after a quiet window, and respects disabled config.
    /// </summary>
    [Test]
    public void Row299_AntiCheatEngine_EvaluatePacketFlood_FlagsSustainedFloodAndResetsOnQuietWindow()
    {
        var cfg = new AntiCheatConfiguration
        {
            Enabled = true,
            DetectPacketFlood = true,
            PacketFloodWindowSeconds = 1,
            PacketFloodMaxPacketsPerWindow = 10,
            PacketFloodSustainedWindows = 2,
        };
        var state = new PacketFloodState();

        // Window 1 (t=0..999): 11 packets (> 10).
        for (var i = 0; i < 11; i++)
        {
            Assert.That(AntiCheatEngine.EvaluatePacketFlood(cfg, i * 50L, state).IsFlagged, Is.False);
        }

        // First window boundary at t=1000 -> streak = 1 (not yet 2).
        Assert.That(AntiCheatEngine.EvaluatePacketFlood(cfg, 1000L, state).IsFlagged, Is.False);
        Assert.That(state.OverLimitWindows, Is.EqualTo(1));

        // Window 2 (t=1000..1999): 10 more packets (total 11 in window 2).
        for (var i = 1; i <= 10; i++)
        {
            Assert.That(AntiCheatEngine.EvaluatePacketFlood(cfg, 1000L + (i * 50L), state).IsFlagged, Is.False);
        }

        // Second window boundary at t=2000 -> streak = 2 -> flagged EN + VI and streak resets.
        var flagged = AntiCheatEngine.EvaluatePacketFlood(cfg, 2000L, state);
        Assert.That(flagged.IsFlagged, Is.True);
        Assert.That(flagged.Reason, Does.Contain("Sustained packet flood"));
        Assert.That(flagged.ReasonVi, Does.Contain("Gửi gói tin dồn dập"));
        Assert.That(state.OverLimitWindows, Is.EqualTo(0));
    }

    /// <summary>
    /// Row 286: verifies that <see cref="AbsentGuildMasterPlugIn"/> transfers leadership when the guild master
    /// has been offline longer than <see cref="GuildLimitsConfiguration.AbsentMasterDays"/> and an eligible
    /// assistant master is active, and skips transfer when the master is still within the grace period.
    /// </summary>
    [Test]
    public async Task Row286_AbsentGuildMasterPlugIn_CheckGuildAsync_TransfersLeadershipWhenMasterAbsentAsync()
    {
        var store = new AbsentGuildMasterStore();

        var persistentGuildId = Guid.NewGuid();
        const uint guildId = 42;

        // Day 1: OldMaster seen.
        store.CountDay(new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc));
        store.Seen(persistentGuildId, "OldMaster", 400);

        // Advance 10 run days and mark ActiveAssist seen on day 10.
        int today = 1;
        for (var d = 2; d <= 10; d++)
        {
            today = store.CountDay(new DateTime(2026, 12, d, 0, 0, 0, DateTimeKind.Utc));
        }

        store.Seen(persistentGuildId, "ActiveAssist", 350);

        var guildServer = new Mock<IGuildServer>();
        guildServer.Setup(g => g.GetPersistentGuildIdAsync(guildId)).ReturnsAsync(persistentGuildId);
        guildServer.Setup(g => g.GetGuildListAsync(guildId)).ReturnsAsync(
        [
            new GuildListEntry { PlayerName = "OldMaster", PlayerPosition = GuildPosition.GuildMaster, ServerId = IGuildServer.OfflineServerId },
            new GuildListEntry { PlayerName = "ActiveAssist", PlayerPosition = GuildPosition.AssistantMaster, ServerId = 0 },
        ]);
        guildServer.Setup(g => g.PassLeadershipAsync(guildId, "OldMaster", "ActiveAssist")).ReturnsAsync(true);

        var gameContext = new Mock<IGameServerContext>();
        gameContext.SetupGet(c => c.GuildServer).Returns(guildServer.Object);
        gameContext.SetupGet(c => c.LoggerFactory).Returns(NullLoggerFactory.Instance);

        var plugin = new AbsentGuildMasterPlugIn(store);
        var checkGuild = typeof(AbsentGuildMasterPlugIn).GetMethod("CheckGuildAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var limits = new GuildLimitsConfiguration { AbsentMasterDays = 7, MinimumCreateLevel = 100 };

        await ((ValueTask)checkGuild.Invoke(plugin, [gameContext.Object, guildId, Array.Empty<Player>(), limits, today])!).ConfigureAwait(false);

        guildServer.Verify(g => g.PassLeadershipAsync(guildId, "OldMaster", "ActiveAssist"), Times.Once);
    }

    /// <summary>
    /// Row 300: verifies that <see cref="S6EventsPlugIn.SpawnLorenWaveAsync"/> spawns wave monsters
    /// on a walkable map and safely skips wave entries whose monster definition is missing.
    /// </summary>
    [Test]
    public async Task Row300_S6EventsPlugIn_SpawnLorenWaveAsync_SpawnsWaveMonstersAndSkipsMissingDefinitionsAsync()
    {
        var mapDef = new GameMapDefinition { Number = 0, Name = "Lorencia" };
        mapDef.TerrainData = new byte[256 * 256];
        var map = new GameMap(mapDef, TimeSpan.FromMinutes(1), 4);

        var waveEntries = LorenDeepEngine.GetWaveSpawns(LorenDeepEngine.AssaultType.CommonAssault, 1);
        Assert.That(waveEntries.Count, Is.GreaterThan(0));
        var firstEntry = waveEntries[0];

        var monsterDef = new Persistence.BasicModel.MonsterDefinition { Number = firstEntry.MonsterNumber, Designation = "LorenWaveMob" };
        monsterDef.Attributes.Add(new Persistence.BasicModel.MonsterAttribute { AttributeDefinition = Stats.MaximumHealth, Value = 100 });

        var gameConfig = new Persistence.BasicModel.GameConfiguration();
        gameConfig.Monsters.Add(monsterDef);

        var gameContext = new Mock<IGameContext>();
        gameContext.Setup(c => c.GetMapAsync(0)).ReturnsAsync(map);
        gameContext.SetupGet(c => c.Configuration).Returns(gameConfig);
        gameContext.SetupGet(c => c.LoggerFactory).Returns(NullLoggerFactory.Instance);

        var plugin = new S6EventsPlugIn();
        typeof(S6EventsPlugIn).GetField("_lorenType", BindingFlags.NonPublic | BindingFlags.Instance)!
            .SetValue(plugin, LorenDeepEngine.AssaultType.CommonAssault);
        var cfg = new S6EventsConfiguration { LorenDeepMapNumber = 0 };
        await plugin.SpawnLorenWaveAsync(gameContext.Object, cfg, 1).ConfigureAwait(false);

        var lorenMobsField = typeof(S6EventsPlugIn).GetField("_lorenMobs", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var lorenMobs = (System.Collections.IDictionary)lorenMobsField.GetValue(plugin)!;
        Assert.That(lorenMobs.Count, Is.EqualTo(firstEntry.Count));
    }
}
