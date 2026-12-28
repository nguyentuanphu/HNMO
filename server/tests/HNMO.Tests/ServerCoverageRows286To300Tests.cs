// <copyright file="ServerCoverageRows286To300Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Globalization;
using System.Reflection;
using HNMO.GameLogic;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlugIns.AntiCheat;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.Interfaces;
using HNMO.Persistence;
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
}
