// <copyright file="AccountLanguagePreferences.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;

/// <summary>
/// Resolves, normalizes, and persists the account's preferred message language across the current
/// session, the season database, and the shared account database without flushing player state.
/// </summary>
public static class AccountLanguagePreferences
{
    /// <summary>
    /// Minimum interval between persisted language writes for the same account.
    /// </summary>
    public static readonly TimeSpan WriteInterval = TimeSpan.FromSeconds(5);

    private static readonly ConditionalWeakTable<IGameContext, AccountLanguageWriteLimiter> Limiters = new();

    /// <summary>
    /// Returns the cultures supported by the game (<c>en</c> and <c>vi</c> only).
    /// </summary>
    /// <returns>The supported <see cref="CultureInfo"/> list.</returns>
    public static IReadOnlyList<CultureInfo> GetSupportedCultures()
        => CultureHelper.GetAvailableCultures<PlayerMessage>()
            .Where(cu => string.Equals(cu.TwoLetterISOLanguageName, "en", StringComparison.OrdinalIgnoreCase)
                || string.Equals(cu.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase))
            .ToArray();

    /// <summary>
    /// Resolves a culture supported by <see cref="PlayerMessage"/> (<c>en</c> or <c>vi</c>) from an explicit ISO code or browser locale
    /// (such as <c>vi</c>, <c>vi-VN</c>, or <c>en-US</c>).
    /// </summary>
    /// <param name="languageIsoCode">The requested ISO language code or locale tag.</param>
    /// <returns>The matching <see cref="CultureInfo"/>, or <c>null</c> when unsupported.</returns>
    public static CultureInfo? ResolveCulture(string? languageIsoCode)
    {
        if (string.IsNullOrWhiteSpace(languageIsoCode))
        {
            return null;
        }

        var trimmed = languageIsoCode.Trim();
        var languages = GetSupportedCultures();
        var exact = languages.FirstOrDefault(cu => string.Equals(cu.Name, trimmed, StringComparison.OrdinalIgnoreCase))
            ?? languages.FirstOrDefault(cu =>
                string.Equals(cu.TwoLetterISOLanguageName, trimmed, StringComparison.OrdinalIgnoreCase)
                || string.Equals(cu.ThreeLetterISOLanguageName, trimmed, StringComparison.OrdinalIgnoreCase));
        if (exact is not null)
        {
            return exact;
        }

        var separator = trimmed.IndexOfAny(['-', '_']);
        if (separator <= 0)
        {
            return null;
        }

        var primary = trimmed[..separator];
        return languages.FirstOrDefault(cu =>
            string.Equals(cu.TwoLetterISOLanguageName, primary, StringComparison.OrdinalIgnoreCase)
            || string.Equals(cu.ThreeLetterISOLanguageName, primary, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Returns the persisted two-letter ISO language code for a supported locale, or <c>null</c>
    /// when none was supplied or recognized.
    /// </summary>
    /// <param name="languageIsoCode">The requested ISO language code or locale tag.</param>
    /// <returns>The two-letter ISO language code (max 3 chars), or <c>null</c>.</returns>
    public static string? NormalizeIsoCode(string? languageIsoCode)
        => ResolveCulture(languageIsoCode)?.TwoLetterISOLanguageName;

    /// <summary>
    /// Applies <paramref name="languageIsoCode"/> to <paramref name="player"/> in memory and persists
    /// only the account language column, coalesced to at most one database write per account every 5 seconds.
    /// </summary>
    /// <param name="player">The target player.</param>
    /// <param name="languageIsoCode">The requested ISO language code or locale tag.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The resolved <see cref="CultureInfo"/>, or <c>null</c> when unsupported.</returns>
    public static ValueTask<CultureInfo?> ApplyAsync(
        Player player,
        string? languageIsoCode,
        CancellationToken cancellationToken = default)
        => ApplyAsync(player, languageIsoCode, TimeProvider.System, cancellationToken);

    /// <summary>
    /// Applies <paramref name="languageIsoCode"/> to <paramref name="player"/> using an explicit <see cref="TimeProvider"/>.
    /// </summary>
    /// <param name="player">The target player.</param>
    /// <param name="languageIsoCode">The requested ISO language code or locale tag.</param>
    /// <param name="timeProvider">The clock used for coalescing and trailing flushes.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The resolved <see cref="CultureInfo"/>, or <c>null</c> when unsupported.</returns>
    public static async ValueTask<CultureInfo?> ApplyAsync(
        Player player,
        string? languageIsoCode,
        TimeProvider timeProvider,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (ResolveCulture(languageIsoCode) is not { } requestedCulture)
        {
            return null;
        }

        player.Culture = requestedCulture;
        var iso = requestedCulture.TwoLetterISOLanguageName;
        if (player.Account is not { } account)
        {
            return requestedCulture;
        }

        var unchanged = string.Equals(account.LanguageIsoCode, iso, StringComparison.OrdinalIgnoreCase);
        account.LanguageIsoCode = iso;
        if (string.IsNullOrWhiteSpace(account.LoginName))
        {
            return requestedCulture;
        }

        var limiter = Limiters.GetValue(player.GameContext, gc => new AccountLanguageWriteLimiter(gc, timeProvider));
        if (unchanged && !limiter.HasPendingWrite(account.LoginName))
        {
            return requestedCulture;
        }

        await limiter.EnqueueOrWriteAsync(
            SharedAccountStore.Current,
            player.Logger,
            account.LoginName,
            iso,
            cancellationToken).ConfigureAwait(false);

        return requestedCulture;
    }

    /// <summary>
    /// Flushes any pending coalesced language updates for <paramref name="gameContext"/> immediately.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A value task representing the flush operation.</returns>
    public static async ValueTask FlushPendingAsync(IGameContext gameContext, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(gameContext);
        if (Limiters.TryGetValue(gameContext, out var limiter))
        {
            await limiter.FlushAllPendingAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Flushes any pending language updates for <paramref name="gameContext"/> and releases scheduler resources.
    /// </summary>
    /// <param name="gameContext">The shutting-down game context.</param>
    /// <returns>A value task representing the cleanup.</returns>
    public static async ValueTask FlushAndDisposeAsync(IGameContext gameContext)
    {
        ArgumentNullException.ThrowIfNull(gameContext);
        if (Limiters.TryGetValue(gameContext, out var limiter))
        {
            Limiters.Remove(gameContext);
            await limiter.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Synchronously flushes any pending language updates for <paramref name="gameContext"/> and releases scheduler resources.
    /// </summary>
    /// <param name="gameContext">The shutting-down game context.</param>
    public static void FlushAndDisposeSynchronously(IGameContext gameContext)
    {
        ArgumentNullException.ThrowIfNull(gameContext);
        if (!Limiters.TryGetValue(gameContext, out var limiter))
        {
            return;
        }

        Limiters.Remove(gameContext);
        try
        {
            Task.Run(() => limiter.DisposeAsync().AsTask()).GetAwaiter().GetResult();
        }
        catch (Exception)
        {
            // Best-effort cleanup during synchronous context disposal.
        }
    }

    private static async ValueTask PersistLanguageColumnAsync(
        IGameContext? gameContext,
        ISharedAccountStore? sharedStore,
        ILogger? logger,
        string loginName,
        string iso,
        CancellationToken cancellationToken)
    {
        if (gameContext?.PersistenceContextProvider is { } localProvider)
        {
            try
            {
                using var localContext = localProvider.CreateNewPlayerContext(gameContext.Configuration);
                await localContext.SetAccountLanguageAsync(loginName, iso, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger?.LogWarning(ex, "Could not update local LanguageIsoCode {Iso} for account {Account}.", iso, loginName);
            }
        }

        if (sharedStore is not null)
        {
            try
            {
                var updated = await sharedStore.SetAccountLanguageAsync(loginName, iso, cancellationToken).ConfigureAwait(false);
                if (!updated && gameContext is not null && sharedStore is IPersistenceContextProvider sharedProvider)
                {
                    using var sharedContext = sharedProvider.CreateNewPlayerContext(gameContext.Configuration);
                    await sharedContext.SetAccountLanguageAsync(loginName, iso, cancellationToken).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger?.LogWarning(ex, "Could not sync shared LanguageIsoCode {Iso} for account {Account}.", iso, loginName);
            }
        }
    }

    private sealed class AccountLanguageWriteLimiter(IGameContext gameContext, TimeProvider timeProvider) : IAsyncDisposable
    {
        private readonly WeakReference<IGameContext> _gameContextRef = new(gameContext);
        private readonly TimeProvider _timeProvider = timeProvider;
        private readonly ConcurrentDictionary<string, AccountWriteEntry> _entries = new(StringComparer.OrdinalIgnoreCase);
        private readonly CancellationTokenSource _shutdownCts = new();
        private volatile bool _disposed;

        public bool HasPendingWrite(string loginName)
        {
            if (this._disposed || !this._entries.TryGetValue(loginName.Trim(), out var entry))
            {
                return false;
            }

            lock (entry.Sync)
            {
                return entry.HasPending;
            }
        }

        public async ValueTask EnqueueOrWriteAsync(
            ISharedAccountStore? sharedStore,
            ILogger? logger,
            string loginName,
            string iso,
            CancellationToken cancellationToken)
        {
            if (this._disposed)
            {
                return;
            }

            var key = loginName.Trim();
            var entry = this._entries.GetOrAdd(key, static _ => new AccountWriteEntry());
            bool runImmediate;

            lock (entry.Sync)
            {
                if (this._disposed || entry.ShuttingDown)
                {
                    return;
                }

                entry.LoginName = loginName;
                entry.SharedStore = sharedStore;
                entry.Logger = logger;

                var elapsed = entry.HasWrittenOnce
                    ? this._timeProvider.GetElapsedTime(entry.LastWriteTimestamp)
                    : WriteInterval;
                if (!entry.HasWrittenOnce || elapsed >= WriteInterval)
                {
                    entry.HasWrittenOnce = true;
                    entry.LastWriteTimestamp = this._timeProvider.GetTimestamp();
                    entry.HasPending = false;
                    entry.PendingIso = null;
                    entry.StopTimer();
                    entry.BeginActiveWriter();
                    runImmediate = true;
                }
                else
                {
                    var armTimer = !entry.HasPending || entry.Timer is null;
                    entry.HasPending = true;
                    entry.PendingIso = iso;
                    if (armTimer)
                    {
                        var remaining = WriteInterval - elapsed;
                        if (remaining < TimeSpan.FromMilliseconds(1))
                        {
                            remaining = TimeSpan.FromMilliseconds(1);
                        }

                        entry.ScheduleTimer(this, this._timeProvider, remaining);
                    }

                    runImmediate = false;
                }
            }

            if (!runImmediate)
            {
                return;
            }

            try
            {
                await entry.WriteGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    if (!this._disposed && !entry.ShuttingDown)
                    {
                        this._gameContextRef.TryGetTarget(out var gc);
                        await PersistLanguageColumnAsync(gc, sharedStore, logger, loginName, iso, cancellationToken).ConfigureAwait(false);
                        lock (entry.Sync)
                        {
                            entry.LastPersistedIso = iso;
                        }
                    }
                }
                finally
                {
                    entry.WriteGate.Release();
                }
            }
            finally
            {
                entry.EndActiveWriter();
            }
        }

        public async ValueTask FlushAllPendingAsync(CancellationToken cancellationToken)
        {
            foreach (var entry in this._entries.Values)
            {
                await this.FlushEntryAsync(entry, force: true, cancellationToken).ConfigureAwait(false);
            }
        }

        private void OnTimerFired(AccountWriteEntry entry)
        {
            lock (entry.Sync)
            {
                if (this._disposed || entry.ShuttingDown || !entry.HasPending)
                {
                    return;
                }

                entry.BeginActiveWriter();
            }

            _ = Task.Run(() => this.FlushTimerEntryAsync(entry));
        }

        public async ValueTask DisposeAsync()
        {
            if (this._disposed)
            {
                return;
            }

            this._disposed = true;
            var entries = this._entries.Values.ToArray();
            foreach (var entry in entries)
            {
                lock (entry.Sync)
                {
                    entry.ShuttingDown = true;
                    entry.StopTimer();
                }
            }

            foreach (var entry in entries)
            {
                await entry.WaitForActiveWritersAsync().ConfigureAwait(false);
                await this.FlushEntryOnShutdownAsync(entry).ConfigureAwait(false);
                entry.DisposeResources();
            }

            this._entries.Clear();
            await this._shutdownCts.CancelAsync().ConfigureAwait(false);
            this._shutdownCts.Dispose();
        }

        private async Task FlushTimerEntryAsync(AccountWriteEntry entry)
        {
            try
            {
                await this.FlushEntryAsync(entry, force: false, this._shutdownCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Ignored when cancelled during shutdown.
            }
            finally
            {
                entry.EndActiveWriter();
            }
        }

        private async ValueTask FlushEntryAsync(AccountWriteEntry entry, bool force, CancellationToken cancellationToken)
        {
            if (this._disposed && !force)
            {
                return;
            }

            await entry.WriteGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                string iso;
                string loginName;
                ISharedAccountStore? sharedStore;
                ILogger? logger;

                lock (entry.Sync)
                {
                    if (entry.ShuttingDown && !force)
                    {
                        return;
                    }

                    if (!entry.HasPending || entry.PendingIso is null)
                    {
                        return;
                    }

                    if (!force && entry.HasWrittenOnce)
                    {
                        var elapsed = this._timeProvider.GetElapsedTime(entry.LastWriteTimestamp);
                        if (elapsed < WriteInterval)
                        {
                            var remaining = WriteInterval - elapsed;
                            if (remaining < TimeSpan.FromMilliseconds(1))
                            {
                                remaining = TimeSpan.FromMilliseconds(1);
                            }

                            entry.ScheduleTimer(this, this._timeProvider, remaining);
                            return;
                        }
                    }

                    iso = entry.PendingIso;
                    loginName = entry.LoginName;
                    sharedStore = entry.SharedStore;
                    logger = entry.Logger;
                    entry.HasPending = false;
                    entry.PendingIso = null;
                    entry.StopTimer();

                    if (string.Equals(entry.LastPersistedIso, iso, StringComparison.OrdinalIgnoreCase))
                    {
                        return;
                    }

                    entry.HasWrittenOnce = true;
                    entry.LastWriteTimestamp = this._timeProvider.GetTimestamp();
                }

                this._gameContextRef.TryGetTarget(out var gc);
                await PersistLanguageColumnAsync(gc, sharedStore, logger, loginName, iso, cancellationToken).ConfigureAwait(false);
                lock (entry.Sync)
                {
                    entry.LastPersistedIso = iso;
                }
            }
            finally
            {
                entry.WriteGate.Release();
            }
        }

        private async ValueTask FlushEntryOnShutdownAsync(AccountWriteEntry entry)
        {
            string? pendingIso;
            string loginName;
            ISharedAccountStore? sharedStore;
            ILogger? logger;

            lock (entry.Sync)
            {
                if (!entry.HasPending || entry.PendingIso is null)
                {
                    return;
                }

                pendingIso = entry.PendingIso;
                loginName = entry.LoginName;
                sharedStore = entry.SharedStore;
                logger = entry.Logger;
                entry.HasPending = false;
                entry.PendingIso = null;

                if (string.Equals(entry.LastPersistedIso, pendingIso, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }

            this._gameContextRef.TryGetTarget(out var gc);
            await PersistLanguageColumnAsync(gc, sharedStore, logger, loginName, pendingIso, CancellationToken.None).ConfigureAwait(false);
        }

        private sealed class AccountWriteEntry
        {
            private int _activeWriters;
            private TaskCompletionSource? _drainTcs;

            public object Sync { get; } = new();

            public SemaphoreSlim WriteGate { get; } = new(1, 1);

            public bool HasWrittenOnce { get; set; }

            public long LastWriteTimestamp { get; set; }

            public string? LastPersistedIso { get; set; }

            public bool HasPending { get; set; }

            public string? PendingIso { get; set; }

            public string LoginName { get; set; } = string.Empty;

            public ISharedAccountStore? SharedStore { get; set; }

            public ILogger? Logger { get; set; }

            public ITimer? Timer { get; private set; }

            public bool ShuttingDown { get; set; }

            public void BeginActiveWriter() => this._activeWriters++;

            public void EndActiveWriter()
            {
                TaskCompletionSource? tcs = null;
                lock (this.Sync)
                {
                    if (this._activeWriters > 0)
                    {
                        this._activeWriters--;
                    }

                    if (this._activeWriters == 0)
                    {
                        tcs = this._drainTcs;
                        this._drainTcs = null;
                    }
                }

                tcs?.TrySetResult();
            }

            public Task WaitForActiveWritersAsync()
            {
                lock (this.Sync)
                {
                    if (this._activeWriters == 0)
                    {
                        return Task.CompletedTask;
                    }

                    this._drainTcs ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    return this._drainTcs.Task;
                }
            }

            public void ScheduleTimer(AccountLanguageWriteLimiter limiter, TimeProvider timeProvider, TimeSpan dueTime)
            {
                if (this.Timer is null)
                {
                    var state = new TimerState(limiter, this);
                    this.Timer = timeProvider.CreateTimer(
                        static obj =>
                        {
                            var timerState = (TimerState)obj!;
                            timerState.Limiter.OnTimerFired(timerState.Entry);
                        },
                        state,
                        dueTime,
                        Timeout.InfiniteTimeSpan);
                }
                else
                {
                    this.Timer.Change(dueTime, Timeout.InfiniteTimeSpan);
                }
            }

            public void StopTimer()
            {
                try
                {
                    this.Timer?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
                }
                catch (ObjectDisposedException)
                {
                    // Timer already disposed during teardown.
                }
            }

            public void DisposeResources()
            {
                this.Timer?.Dispose();
                this.Timer = null;
                this.WriteGate.Dispose();
            }
        }

        private sealed class TimerState(AccountLanguageWriteLimiter limiter, AccountWriteEntry entry)
        {
            public AccountLanguageWriteLimiter Limiter { get; } = limiter;

            public AccountWriteEntry Entry { get; } = entry;
        }
    }
}
