// <copyright file="StrategyPlugInProvider.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.PlugIns
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Microsoft.Extensions.Logging;

    /// <summary>
    /// Container for keyed strategy plug-ins using first-active-wins collision semantics
    /// and no automatic fallback on deactivation.
    /// </summary>
    /// <typeparam name="TKey">The strategy key type.</typeparam>
    /// <typeparam name="TPlugIn">The strategy plug-in interface type.</typeparam>
    public class StrategyPlugInProvider<TKey, TPlugIn> : PlugInContainerBase<TPlugIn>, IStrategyPlugInProvider<TKey, TPlugIn>
        where TKey : notnull
        where TPlugIn : class, IStrategyPlugIn<TKey>
    {
        private readonly Dictionary<TKey, TPlugIn> _effectiveStrategies = new();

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
        public IReadOnlyCollection<TPlugIn> AvailableStrategies
        {
            get
            {
                using (this.Lock.ReaderLock())
                {
                    return this._effectiveStrategies.Values.ToList();
                }
            }
        }

        /// <inheritdoc />
        public TPlugIn? this[TKey key]
        {
            get
            {
                using (this.Lock.ReaderLock())
                {
                    return this._effectiveStrategies.TryGetValue(key, out var strategy) ? strategy : null;
                }
            }
        }

        /// <summary>
        /// Replaces or installs the effective strategy for <paramref name="plugIn"/>'s key.
        /// Must be called while holding <see cref="PlugInContainerBase{TPlugIn}.Lock"/>'s writer lock.
        /// </summary>
        /// <param name="plugIn">The strategy instance to mark effective.</param>
        protected void SetEffectivePlugin(TPlugIn plugIn)
        {
            ArgumentNullException.ThrowIfNull(plugIn);
            this._effectiveStrategies[plugIn.Key] = plugIn;
        }

        /// <summary>
        /// Gets the currently effective strategy for <paramref name="key"/> without acquiring the lock.
        /// </summary>
        /// <param name="key">The strategy key.</param>
        /// <returns>The effective strategy, or <see langword="null"/>.</returns>
        protected TPlugIn? GetEffectiveStrategyUnsafe(TKey key)
        {
            return this._effectiveStrategies.TryGetValue(key, out var strategy) ? strategy : null;
        }

        /// <summary>
        /// Removes the effective entry for <paramref name="plugIn"/> if it is currently mapped to its key.
        /// Must be called while holding <see cref="PlugInContainerBase{TPlugIn}.Lock"/>'s writer lock.
        /// </summary>
        /// <param name="plugIn">The strategy instance being removed.</param>
        /// <returns><see langword="true"/> if <paramref name="plugIn"/> was the effective strategy for its key; otherwise <see langword="false"/>.</returns>
        protected bool RemoveIfEffectiveUnsafe(TPlugIn plugIn)
        {
            if (this._effectiveStrategies.TryGetValue(plugIn.Key, out var current) && ReferenceEquals(current, plugIn))
            {
                this._effectiveStrategies.Remove(plugIn.Key);
                return true;
            }

            return false;
        }

        /// <inheritdoc />
        protected override void ActivatePlugIn(TPlugIn plugIn)
        {
            base.ActivatePlugIn(plugIn);

            if (!this._effectiveStrategies.TryAdd(plugIn.Key, plugIn))
            {
                var existing = this._effectiveStrategies[plugIn.Key];
                this.Logger.LogWarning(
                    "Strategy key {StrategyKey} is already handled by active plug-in {ExistingPlugIn}; keeping existing and ignoring {NewPlugIn}.",
                    plugIn.Key,
                    existing.GetType().FullName,
                    plugIn.GetType().FullName);
            }
        }

        /// <inheritdoc />
        protected override void DeactivatePlugIn(TPlugIn plugIn)
        {
            base.DeactivatePlugIn(plugIn);
            this.RemoveIfEffectiveUnsafe(plugIn);
        }
    }
}
