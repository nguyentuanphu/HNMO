// <copyright file="AsyncDispatchHelpers.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.PlugIns
{
    using System;
    using System.Collections.Generic;
    using System.Runtime.ExceptionServices;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// Represents an asynchronous event handler returning a <see cref="ValueTask"/>.
    /// </summary>
    /// <returns>A <see cref="ValueTask"/> representing handler completion.</returns>
    public delegate ValueTask AsyncEventHandler();

    /// <summary>
    /// Represents an asynchronous event handler with an argument returning a <see cref="ValueTask"/>.
    /// </summary>
    /// <typeparam name="T">The event argument type.</typeparam>
    /// <param name="eventArgs">The event argument.</param>
    /// <returns>A <see cref="ValueTask"/> representing handler completion.</returns>
    public delegate ValueTask AsyncEventHandler<in T>(T eventArgs);

    /// <summary>
    /// Sequential, fault-collecting invocation helpers for asynchronous event delegates.
    /// </summary>
    public static class EventExtensions
    {
        /// <summary>
        /// Invokes every subscriber sequentially, awaiting each before starting the next.
        /// Single exceptions are rethrown preserving their original stack trace; multiple exceptions
        /// are combined into an <see cref="AggregateException"/>.
        /// </summary>
        /// <param name="handler">The multicast or single-target handler.</param>
        /// <returns>A <see cref="ValueTask"/> representing completion of all subscribers.</returns>
        public static ValueTask SafeInvokeAsync(this AsyncEventHandler? handler)
        {
            return handler switch
            {
                null => default,
                { HasSingleTarget: true } soloCallback => soloCallback.Invoke(),
                var chain => RunSequentialNoArgChainAsync(chain.GetInvocationList()),
            };
        }

        /// <summary>
        /// Invokes every subscriber sequentially with <paramref name="eventArgs"/>, awaiting each before starting the next.
        /// Single exceptions are rethrown preserving their original stack trace; multiple exceptions
        /// are combined into an <see cref="AggregateException"/>.
        /// </summary>
        /// <typeparam name="T">The event argument type.</typeparam>
        /// <param name="handler">The multicast or single-target handler.</param>
        /// <param name="eventArgs">The event argument passed to each subscriber.</param>
        /// <returns>A <see cref="ValueTask"/> representing completion of all subscribers.</returns>
        public static ValueTask SafeInvokeAsync<T>(this AsyncEventHandler<T>? handler, T eventArgs)
        {
            return handler switch
            {
                null => default,
                { HasSingleTarget: true } soloCallback => soloCallback.Invoke(eventArgs),
                var chain => RunSequentialPayloadChainAsync(chain.GetInvocationList(), eventArgs),
            };
        }

        private static async ValueTask RunSequentialNoArgChainAsync(Delegate[] subscribers)
        {
            var faultAccumulator = default(SubscriberFaultLedger);
            var cursor = 0;
            while (cursor < subscribers.Length)
            {
                var stepCallback = (AsyncEventHandler)subscribers[cursor++];
                try
                {
                    var pendingStep = stepCallback.Invoke();
                    if (!pendingStep.IsCompletedSuccessfully)
                    {
                        await pendingStep.ConfigureAwait(false);
                    }
                }
                catch (Exception stepFailure)
                {
                    faultAccumulator.Record(stepFailure);
                }
            }

            faultAccumulator.RethrowIfFaulted();
        }

        private static async ValueTask RunSequentialPayloadChainAsync<T>(Delegate[] subscribers, T payload)
        {
            var faultAccumulator = default(SubscriberFaultLedger);
            var cursor = 0;
            while (cursor < subscribers.Length)
            {
                var stepCallback = (AsyncEventHandler<T>)subscribers[cursor++];
                try
                {
                    var pendingStep = stepCallback.Invoke(payload);
                    if (!pendingStep.IsCompletedSuccessfully)
                    {
                        await pendingStep.ConfigureAwait(false);
                    }
                }
                catch (Exception stepFailure)
                {
                    faultAccumulator.Record(stepFailure);
                }
            }

            faultAccumulator.RethrowIfFaulted();
        }

        private struct SubscriberFaultLedger
        {
            private Exception? _primaryFault;
            private List<Exception>? _collectedFaults;

            public void Record(Exception capturedFault)
            {
                if (this._primaryFault is null)
                {
                    this._primaryFault = capturedFault;
                    return;
                }

                this._collectedFaults ??= new List<Exception>(capacity: 4) { this._primaryFault };
                this._collectedFaults.Add(capturedFault);
            }

            public readonly void RethrowIfFaulted()
            {
                if (this._collectedFaults is { } multipleFaults)
                {
                    throw new AggregateException(multipleFaults);
                }

                if (this._primaryFault is { } singleFault)
                {
                    ExceptionDispatchInfo.Throw(singleFault);
                }
            }
        }
    }

    /// <summary>
    /// Helpers for acquiring disposable async semaphore leases.
    /// </summary>
    public static class AsyncLockExtensions
    {
        /// <summary>
        /// Asynchronously waits on <paramref name="semaphore"/> and returns a lease that releases it on disposal.
        /// </summary>
        /// <param name="semaphore">The semaphore to acquire.</param>
        /// <param name="cancellationToken">An optional cancellation token.</param>
        /// <returns>An <see cref="IDisposable"/> lease releasing the semaphore once.</returns>
        public static ValueTask<IDisposable> LockAsync(this SemaphoreSlim semaphore, CancellationToken cancellationToken = default)
        {
            var targetGate = semaphore ?? throw new ArgumentNullException(nameof(semaphore));
            return IssueSemaphoreLeaseAsync(targetGate, cancellationToken);
        }

        private static async ValueTask<IDisposable> IssueSemaphoreLeaseAsync(SemaphoreSlim targetGate, CancellationToken cancellationToken)
        {
            await targetGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            return new GateLeaseTicket(targetGate);
        }

        private sealed class GateLeaseTicket : IDisposable
        {
            private SemaphoreSlim? _heldGate;

            public GateLeaseTicket(SemaphoreSlim heldGate)
            {
                this._heldGate = heldGate;
            }

            public void Dispose()
            {
                var gateToRelease = Interlocked.Exchange(ref this._heldGate, value: null);
                gateToRelease?.Release(releaseCount: 1);
            }
        }
    }
}
