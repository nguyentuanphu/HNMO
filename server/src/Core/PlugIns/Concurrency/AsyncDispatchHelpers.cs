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
    /// Sequential, exception-aggregating invocation helpers for asynchronous event delegates.
    /// </summary>
    public static class EventExtensions
    {
        /// <summary>
        /// Invokes every subscriber sequentially, awaiting each before starting the next.
        /// Single exceptions are rethrown preserving their original stack trace; multiple exceptions
        /// are wrapped in an <see cref="AggregateException"/>.
        /// </summary>
        /// <param name="handler">The multicast or single-target handler.</param>
        /// <returns>A <see cref="ValueTask"/> representing completion of all subscribers.</returns>
        public static ValueTask SafeInvokeAsync(this AsyncEventHandler? handler)
        {
            if (handler is null)
            {
                return ValueTask.CompletedTask;
            }

            if (handler.HasSingleTarget)
            {
                return handler();
            }

            return InvokeMulticastAsync(handler);
        }

        /// <summary>
        /// Invokes every subscriber sequentially with <paramref name="eventArgs"/>, awaiting each before starting the next.
        /// Single exceptions are rethrown preserving their original stack trace; multiple exceptions
        /// are wrapped in an <see cref="AggregateException"/>.
        /// </summary>
        /// <typeparam name="T">The event argument type.</typeparam>
        /// <param name="handler">The multicast or single-target handler.</param>
        /// <param name="eventArgs">The event argument passed to each subscriber.</param>
        /// <returns>A <see cref="ValueTask"/> representing completion of all subscribers.</returns>
        public static ValueTask SafeInvokeAsync<T>(this AsyncEventHandler<T>? handler, T eventArgs)
        {
            if (handler is null)
            {
                return ValueTask.CompletedTask;
            }

            if (handler.HasSingleTarget)
            {
                return handler(eventArgs);
            }

            return InvokeMulticastAsync(handler, eventArgs);
        }

        private static async ValueTask InvokeMulticastAsync(AsyncEventHandler handler)
        {
            List<Exception>? exceptions = null;
            foreach (var entry in handler.GetInvocationList())
            {
                try
                {
                    await ((AsyncEventHandler)entry)().ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    exceptions ??= new List<Exception>();
                    exceptions.Add(ex);
                }
            }

            ThrowIfAny(exceptions);
        }

        private static async ValueTask InvokeMulticastAsync<T>(AsyncEventHandler<T> handler, T eventArgs)
        {
            List<Exception>? exceptions = null;
            foreach (var entry in handler.GetInvocationList())
            {
                try
                {
                    await ((AsyncEventHandler<T>)entry)(eventArgs).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    exceptions ??= new List<Exception>();
                    exceptions.Add(ex);
                }
            }

            ThrowIfAny(exceptions);
        }

        private static void ThrowIfAny(List<Exception>? exceptions)
        {
            if (exceptions is null || exceptions.Count == 0)
            {
                return;
            }

            if (exceptions.Count == 1)
            {
                ExceptionDispatchInfo.Capture(exceptions[0]).Throw();
            }

            throw new AggregateException(exceptions);
        }
    }

    /// <summary>
    /// Helpers for acquiring disposable async lock scopes.
    /// </summary>
    public static class AsyncLockExtensions
    {
        /// <summary>
        /// Asynchronously waits on <paramref name="semaphore"/> and returns a scope that releases it on disposal.
        /// </summary>
        /// <param name="semaphore">The semaphore to acquire.</param>
        /// <param name="cancellationToken">An optional cancellation token.</param>
        /// <returns>An <see cref="IDisposable"/> lease releasing the semaphore once.</returns>
        public static async ValueTask<IDisposable> LockAsync(this SemaphoreSlim semaphore, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(semaphore);
            await semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
            return new SemaphoreReleaser(semaphore);
        }

        private sealed class SemaphoreReleaser : IDisposable
        {
            private SemaphoreSlim? _semaphore;

            public SemaphoreReleaser(SemaphoreSlim semaphore)
            {
                this._semaphore = semaphore;
            }

            public void Dispose()
            {
                Interlocked.Exchange(ref this._semaphore, null)?.Release();
            }
        }
    }
}
