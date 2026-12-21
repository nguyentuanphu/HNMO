// <copyright file="StrategyPlugInProvider.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.PlugIns
{
    using System;
    using System.Collections.Generic;
    using Microsoft.Extensions.Logging;

    /// <summary>
    /// Keyed strategy plug-in container enforcing first-active-wins routing without automatic fallback upon deactivation.
    /// </summary>
    /// <typeparam name="TKey">The strategy key type.</typeparam>
    /// <typeparam name="TPlugIn">The strategy plug-in interface type.</typeparam>
    public class StrategyPlugInProvider<TKey, TPlugIn> : PlugInContainerBase<TPlugIn>, IStrategyPlugInProvider<TKey, TPlugIn>
        where TKey : notnull
        where TPlugIn : class, IStrategyPlugIn<TKey>
    {
        private readonly Dictionary<TKey, TPlugIn> _winnerByRouteKey = new Dictionary<TKey, TPlugIn>();

        /// <summary>
        /// Initializes a new instance of the <see cref="StrategyPlugInProvider{TKey, TPlugIn}"/> class.
        /// </summary>
        /// <param name="manager">The owning plug-in manager.</param>
        /// <param name="loggerFactory">The logger factory.</param>
        public StrategyPlugInProvider(PlugInManager manager, ILoggerFactory loggerFactory)
            : base(manager, loggerFactory)
        {
        }

        /// <inheritdoc />
        public IReadOnlyCollection<TPlugIn> AvailableStrategies => this.SnapshotWinningStrategies();

        /// <inheritdoc />
        public TPlugIn? this[TKey key] => this.LookupWinningStrategy(key);

        /// <summary>
        /// Replaces or installs the effective strategy for <paramref name="plugIn"/>'s key.
        /// Must be called while holding <see cref="PlugInContainerBase{TPlugIn}.Lock"/>'s writer lock.
        /// </summary>
        /// <param name="plugIn">The strategy instance to mark effective.</param>
        protected void SetEffectivePlugin(TPlugIn plugIn)
        {
            var winner = plugIn ?? throw new ArgumentNullException(nameof(plugIn));
            this._winnerByRouteKey[winner.Key] = winner;
        }

        /// <summary>
        /// Gets the currently effective strategy for <paramref name="key"/> without acquiring the lock.
        /// </summary>
        /// <param name="key">The strategy key.</param>
        /// <returns>The effective strategy, or <see langword="null"/>.</returns>
        protected TPlugIn? GetEffectiveStrategyUnsafe(TKey key) => this._winnerByRouteKey.GetValueOrDefault(key);

        /// <inheritdoc />
        protected override void ActivatePlugIn(TPlugIn plugIn)
        {
            this.IncludeInActiveRoster(plugIn);
            this.TryBindStrategyWinner(plugIn);
        }

        /// <inheritdoc />
        protected override void DeactivatePlugIn(TPlugIn plugIn)
        {
            this.ExcludeFromActiveRoster(plugIn);
            this.UnbindIfCurrentWinner(plugIn);
        }

        private TPlugIn[] SnapshotWinningStrategies()
        {
            using var readLease = this.EnterReaderScope();
            var count = this._winnerByRouteKey.Count;
            if (count == 0)
            {
                return Array.Empty<TPlugIn>();
            }

            var snapshot = new TPlugIn[count];
            this._winnerByRouteKey.Values.CopyTo(snapshot, index: 0);
            return snapshot;
        }

        private TPlugIn? LookupWinningStrategy(TKey routeKey)
        {
            using var readLease = this.EnterReaderScope();
            return this._winnerByRouteKey.GetValueOrDefault(routeKey);
        }

        private void TryBindStrategyWinner(TPlugIn contender)
        {
            var routeKey = contender.Key;
            if (this._winnerByRouteKey.TryAdd(routeKey, contender))
            {
                return;
            }

            var incumbent = this._winnerByRouteKey[routeKey];
            this.Logger.LogWarning(
                "Duplicate active strategy key {RouteKey}: retaining {IncumbentType} and skipping {ContenderType}.",
                routeKey,
                incumbent.GetType().FullName,
                contender.GetType().FullName);
        }

        private void UnbindIfCurrentWinner(TPlugIn departing)
        {
            var routeKey = departing.Key;
            if (this._winnerByRouteKey.TryGetValue(routeKey, out var incumbent)
                && ReferenceEquals(incumbent, departing))
            {
                this._winnerByRouteKey.Remove(routeKey);
            }
        }
    }
}
