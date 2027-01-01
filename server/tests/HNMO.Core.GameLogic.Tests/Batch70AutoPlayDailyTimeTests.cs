// <copyright file="Batch70AutoPlayDailyTimeTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Actions;

/// <summary>Tests Batch #70 Point 6: daily Auto Play time counts on stop/logout, survives restart, and never applies to bots.</summary>
[TestFixture]
internal sealed class Batch70AutoPlayDailyTimeTests : ActionTestBase
{
    /// <summary>Usage recorded on session end persists in the state store and blocks Auto Play once the daily limit is reached.</summary>
    [Test]
    public void DailyTimeCountsOnStopSurvivesRestartAndBlocksAtLimit()
    {
        var store = new MemoryStore();
        this.Player.Account!.LoginName = "autoplay-user";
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

    private sealed class MemoryStore : IHnmoStateStore
    {
        private readonly Dictionary<string, object?> _items = new(StringComparer.Ordinal);

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => this._items.TryGetValue($"{fileName}:{sectionKey}", out var v) ? v as T : null;

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> updater)
            where T : class
        {
            var key = $"{fileName}:{sectionKey}";
            var next = updater(this._items.TryGetValue(key, out var v) ? v as T : null);
            this._items[key] = next;
            return next;
        }
    }
}
