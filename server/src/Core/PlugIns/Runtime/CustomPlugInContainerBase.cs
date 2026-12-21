// <copyright file="CustomPlugInContainerBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.PlugIns
{
    using System;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.Linq;
    using System.Reflection;
    using Microsoft.Extensions.Logging;

    /// <summary>
    /// Abstract base class for custom plug-in containers managing specialized interfaces derived from <typeparamref name="TPlugIn"/>.
    /// </summary>
    /// <typeparam name="TPlugIn">The root interface annotated with <see cref="CustomPlugInContainerAttribute"/>.</typeparam>
    public abstract class CustomPlugInContainerBase<TPlugIn> : PlugInContainerBase<TPlugIn>, ICustomPlugInContainer<TPlugIn>
        where TPlugIn : class
    {
        private readonly ConcurrentDictionary<Type, TPlugIn> _currentlyEffectivePlugIns = new();

        /// <summary>
        /// Initializes a new instance of the <see cref="CustomPlugInContainerBase{TPlugIn}"/> class.
        /// </summary>
        /// <param name="manager">The owning plug-in manager.</param>
        /// <param name="loggerFactory">The logger factory.</param>
        /// <exception cref="ArgumentException">Thrown when <typeparamref name="TPlugIn"/> lacks <see cref="CustomPlugInContainerAttribute"/>.</exception>
        protected CustomPlugInContainerBase(PlugInManager manager, ILoggerFactory loggerFactory)
            : base(manager, loggerFactory)
        {
            if (typeof(TPlugIn).GetCustomAttribute<CustomPlugInContainerAttribute>() is null)
            {
                throw new ArgumentException(
                    $"Root custom plug-in interface '{typeof(TPlugIn).FullName}' must be decorated with [{nameof(CustomPlugInContainerAttribute)}].",
                    nameof(TPlugIn));
            }
        }

        /// <inheritdoc />
        public T? GetPlugIn<T>()
            where T : class, TPlugIn
        {
            return this._currentlyEffectivePlugIns.TryGetValue(typeof(T), out var plugIn) ? plugIn as T : null;
        }

        /// <summary>
        /// Populates this container from currently active known plug-ins registered under <typeparamref name="TPlugIn"/>.
        /// </summary>
        protected void Initialize()
        {
            foreach (var plugInType in this.Manager.GetKnownPlugInsOf<TPlugIn>())
            {
                if (this.Manager.IsPlugInActive(plugInType) && !this.ContainsKnownPlugIn(plugInType))
                {
                    this.CreatePlugInIfSuitable(plugInType);
                }
            }
        }

        /// <summary>
        /// Evaluates suitability of <paramref name="plugInType"/> and adds an instance if suitable.
        /// </summary>
        /// <param name="plugInType">The candidate plug-in type.</param>
        protected abstract void CreatePlugInIfSuitable(Type plugInType);

        /// <summary>
        /// Determines whether <paramref name="activatedPlugIn"/> should replace <paramref name="currentEffectivePlugIn"/>
        /// when both implement the same specialized interface.
        /// </summary>
        /// <param name="currentEffectivePlugIn">The currently effective plug-in.</param>
        /// <param name="activatedPlugIn">The newly activated plug-in.</param>
        /// <returns><see langword="true"/> to replace the current plug-in; otherwise <see langword="false"/>.</returns>
        protected virtual bool IsNewPlugInReplacingOld(TPlugIn currentEffectivePlugIn, TPlugIn activatedPlugIn)
        {
            return false;
        }

        /// <summary>
        /// Determines the fallback effective plug-in for <paramref name="interfaceType"/> after the current effective instance is deactivated.
        /// Must be called while holding <see cref="PlugInContainerBase{TPlugIn}.Lock"/>'s writer lock.
        /// </summary>
        /// <param name="interfaceType">The specialized interface type.</param>
        /// <returns>The replacement instance, or <see langword="null"/>.</returns>
        protected virtual TPlugIn? DetermineEffectivePlugIn(Type interfaceType)
        {
            return this.GetActivePlugInsOfUnsafe(interfaceType).FirstOrDefault();
        }

        /// <inheritdoc />
        protected override void ActivatePlugIn(TPlugIn plugIn)
        {
            base.ActivatePlugIn(plugIn);

            foreach (var interfaceType in GetSpecializedInterfaces(plugIn.GetType()))
            {
                this._currentlyEffectivePlugIns.AddOrUpdate(
                    interfaceType,
                    plugIn,
                    (_, current) => this.IsNewPlugInReplacingOld(current, plugIn) ? plugIn : current);
            }
        }

        /// <inheritdoc />
        protected override void DeactivatePlugIn(TPlugIn plugIn)
        {
            base.DeactivatePlugIn(plugIn);

            foreach (var interfaceType in GetSpecializedInterfaces(plugIn.GetType()))
            {
                if (!this._currentlyEffectivePlugIns.TryGetValue(interfaceType, out var current)
                    || !ReferenceEquals(current, plugIn))
                {
                    continue;
                }

                this._currentlyEffectivePlugIns.TryRemove(new KeyValuePair<Type, TPlugIn>(interfaceType, plugIn));
                var fallback = this.DetermineEffectivePlugIn(interfaceType);
                if (fallback is not null)
                {
                    this._currentlyEffectivePlugIns[interfaceType] = fallback;
                }
            }
        }

        /// <inheritdoc />
        protected override void OnPlugInActivated(Type plugInType)
        {
            if (typeof(TPlugIn).IsAssignableFrom(plugInType) && !this.ContainsKnownPlugIn(plugInType))
            {
                this.CreatePlugInIfSuitable(plugInType);
                return;
            }

            base.OnPlugInActivated(plugInType);
        }

        private static IEnumerable<Type> GetSpecializedInterfaces(Type plugInType)
        {
            return plugInType.GetInterfaces()
                .Where(static iface => iface != typeof(TPlugIn) && typeof(TPlugIn).IsAssignableFrom(iface));
        }
    }
}
