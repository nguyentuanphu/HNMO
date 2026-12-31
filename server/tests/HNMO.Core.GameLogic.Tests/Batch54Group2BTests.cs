// <copyright file="Batch54Group2BTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Reflection;
using HNMO.GameLogic.Seasons;
using HNMO.GameLogic.Tests.Players;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;

/// <summary>Deterministic tests for Batch #54 Group 2B (Item 12).</summary>
[TestFixture]
[NonParallelizable]
internal sealed class Batch54Group2BTests
{
    /// <summary>Resets global guard state before each test.</summary>
    [SetUp]
    public void SetUp() => PendingCoinSaveGuard.ClearAll();

    /// <summary>Resets global guard state after each test.</summary>
    [TearDown]
    public void TearDown() => PendingCoinSaveGuard.ClearAll();

    /// <summary>Item 12: Repeated consecutive conflicts stop saves, disconnect the player, and log clearly to the host; a success resets the count.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Item12_RepeatedConflictsStopSavesLogAndDisconnectPlayerAsync()
    {
        var logger = new CapturingLogger();
        var world = new PlayerWorld();
        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            var disconnectCalls = 0;
            using var persistence = new PlayerPersistence(player.PersistenceContext, logger);
            SetProp(persistence, "Store", new Func<ValueTask<bool?>>(() => throw new PersistenceConflictException("row version conflict")));
            SetProp(persistence, "RepeatedConflictOutcome", new Action(() => disconnectCalls++));

            // Two conflicts keep saves enabled; a subsequent success resets the counter.
            Assert.That(await InvokeTrySaveAsync(persistence).ConfigureAwait(false), Is.False);
            Assert.That(await InvokeTrySaveAsync(persistence).ConfigureAwait(false), Is.False);
            Assert.That((persistence.SavesDisabled, disconnectCalls), Is.EqualTo((false, 0)));

            SetProp(persistence, "Store", new Func<ValueTask<bool?>>(() => ValueTask.FromResult<bool?>(true)));
            Assert.That(await InvokeTrySaveAsync(persistence).ConfigureAwait(false), Is.True);

            // Three consecutive conflicts stop saves, notify/disconnect, and log loudly.
            var storeCalls = 0;
            SetProp(persistence, "Store", new Func<ValueTask<bool?>>(() =>
            {
                storeCalls++;
                throw new PersistenceConflictException("row version conflict");
            }));

            Assert.That(await InvokeTrySaveAsync(persistence).ConfigureAwait(false), Is.False);
            Assert.That(await InvokeTrySaveAsync(persistence).ConfigureAwait(false), Is.False);
            Assert.That((persistence.SavesDisabled, disconnectCalls), Is.EqualTo((false, 0)));

            Assert.That(await InvokeTrySaveAsync(persistence).ConfigureAwait(false), Is.False);
            Assert.Multiple(() =>
            {
                Assert.That(persistence.SavesDisabled, Is.True);
                Assert.That(disconnectCalls, Is.EqualTo(1));
                Assert.That(storeCalls, Is.EqualTo(3));
                Assert.That(logger.Entries.Any(e => e.Level == LogLevel.Error && e.Message.Contains("3 consecutive persistence conflicts", StringComparison.Ordinal)), Is.True);
            });

            // Further saves must not hit the store once blocked.
            Assert.That(await InvokeTrySaveAsync(persistence).ConfigureAwait(false), Is.False);
            Assert.That(storeCalls, Is.EqualTo(3));
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Item 12: Player's RepeatedConflictOutcome disconnects without recording an unknown-save relogin lockout.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Item12_PlayerRepeatedConflictOutcomeDoesNotAddPendingGuardLockoutAsync()
    {
        var world = new PlayerWorld();
        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        player.Account!.LoginName = "conflict54";
        try
        {
            var persistence = (PlayerPersistence)typeof(Player).GetField("_persistence", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(player)!;
            var callback = (Action?)typeof(PlayerPersistence).GetProperty("RepeatedConflictOutcome", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(persistence);
            Assert.That(callback, Is.Not.Null);
            callback!.Invoke();

            var deadline = DateTime.UtcNow.AddSeconds(2);
            while (!player.SavesDisabled && DateTime.UtcNow < deadline)
            {
                await Task.Delay(10).ConfigureAwait(false);
            }

            Assert.That(player.SavesDisabled, Is.True);
            Assert.That(PendingCoinSaveGuard.TryGetRemainingWait("conflict54", world.Clock.UtcNow, out _), Is.False);
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static void SetProp(object target, string name, object? value)
        => target.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);

    private static ValueTask<bool?> InvokeTrySaveAsync(PlayerPersistence persistence)
        => (ValueTask<bool?>)typeof(PlayerPersistence).GetMethod("TrySaveAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(persistence, [false])!;

    private sealed class CapturingLogger : ILogger
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => this.Entries.Add((logLevel, formatter(state, exception)));
    }
}
