// <copyright file="Batch72Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.GameLogic.Administration;
using HNMO.GameLogic.EventBag;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Actions;
using Microsoft.Extensions.Logging;

/// <summary>Tests all four Batch #72 items.</summary>
[TestFixture]
internal sealed class Batch72Tests : ActionTestBase
{
    /// <summary>Batch 72 #1: unreadable EventBag switches log once at startup, keep defaults, and refuse to overwrite the unreadable file.</summary>
    [Test]
    public void EventBagLogsStartupReadFailureOnceAndRefusesToOverwrite()
    {
        var store = new ThrowingReadStore();
        var logger = new ListLogger();

        var service = new EventBagService(store, logger: logger);
        var saved = service.SaveConfiguration();

        Assert.Multiple(() =>
        {
            Assert.That(service.ConfigurationReadFailed, Is.True);
            Assert.That(service.Configuration.Enabled, Is.False);
            Assert.That(service.Configuration.RestrictToSeasonNine, Is.True);
            Assert.That(saved, Is.False);
            Assert.That(store.UpdateCalls, Is.EqualTo(0));
            Assert.That(logger.Warnings.Count(w => w.Contains("Could not read event bag switches", StringComparison.Ordinal)), Is.EqualTo(1));
        });
    }

    /// <summary>Batch 72 #2: free Auto Play runs still flush daily usage on the 1-minute timer during active play.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task FreeAutoPlayRunStillSavesDailyTimeDuringPlayAsync()
    {
        var store = new MemoryStore();
        var cfg = new MuHelperConfiguration
        {
            Enabled = true,
            PayInterval = TimeSpan.FromMinutes(5),
            MinLevel = 0,
            MaxLevel = 400,
            DailyLimitMinutes = 60,
            TimeZoneId = "UTC",
            CostPerStage = [],
        };
        var start = new DateTime(2027, 1, 2, 12, 0, 0, DateTimeKind.Utc);
        AutoPlayDailyTimeTracker.ClearPeriodicThrottle(this.Player);

        // First flush at 60s writes 60s even with CostPerStage empty (free run).
        var flushed = AutoPlayDailyTimeTracker.RecordPeriodicProgress(
            this.Player,
            start,
            start.AddMinutes(1),
            cfg.TimeZoneId,
            store,
            "ap-free.json");

        var used = AutoPlayDailyTimeTracker.GetUsedSeconds(
            AutoPlayDailyTimeTracker.GetPlayerKey(this.Player),
            "2027-01-02",
            store,
            "ap-free.json");

        Assert.Multiple(() =>
        {
            Assert.That(flushed, Is.EqualTo(60));
            Assert.That(used, Is.EqualTo(60));
        });

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>Batch 72 #3: throttle keys include season and character ID, and logout clears the entry.</summary>
    [Test]
    public void PeriodicThrottleKeyIncludesSeasonAndCharacterAndClearsOnLogout()
    {
        var store = new MemoryStore();
        var start = new DateTime(2027, 1, 2, 13, 0, 0, DateTimeKind.Utc);
        var key = AutoPlayDailyTimeTracker.GetThrottleKey(this.Player);
        AutoPlayDailyTimeTracker.ClearPeriodicThrottle(this.Player);

        Assert.That(key, Does.Contain(this.Player.SelectedCharacter!.Id.ToString("N")));
        Assert.That(AutoPlayDailyTimeTracker.HasPeriodicThrottleEntry(this.Player), Is.False);

        var flushed = AutoPlayDailyTimeTracker.RecordPeriodicProgress(
            this.Player,
            start,
            start.AddMinutes(1),
            "UTC",
            store,
            "ap-key.json");
        Assert.Multiple(() =>
        {
            Assert.That(flushed, Is.EqualTo(60));
            Assert.That(AutoPlayDailyTimeTracker.HasPeriodicThrottleEntry(this.Player), Is.True);
        });

        AutoPlayDailyTimeTracker.ClearPeriodicThrottle(this.Player);
        Assert.That(AutoPlayDailyTimeTracker.HasPeriodicThrottleEntry(this.Player), Is.False);
    }

    /// <summary>Batch 72 #4: planned restart tracker allows only one active countdown at a time and cancels cleanly in the background.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PlannedRestartRunsOneCountdownAndCancelsCleanlyAsync()
    {
        var tracker = new HostRestartTracker();
        Assert.That(tracker.TryBeginPlannedRestart(out var cts1), Is.True);
        Assert.That(tracker.IsRestartPending, Is.True);
        Assert.That(tracker.TryBeginPlannedRestart(out _), Is.False);

        var notices = new List<string>();
        var saved = false;
        var disconnected = false;
        var stopped = false;

        var waitEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var bgTask = HostRestartTracker.ExecutePlannedRestartSafeAsync(
            new PlannedRestartRequest(MinutesUntilRestart: 3, SaveAllPlayers: true, Reason: "Update"),
            "admin",
            () =>
            {
                saved = true;
                return new ValueTask<IReadOnlyList<string>>([]);
            },
            (en, _) =>
            {
                notices.Add(en);
                return default;
            },
            () =>
            {
                disconnected = true;
                return default;
            },
            () =>
            {
                stopped = true;
                return default;
            },
            onRestartCompleted: null,
            activityLog: null,
            delayAsync: async (_, ct) =>
            {
                waitEntered.TrySetResult();
                await Task.Delay(TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
            },
            cts1!.Token).AsTask();

        await waitEntered.Task.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        Assert.That(tracker.CancelPlannedRestart(), Is.True);

        var result = await bgTask.ConfigureAwait(false);
        tracker.EndPlannedRestart(cts1);

        Assert.Multiple(() =>
        {
            Assert.That(result.Cancelled, Is.True);
            Assert.That(saved, Is.False);
            Assert.That(disconnected, Is.False);
            Assert.That(stopped, Is.False);
            Assert.That(notices, Is.Not.Empty);
            Assert.That(tracker.IsRestartPending, Is.False);
        });
    }

    private sealed class ThrowingReadStore : IHnmoStateStore
    {
        public int UpdateCalls { get; private set; }

        public T? Read<T>(string? fileName, string sectionKey)
            where T : class
            => throw new InvalidOperationException("Simulated unreadable state.");

        public T Update<T>(string? fileName, string sectionKey, Func<T?, T> updater)
            where T : class
        {
            this.UpdateCalls++;
            return updater(null);
        }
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

    private sealed class ListLogger : ILogger
    {
        public List<string> Warnings { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Warning)
            {
                this.Warnings.Add(formatter(state, exception));
            }
        }
    }
}
