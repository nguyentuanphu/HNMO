// <copyright file="Batch28IndeterminateSaveTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Reflection;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Players;
using HNMO.Persistence;

/// <summary>Regression tests verifying indeterminate save outcomes immediately block further saves and trigger disconnect.</summary>
[TestFixture]
internal sealed class Batch28IndeterminateSaveTests
{
    /// <summary>An exception after save has begun disables further saves, fires disconnect hook, and makes subsequent SaveProgressAsync calls no-ops.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task IndeterminateSaveExceptionDisablesSavesAndFiresDisconnectAsync()
    {
        var world = new PlayerWorld();
        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            var persistence = GetPersistence(player);
            var storeCalls = 0;
            var disconnected = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            SetProp(persistence, "UnknownSaveOutcome", new Action(() => disconnected.TrySetResult(true)));
            SetProp(persistence, "Store", new Func<ValueTask<bool?>>(() =>
            {
                storeCalls++;
                throw new InvalidOperationException("Connection lost after commit.");
            }));

            var first = await InvokeTrySaveAsync(persistence).ConfigureAwait(false);
            var second = await player.SaveProgressAsync().ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(first, Is.Null, "Indeterminate error after save began must return null.");
                Assert.That(player.SavesDisabled, Is.True, "Saves must be disabled immediately on indeterminate outcome.");
                Assert.That(second, Is.False, "Subsequent SaveProgressAsync must be refused.");
                Assert.That(storeCalls, Is.EqualTo(1), "DB save must never run a second time after an indeterminate outcome.");
                Assert.That(disconnected.Task.IsCompleted, Is.True, "Disconnect hook must fire on indeterminate save outcome.");
            });
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Store returning null directly disables further saves and fires disconnect hook without retrying.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task StoreReturningNullDisablesSavesAndFiresDisconnectAsync()
    {
        var world = new PlayerWorld();
        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            var persistence = GetPersistence(player);
            var storeCalls = 0;
            var disconnectCalls = 0;
            SetProp(persistence, "UnknownSaveOutcome", new Action(() => disconnectCalls++));
            SetProp(persistence, "Store", new Func<ValueTask<bool?>>(() =>
            {
                storeCalls++;
                return ValueTask.FromResult<bool?>(null);
            }));

            Assert.That(await InvokeTrySaveAsync(persistence).ConfigureAwait(false), Is.Null);
            Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.False);

            Assert.Multiple(() =>
            {
                Assert.That(player.SavesDisabled, Is.True);
                Assert.That(storeCalls, Is.EqualTo(1));
                Assert.That(disconnectCalls, Is.EqualTo(1));
            });
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>PeriodicSaveProgressPlugIn firing after an indeterminate save does not issue a second DB save.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PeriodicSaveDoesNotResaveAfterIndeterminateOutcomeAsync()
    {
        var world = new PlayerWorld();
        var (player, _) = await world.EnterAsync().ConfigureAwait(false);
        try
        {
            var persistence = GetPersistence(player);
            var storeCalls = 0;
            SetProp(persistence, "UnknownSaveOutcome", new Action(() => { }));
            SetProp(persistence, "Store", new Func<ValueTask<bool?>>(() =>
            {
                storeCalls++;
                throw new InvalidOperationException("Response lost after commit.");
            }));

            var plugin = new PeriodicSaveProgressPlugIn
            {
                Configuration = new PeriodicSaveProgressPlugInConfiguration { Interval = TimeSpan.FromSeconds(1) },
            };

            // Initialize timer and advance past interval.
            await plugin.UpdatePlayerAsync(player).ConfigureAwait(false);
            world.Clock.Advance(2000);
            await plugin.UpdatePlayerAsync(player).ConfigureAwait(false);

            // Second periodic tick must NOT invoke store again.
            world.Clock.Advance(2000);
            await plugin.UpdatePlayerAsync(player).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(player.SavesDisabled, Is.True);
                Assert.That(storeCalls, Is.EqualTo(1), "PeriodicSaveProgressPlugIn must not issue a second save after indeterminate commit.");
            });
        }
        finally
        {
            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Atomic pair save throwing an indeterminate exception disables saves and triggers disconnect on both players.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PairSaveIndeterminateExceptionBlocksBothPlayersAsync()
    {
        var world = new PlayerWorld();
        var charA = world.Character(100, 100);
        charA.Name = "PairA";
        var charB = world.Character(101, 100);
        charB.Name = "PairB";
        var (playerA, _) = await world.EnterAsync(charA).ConfigureAwait(false);
        var (playerB, _) = await world.EnterAsync(charB).ConfigureAwait(false);
        try
        {
            var pA = GetPersistence(playerA);
            var pB = GetPersistence(playerB);
            var discA = 0;
            var discB = 0;
            SetProp(pA, "UnknownSaveOutcome", new Action(() => discA++));
            SetProp(pB, "UnknownSaveOutcome", new Action(() => discB++));
            SetProp(pA, "IsTemporary", false);
            SetProp(pB, "IsTemporary", false);
            var ctxA = (IPlayerContext)GetProp(pA, "Context")!;
            SetProp(pA, "Context", ThrowingPairProxy.Wrap(ctxA));

            var tryPair = typeof(PlayerPersistence).GetMethod("TrySavePairAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var result = await ((ValueTask<TradeSaveResult>)tryPair.Invoke(pA, [pB])!).ConfigureAwait(false);
            Assert.Multiple(() =>
            {
                Assert.That(result, Is.EqualTo(TradeSaveResult.Unknown));
                Assert.That(pA.SavesDisabled, Is.True);
                Assert.That(pB.SavesDisabled, Is.True);
                Assert.That(discA, Is.EqualTo(1));
                Assert.That(discB, Is.EqualTo(1));
            });
        }
        finally
        {
            await playerB.DisposeAsync().ConfigureAwait(false);
            await playerA.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static PlayerPersistence GetPersistence(Player player)
        => (PlayerPersistence)typeof(Player).GetField("_persistence", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(player)!;

    private static object? GetProp(PlayerPersistence persistence, string name)
        => typeof(PlayerPersistence).GetProperty(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!.GetValue(persistence);

    private static void SetProp(PlayerPersistence persistence, string name, object? value)
        => typeof(PlayerPersistence).GetProperty(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!.SetValue(persistence, value);

    private static ValueTask<bool?> InvokeTrySaveAsync(PlayerPersistence persistence)
    {
        var method = typeof(PlayerPersistence).GetMethod("TrySaveAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        return (ValueTask<bool?>)method.Invoke(persistence, [false])!;
    }

    private class ThrowingPairProxy : DispatchProxy
    {
        private IPlayerContext _inner = null!;

        public static IPlayerContext Wrap(IPlayerContext inner)
        {
            var proxy = Create<IPlayerContext, ThrowingPairProxy>();
            ((ThrowingPairProxy)(object)proxy)._inner = inner;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == nameof(IContext.SavePairAtomicallyAsync))
            {
                throw new InvalidOperationException("Connection dropped during commit.");
            }

            return targetMethod!.Invoke(this._inner, args);
        }
    }
}
