// <copyright file="AccountSlotLock.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Character;

using System.Threading;

/// <summary>
/// Ref-counted per-account asynchronous lock serializing character-slot assignment
/// and removing each entry as soon as the last holder releases it.
/// </summary>
public static class AccountSlotLock
{
    private static readonly Lock Gate = new();
    private static readonly Dictionary<string, Entry> Entries = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets or sets an optional database-level advisory lock factory (for example, PostgreSQL <c>pg_advisory_xact_lock</c>) acquired around character-slot assignment.</summary>
    public static Func<string, CancellationToken, ValueTask<IAsyncDisposable>>? DatabaseLockFactory { get; set; }

    /// <summary>Gets or sets an optional fresh database reader returning currently used slot indices for an account ID.</summary>
    public static Func<Guid, CancellationToken, ValueTask<IReadOnlyCollection<byte>?>>? FreshSlotsReader { get; set; }

    /// <summary>Gets the count of currently tracked account lock entries (0 when idle).</summary>
    public static int ActiveLockCount
    {
        get
        {
            lock (Gate)
            {
                return Entries.Count;
            }
        }
    }

    /// <summary>Acquires the per-account slot lock and returns a handle that releases and prunes the entry on disposal.</summary>
    /// <param name="accountKey">The account key.</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    /// <returns>An <see cref="IAsyncDisposable"/> lease releasing the lock.</returns>
    public static async ValueTask<IDisposable> AcquireAsync(string accountKey, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountKey);
        var key = accountKey.Trim();
        Entry entry;
        lock (Gate)
        {
            if (!Entries.TryGetValue(key, out entry!))
            {
                entry = new Entry();
                Entries[key] = entry;
            }

            entry.RefCount++;
        }

        try
        {
            await entry.Semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
            return new Lease(key, entry);
        }
        catch
        {
            ReleaseEntry(key, entry, releaseSemaphore: false);
            throw;
        }
    }

    private static void ReleaseEntry(string key, Entry entry, bool releaseSemaphore)
    {
        if (releaseSemaphore)
        {
            entry.Semaphore.Release();
        }

        lock (Gate)
        {
            entry.RefCount--;
            if (entry.RefCount == 0 && Entries.TryGetValue(key, out var current) && ReferenceEquals(current, entry))
            {
                Entries.Remove(key);
                entry.Semaphore.Dispose();
            }
        }
    }

    private sealed class Entry
    {
        public SemaphoreSlim Semaphore { get; } = new(1, 1);

        public int RefCount { get; set; }
    }

    private sealed class Lease(string key, Entry entry) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref this._disposed, 1) == 0)
            {
                ReleaseEntry(key, entry, releaseSemaphore: true);
            }
        }
    }
}
