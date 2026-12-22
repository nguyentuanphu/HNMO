// <copyright file="StateMachineTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Threading;

/// <summary>
/// Tests events, nesting and locking of transitions.
/// </summary>
[TestFixture]
internal class StateMachineTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Test]
    public async Task EventsTellBothStatesAsync()
    {
        var machine = new StateMachine(PlayerState.EnteredWorld);
        var events = new List<string>();
        machine.StateChanging += (_, e) => events.Add($"{e.Current} to {e.Next}, now {machine.CurrentState}");
        machine.StateChanged += (_, e) => events.Add($"{e.Previous} to {e.Current}, now {machine.CurrentState}");

        await machine.TryAdvanceToAsync(PlayerState.Finished).ConfigureAwait(false);
        Assert.That(events, Is.Empty, "A transition which isn't allowed raises nothing");

        await machine.TryAdvanceToAsync(PlayerState.Dead).ConfigureAwait(false);
        Assert.That(events, Is.EqualTo(new[] { "EnteredWorld to Dead, now EnteredWorld", "EnteredWorld to Dead, now Dead" }));
    }

    [Test]
    public async Task HandlerCanCancelAsync()
    {
        var machine = new StateMachine(PlayerState.EnteredWorld);
        var changed = false;
        machine.StateChanging += (_, e) => e.Cancel = e.Next == PlayerState.TradeRequested;
        machine.StateChanged += (_, _) => changed = true;

        Assert.That(await machine.TryAdvanceToAsync(PlayerState.TradeRequested).ConfigureAwait(false), Is.False);
        Assert.That(machine.CurrentState, Is.SameAs(PlayerState.EnteredWorld));
        Assert.That(changed, Is.False);
        Assert.That(await machine.TryAdvanceToAsync(PlayerState.Dead).ConfigureAwait(false), Is.True);
    }

    [Test]
    public async Task HandlerCanStartAnotherTransitionAsync()
    {
        var machine = new StateMachine(PlayerState.TradeOpened);
        bool? nested = null;
        machine.StateChanging += (_, e) =>
        {
            if (e.Next == PlayerState.Dead)
            {
                nested = machine.TryAdvanceToAsync(PlayerState.EnteredWorld).AsTask().Wait(Timeout);
            }
        };

        var result = await machine.TryAdvanceToAsync(PlayerState.Dead).AsTask().WaitAsync(Timeout).ConfigureAwait(false);

        Assert.That(nested, Is.True, "The nested transition must not wait for the outer one");
        Assert.That(result, Is.True);
        Assert.That(machine.CurrentState, Is.SameAs(PlayerState.Dead));
    }

    [Test]
    public async Task FailingHandlerDoesNotLockTheMachineAsync()
    {
        var machine = new StateMachine(PlayerState.EnteredWorld);
        machine.StateChanging += (_, e) => _ = e.Next == PlayerState.Dead ? throw new InvalidOperationException() : 0;

        Assert.That(async () => await machine.TryAdvanceToAsync(PlayerState.Dead).ConfigureAwait(false), Throws.InvalidOperationException);
        Assert.That(await machine.TryAdvanceToAsync(PlayerState.ChangingMap).AsTask().WaitAsync(Timeout).ConfigureAwait(false), Is.True);
    }

    [Test]
    public async Task OnlyOneOfManyCallersWinsAsync()
    {
        for (var round = 0; round < 100; round++)
        {
            var machine = new StateMachine(PlayerState.EnteredWorld);
            var inside = 0;
            var overlapped = false;
            machine.StateChanging += (_, _) =>
            {
                overlapped |= Interlocked.Increment(ref inside) > 1;
                Thread.SpinWait(200);
                Interlocked.Decrement(ref inside);
            };
            var callers = Enumerable.Range(0, 16).Select(_ => Task.Run(async () => await machine.TryAdvanceToAsync(PlayerState.Dead).ConfigureAwait(false)));
            var results = await Task.WhenAll(callers).WaitAsync(Timeout).ConfigureAwait(false);

            Assert.That(results.Count(won => won), Is.EqualTo(1));
            Assert.That(overlapped, Is.False);
        }
    }

    /// <summary>A task which a handler leaves behind has to wait for its turn like everybody else.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task TaskOfAnOldTransitionWaitsForTheNextOneAsync()
    {
        var machine = new StateMachine(PlayerState.EnteredWorld);
        using var nextIsRunning = new ManualResetEventSlim();
        using var nextMayEnd = new ManualResetEventSlim();
        Task<bool>? leftBehind = null;
        machine.StateChanged += (_, e) =>
        {
            if (e.Current == PlayerState.TradeRequested)
            {
                leftBehind = Task.Run(async () =>
                {
                    nextIsRunning.Wait(Timeout);
                    return await machine.TryAdvanceToAsync(PlayerState.Disconnected).ConfigureAwait(false);
                });
            }
            else if (e.Current == PlayerState.EnteredWorld)
            {
                nextIsRunning.Set();
                nextMayEnd.Wait(Timeout);
            }
        };

        await machine.TryAdvanceToAsync(PlayerState.TradeRequested).ConfigureAwait(false);
        var next = Task.Run(async () => await machine.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false));
        nextIsRunning.Wait(Timeout);
        await Task.Delay(100).ConfigureAwait(false);
        Assert.That(leftBehind!.IsCompleted, Is.False);

        nextMayEnd.Set();
        Assert.That(await next.WaitAsync(Timeout).ConfigureAwait(false), Is.True);
        Assert.That(await leftBehind.WaitAsync(Timeout).ConfigureAwait(false), Is.True);
        Assert.That(machine.CurrentState, Is.SameAs(PlayerState.Disconnected));
    }
}
