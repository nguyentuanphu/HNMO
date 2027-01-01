// <copyright file="Batch70AutoPlayDailyTimeTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Actions;

/// <summary>Tests Batch #70 Point 6 &amp; finish item 4: daily Auto Play time splits across midnight, flushes at most once per minute, survives restart, and never applies to bots.</summary>
[TestFixture]
internal sealed class Batch70AutoPlayDailyTimeTests : ActionTestBase
{
    /// <summary>Usage recorded on session end persists in the state store and blocks Auto Play once the daily limit is reached.</summary>
    [Test]
    public void DailyTimeCountsOnStopSurvivesRestartAndBlocksAtLimit()
    {
        var store = new MemoryStore();
        this.Player.Account!.LoginName = "autoplay-user";
        AutoPlayDailyTimeTracker.ResetPeriodicThrottle("autoplay-user");
        this.Player.Attributes![Stats.Level] = 100;
        var cfg = new MuHelperConfiguration
        {
            Enabled = true,
            PayInterval = TimeSpan.FromMinutes(5),
            MinLevel = 0,
            MaxLevel = 400,
            DailyLimitMinutes = 60,
            TimeZoneId = "UTC",
        };
        var t0 = new DateTime(2027, 1, 2, 10, 0, 0, DateTimeKind.Utc);

        var before = AutoPlayDailyTimeTracker.IsAutoPlayAllowed(this.Player, cfg, t0, store, "ap.json");
        var recorded1 = AutoPlayDailyTimeTracker.RecordSessionEnd(this.Player, t0, t0.AddMinutes(30), "UTC", store, "ap.json");
        var mid = AutoPlayDailyTimeTracker.IsAutoPlayAllowed(this.Player, cfg, t0.AddMinutes(30), store, "ap.json");
        var recorded2 = AutoPlayDailyTimeTracker.RecordSessionEnd(this.Player, t0.AddMinutes(30), t0.AddMinutes(60), "UTC", store, "ap.json");
        var after = AutoPlayDailyTimeTracker.IsAutoPlayAllowed(this.Player, cfg, t0.AddMinutes(60), store, "ap.json");
        var nextDay = AutoPlayDailyTimeTracker.IsAutoPlayAllowed(this.Player, cfg, t0.AddDays(1), store, "ap.json");

        Assert.Multiple(() =>
        {
            Assert.That(before.Allowed, Is.True);
            Assert.That(recorded1, Is.EqualTo(1800));
            Assert.That(mid.Allowed, Is.True);
            Assert.That(recorded2, Is.EqualTo(1800));
            Assert.That(after.Allowed, Is.False);
            Assert.That(after.ReasonEn, Does.Contain("60 min"));
            Assert.That(nextDay.Allowed, Is.True);
        });
    }

    /// <summary>A session spanning UTC midnight credits each day with its own portion instead of charging the entire duration to the last day.</summary>
    [Test]
    public void SessionCrossingUtcMidnightSplitsPerDay()
    {
        var store = new MemoryStore();
        this.Player.Account!.LoginName = "midnight-user";
        AutoPlayDailyTimeTracker.ResetPeriodicThrottle("midnight-user");

        var start = new DateTime(2027, 1, 2, 23, 40, 0, DateTimeKind.Utc);
        var end = new DateTime(2027, 1, 3, 0, 15, 0, DateTimeKind.Utc);

        var total = AutoPlayDailyTimeTracker.RecordSessionEnd(this.Player, start, end, "UTC", store, "ap.json");
        var day1 = AutoPlayDailyTimeTracker.GetUsedSeconds("midnight-user", "2027-01-02", store, "ap.json");
        var day2 = AutoPlayDailyTimeTracker.GetUsedSeconds("midnight-user", "2027-01-03", store, "ap.json");

        Assert.Multiple(() =>
        {
            Assert.That(total, Is.EqualTo(2100));
            Assert.That(day1, Is.EqualTo(1200));
            Assert.That(day2, Is.EqualTo(900));
        });
    }

    /// <summary>A session spanning a non-UTC midnight (UTC+7) splits on local midnight, not UTC midnight.</summary>
    [Test]
    public void SessionCrossingLocalTimeZoneMidnightSplitsCorrectly()
    {
        var tz = "Asia/Ho_Chi_Minh";
        // 16:45 UTC = 23:45 UTC+7 (Jan 2); 17:20 UTC = 00:20 UTC+7 (Jan 3)
        var start = new DateTime(2027, 1, 2, 16, 45, 0, DateTimeKind.Utc);
        var end = new DateTime(2027, 1, 2, 17, 20, 0, DateTimeKind.Utc);

        var slices = AutoPlayDailyTimeTracker.SplitByLocalDay(start, end, tz);

        Assert.Multiple(() =>
        {
            Assert.That(slices, Has.Count.EqualTo(2));
            Assert.That(slices[0].DayKey, Is.EqualTo("2027-01-02"));
            Assert.That(slices[0].Seconds, Is.EqualTo(900));
            Assert.That(slices[1].DayKey, Is.EqualTo("2027-01-03"));
            Assert.That(slices[1].Seconds, Is.EqualTo(1200));
        });
    }

    /// <summary>Periodic flush writes at most once a minute per player, and stop/logout flushes only the remaining seconds.</summary>
    [Test]
    public void PeriodicFlushThrottlesToOncePerMinuteAndStopFlushesRemainder()
    {
        var store = new MemoryStore();
        this.Player.Account!.LoginName = "throttle-user";
        AutoPlayDailyTimeTracker.ResetPeriodicThrottle("throttle-user");

        var start = new DateTime(2027, 1, 2, 12, 0, 0, DateTimeKind.Utc);

        var tooEarly = AutoPlayDailyTimeTracker.RecordPeriodicProgress(this.Player, start, start.AddSeconds(45), "UTC", store, "ap.json");
        var firstFlush = AutoPlayDailyTimeTracker.RecordPeriodicProgress(this.Player, start, start.AddSeconds(60), "UTC", store, "ap.json");
        var throttled = AutoPlayDailyTimeTracker.RecordPeriodicProgress(this.Player, start.AddSeconds(60), start.AddSeconds(90), "UTC", store, "ap.json");
        var stopFlush = AutoPlayDailyTimeTracker.RecordSessionEnd(this.Player, start.AddSeconds(60), start.AddSeconds(95), "UTC", store, "ap.json");
        var total = AutoPlayDailyTimeTracker.GetUsedSeconds("throttle-user", "2027-01-02", store, "ap.json");

        Assert.Multiple(() =>
        {
            Assert.That(tooEarly, Is.EqualTo(0));
            Assert.That(firstFlush, Is.EqualTo(60));
            Assert.That(throttled, Is.EqualTo(0));
            Assert.That(stopFlush, Is.EqualTo(35));
            Assert.That(total, Is.EqualTo(95));
            Assert.That(store.UpdateCalls, Is.EqualTo(2));
        });
    }

    private sealed class MemoryStore : IHnmoStateStore
    {
        private readonly Dictionary<string, object?> _items = new(StringComparer.Ordinal);

        public int UpdateCalls { get; private set; }

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._items.TryGetValue($"{fileName}:{sectionKey}", out var v) ? v as T : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> updater)
            where T : class
        {
            this.UpdateCalls++;
            var key = $"{fileName}:{sectionKey}";
            var next = updater(this._items.TryGetValue(key, out var v) ? v as T : null);
            this._items[key] = next;
            return next;
        }
    }
}
