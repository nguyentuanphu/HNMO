// <copyright file="CustomPlugInContainerBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.PlugIns
{
    using System;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.Reflection;
    using Microsoft.Extensions.Logging;

    /// <summary>
    /// Abstract base class for custom plug-in containers indexing effective implementations per derived sub-contract of <typeparamref name="TPlugIn"/>.
    /// </summary>
    /// <typeparam name="TPlugIn">The root interface annotated with <see cref="CustomPlugInContainerAttribute"/>.</typeparam>
    public abstract class CustomPlugInContainerBase<TPlugIn> : PlugInContainerBase<TPlugIn>, ICustomPlugInContainer<TPlugIn>
        where TPlugIn : class
    {
        private static readonly ConcurrentDictionary<Type, Type[]> SubContractCache = new ConcurrentDictionary<Type, Type[]>();

        private readonly ConcurrentDictionary<Type, TPlugIn> _effectiveSlotByContract = new ConcurrentDictionary<Type, TPlugIn>();

        /// <summary>
        /// Initializes a new instance of the <see cref="CustomPlugInContainerBase{TPlugIn}"/> class.
        /// </summary>
        /// <param name="manager">The owning plug-in manager.</param>
        /// <param name="loggerFactory">The logger factory.</param>
        /// <exception cref="ArgumentException">Thrown when <typeparamref name="TPlugIn"/> lacks <see cref="CustomPlugInContainerAttribute"/>.</exception>
        protected CustomPlugInContainerBase(PlugInManager manager, ILoggerFactory loggerFactory)
            : base(manager, loggerFactory)
        {
            EnsureValidRootContract();
        }

        /// <inheritdoc />
        public T? GetPlugIn<T>()
            where T : class, TPlugIn
        {
            return this._effectiveSlotByContract.GetValueOrDefault(typeof(T)) as T;
        }

        /// <summary>
        /// Populates this container from currently active known plug-ins registered under <typeparamref name="TPlugIn"/>.
        /// </summary>
        protected void Initialize()
        {
            foreach (var candidateType in this.Manager.GetKnownPlugInsOf<TPlugIn>())
            {
                this.TryMaterializeActiveCandidate(candidateType);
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
        protected virtual bool IsNewPlugInReplacingOld(TPlugIn currentEffectivePlugIn, TPlugIn activatedPlugIn) => false;

        /// <summary>
        /// Determines the fallback effective plug-in for <paramref name="interfaceType"/> after the current effective instance is deactivated.
        /// Must be called while holding <see cref="PlugInContainerBase{TPlugIn}.Lock"/>'s writer lock.
        /// </summary>
        /// <param name="interfaceType">The specialized interface type.</param>
        /// <returns>The replacement instance, or <see langword="null"/>.</returns>
        protected virtual TPlugIn? DetermineEffectivePlugIn(Type interfaceType) =>
            this.FindFirstActiveAssignableUnsafe(interfaceType);

        /// <inheritdoc />
        protected override void ActivatePlugIn(TPlugIn plugIn)
        {
            this.IncludeInActiveRoster(plugIn);

            var subContracts = ResolveSubContracts(plugIn.GetType());
            for (var index = 0; index < subContracts.Length; index++)
            {
                this.ArbitrateContractSlot(subContracts[index], plugIn);
            }
        }

        /// <inheritdoc />
        protected override void DeactivatePlugIn(TPlugIn plugIn)
        {
            this.ExcludeFromActiveRoster(plugIn);

            var subContracts = ResolveSubContracts(plugIn.GetType());
            for (var index = 0; index < subContracts.Length; index++)
            {
                this.EvictIncumbentAndPromoteFallback(subContracts[index], plugIn);
            }
        }

        /// <inheritdoc />
        protected override void OnPlugInActivated(Type plugInType)
        {
            if (!typeof(TPlugIn).IsAssignableFrom(plugInType))
            {
                return;
            }

            if (!this.ContainsKnownPlugIn(plugInType))
            {
                this.CreatePlugInIfSuitable(plugInType);
                return;
            }

            this.PromoteKnownMemberToActive(plugInType);
        }

        private static void EnsureValidRootContract()
        {
            var rootType = typeof(TPlugIn);
            if (rootType.GetCustomAttribute<CustomPlugInContainerAttribute>() is null)
            {
                throw new ArgumentException(
                    $"Custom container root '{rootType.FullName}' requires [{nameof(CustomPlugInContainerAttribute)}].",
                    nameof(TPlugIn));
            }
        }

        private static Type[] ResolveSubContracts(Type concretePlugInType) =>
            SubContractCache.GetOrAdd(concretePlugInType, ComputeDerivedSubContracts);

        private static Type[] ComputeDerivedSubContracts(Type concretePlugInType)
        {
            var rootContract = typeof(TPlugIn);
            var allInterfaces = concretePlugInType.GetInterfaces();
            var matched = new List<Type>(capacity: allInterfaces.Length);

            for (var index = 0; index < allInterfaces.Length; index++)
            {
                var candidate = allInterfaces[index];
                if (candidate != rootContract && rootContract.IsAssignableFrom(candidate))
                {
                    matched.Add(candidate);
                }
            }

            return matched.Count == 0 ? Array.Empty<Type>() : matched.ToArray();
        }

        private void TryMaterializeActiveCandidate(Type candidateType)
        {
            if (!this.ContainsKnownPlugIn(candidateType) && this.Manager.IsPlugInActive(candidateType))
            {
                this.CreatePlugInIfSuitable(candidateType);
            }
        }

        private void ArbitrateContractSlot(Type subContract, TPlugIn challenger)
        {
            this._effectiveSlotByContract.AddOrUpdate(
                subContract,
                challenger,
                (_, incumbent) => this.IsNewPlugInReplacingOld(incumbent, challenger) ? challenger : incumbent);
        }

        private void EvictIncumbentAndPromoteFallback(Type subContract, TPlugIn departing)
        {
            if (!this._effectiveSlotByContract.TryGetValue(subContract, out var incumbent)
                || !ReferenceEquals(incumbent, departing))
            {
                return;
            }

            this._effectiveSlotByContract.TryRemove(KeyValuePair.Create(subContract, departing));
            var replacement = this.DetermineEffectivePlugIn(subContract);
            if (replacement is not null)
            {
                this._effectiveSlotByContract[subContract] = replacement;
            }
        }
    }
}
