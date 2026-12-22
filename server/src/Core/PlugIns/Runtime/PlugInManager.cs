// <copyright file="PlugInManager.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.PlugIns
{
    using System;
    using System.Collections.Generic;
    using System.ComponentModel;
    using System.Reflection;
    using System.Runtime.InteropServices;
    using System.Text;
    using System.Text.Json.Serialization;
    using System.Threading;
    using Microsoft.Extensions.DependencyInjection;
    using Microsoft.Extensions.Logging;

    /// <summary>
    /// Coordinates discovery, registration, dependency-injected instantiation, lifecycle state transitions,
    /// configuration hot-reload, runtime policy gating, and dispatch containers for HNMO plug-ins.
    /// Runtime compilation of <see cref="PlugInConfiguration.CustomPlugInSource"/> and external DLL loading
    /// via <see cref="PlugInConfiguration.ExternalAssemblyName"/> are intentionally disabled in Core v1.
    /// </summary>
    public class PlugInManager
    {
        /// <summary>
        /// <see cref="AppContext"/> switch name disabling generated <see cref="IPlugInRegistry"/> lookup in favor of reflection scanning.
        /// </summary>
        public const string DisableGeneratedRegistriesSwitch = "HNMO.PlugIns.DisableGeneratedRegistries";

        private static readonly MethodInfo GenericRegisterEntryPoint = LocateGenericRegisterEntryPoint();

        [ThreadStatic]
        private static BatchInstanceCell? _activeBatchCell;

        private readonly Lock _catalogGate = new Lock();
        private readonly Lock _endpointGate = new Lock();
        private readonly Lock _customRootGate = new Lock();
        private readonly Dictionary<Guid, CatalogEntry> _catalogById = new Dictionary<Guid, CatalogEntry>();
        private readonly List<PlugInConfiguration> _trackedConfigRows = new List<PlugInConfiguration>();
        private readonly Dictionary<Type, object> _plugInPoints = new Dictionary<Type, object>();
        private readonly Dictionary<Type, HashSet<Type>> _implementationsByCustomRoot = new Dictionary<Type, HashSet<Type>>();
        private readonly ILoggerFactory _logFactory;
        private readonly ILogger<PlugInManager> _diagnosticLogger;
        private readonly ScopedHostServiceProvider _scopedServices;
        private Func<Guid, bool>? _runtimePolicyPredicate;

        private enum CatalogDisposition : byte
        {
            Disabled = 0,
            Enabled = 1,
            SuppressedByPolicy = 2,
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="PlugInManager"/> class.
        /// </summary>
        /// <param name="configurations">Optional initial configurations. When non-null, triggers discovery, registration, and <see cref="ReadConfigurations"/> immediately.</param>
        /// <param name="loggerFactory">The logger factory.</param>
        /// <param name="serviceProvider">The parent dependency injection service provider.</param>
        /// <param name="customConfigReferenceHandler">Optional JSON reference handler for custom configurations.</param>
        public PlugInManager(
            IEnumerable<PlugInConfiguration>? configurations,
            ILoggerFactory loggerFactory,
            IServiceProvider serviceProvider,
            ReferenceHandler? customConfigReferenceHandler)
            : this(configurations, loggerFactory, serviceProvider, customConfigReferenceHandler, isPlugInAllowed: null)
        {
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="PlugInManager"/> class with an optional runtime policy gate.
        /// </summary>
        /// <param name="configurations">Optional initial configurations. When non-null, triggers discovery, registration, and <see cref="ReadConfigurations"/> immediately.</param>
        /// <param name="loggerFactory">The logger factory.</param>
        /// <param name="serviceProvider">The parent dependency injection service provider.</param>
        /// <param name="customConfigReferenceHandler">Optional JSON reference handler for custom configurations.</param>
        /// <param name="isPlugInAllowed">Optional runtime policy gate returning whether a plug-in GUID is allowed to run.</param>
        public PlugInManager(
            IEnumerable<PlugInConfiguration>? configurations,
            ILoggerFactory loggerFactory,
            IServiceProvider serviceProvider,
            ReferenceHandler? customConfigReferenceHandler,
            Func<Guid, bool>? isPlugInAllowed)
        {
            var resolvedLoggerFactory = loggerFactory ?? throw new ArgumentNullException(nameof(loggerFactory));
            var resolvedServices = serviceProvider ?? throw new ArgumentNullException(nameof(serviceProvider));

            this._logFactory = resolvedLoggerFactory;
            this._diagnosticLogger = resolvedLoggerFactory.CreateLogger<PlugInManager>();
            this._scopedServices = new ScopedHostServiceProvider(this, resolvedLoggerFactory, resolvedServices);
            this.CustomConfigReferenceHandler = customConfigReferenceHandler;
            Volatile.Write(ref this._runtimePolicyPredicate, isPlugInAllowed);

            if (configurations is not null)
            {
                this.DiscoverAndRegisterPlugIns();
                this.ReadConfigurations(configurations);
            }
        }

        /// <summary>
        /// Raised when a plug-in transitions into the active state.
        /// </summary>
        public event EventHandler<PlugInEventArgs>? PlugInActivated;

        /// <summary>
        /// Raised when a plug-in transitions out of the active state.
        /// </summary>
        public event EventHandler<PlugInEventArgs>? PlugInDeactivated;

        /// <summary>
        /// Raised when a plug-in configuration is applied or refreshed.
        /// </summary>
        public event EventHandler<PlugInConfigurationChangedEventArgs>? PlugInConfigurationChanged;

        /// <summary>
        /// Gets a point-in-time snapshot of all known plug-in types.
        /// </summary>
        public IReadOnlyCollection<Type> KnownPlugInTypes => this.SnapshotCatalogTypes();

        /// <summary>
        /// Gets the JSON reference handler used when deserializing custom plug-in configurations.
        /// </summary>
        public ReferenceHandler? CustomConfigReferenceHandler { get; }

        /// <summary>
        /// Gets a value indicating whether a runtime policy gate delegate is currently attached.
        /// </summary>
        public bool HasRuntimePolicyGate => Volatile.Read(ref this._runtimePolicyPredicate) is not null;

        /// <summary>
        /// Discovers concrete types decorated with <see cref="PlugInAttribute"/> in <paramref name="assembly"/>.
        /// </summary>
        /// <param name="assembly">The assembly to inspect.</param>
        /// <returns>The discovered plug-in types in definition order.</returns>
        public static IEnumerable<Type> DiscoverPlugInTypes(Assembly assembly)
        {
            var targetAssembly = assembly ?? throw new ArgumentNullException(nameof(assembly));
            return PlugInRegistryStore.DiscoverTypesStrict(targetAssembly);
        }

        /// <summary>
        /// Discovers and registers all eligible plug-ins from currently loaded non-framework assemblies.
        /// </summary>
        public void DiscoverAndRegisterPlugIns()
        {
            var candidates = this.ScanLoadedDomainAssemblies(typeFilter: null);
            this.CommitValidatedRegistrationBatch(candidates);
        }

        /// <summary>
        /// Discovers and registers plug-ins from <paramref name="assembly"/>.
        /// </summary>
        /// <param name="assembly">The assembly to scan.</param>
        public void DiscoverAndRegisterPlugIns(Assembly assembly)
        {
            var targetAssembly = assembly ?? throw new ArgumentNullException(nameof(assembly));
            var candidates = new List<PlugInRegistration>(this.ResolveRegistrationsForAssembly(targetAssembly, propagateLoadFailures: true));
            this.CommitValidatedRegistrationBatch(candidates);
        }

        /// <summary>
        /// Discovers and registers plug-ins assignable to <typeparamref name="T"/> without duplicate-GUID batch filtering.
        /// </summary>
        /// <typeparam name="T">The base type or interface filter.</typeparam>
        public void DiscoverAndRegisterPlugInsOf<T>()
        {
            var requiredContract = typeof(T);
            var filtered = this.ScanLoadedDomainAssemblies(candidateType => requiredContract.IsAssignableFrom(candidateType));
            this.ExecuteRegistrationSequence(filtered);
        }

        /// <summary>
        /// Registers <typeparamref name="TPlugInClass"/> at <typeparamref name="TPlugInInterface"/>.
        /// </summary>
        /// <typeparam name="TPlugInInterface">The plug-in point or custom container interface.</typeparam>
        /// <typeparam name="TPlugInClass">The concrete plug-in class.</typeparam>
        public void RegisterPlugIn<TPlugInInterface, TPlugInClass>()
            where TPlugInInterface : class
            where TPlugInClass : class, TPlugInInterface
        {
            var contractType = typeof(TPlugInInterface);
            var implementationType = typeof(TPlugInClass);

            this.EnsureCatalogEntry(implementationType);

            if (contractType.GetCustomAttribute<PlugInPointAttribute>() is not null)
            {
                if (this.AcquireOrConstructPlugInInstance(implementationType) is TPlugInInterface typedPlugIn)
                {
                    this.RegisterPlugInAtPlugInPoint(typedPlugIn);
                }

                return;
            }

            if (ResolveCustomContainerRoot(contractType) is { } customRoot)
            {
                this.BindTypeToCustomRoot(customRoot, implementationType);
                return;
            }

            this._diagnosticLogger.LogWarning(
                "Skipping {ImplementationType} on {ContractType}: missing [{PointAttr}] or [{ContainerAttr}].",
                implementationType.FullName,
                contractType.FullName,
                nameof(PlugInPointAttribute),
                nameof(CustomPlugInContainerAttribute));
        }

        /// <summary>
        /// Registers a plug-in instance at the <typeparamref name="TPlugInInterface"/> plug-in point.
        /// </summary>
        /// <typeparam name="TPlugInInterface">The plug-in point interface.</typeparam>
        /// <param name="instance">The plug-in instance carrying <see cref="GuidAttribute"/>.</param>
        /// <exception cref="ArgumentException">Thrown when the instance type lacks <see cref="GuidAttribute"/>.</exception>
        /// <exception cref="InvalidPlugInProxyException">Thrown when an existing container entry does not implement <see cref="IPlugInContainer{TPlugIn}"/>.</exception>
        public void RegisterPlugInAtPlugInPoint<TPlugInInterface>(TPlugInInterface instance)
            where TPlugInInterface : class
        {
            var targetInstance = instance ?? throw new ArgumentNullException(nameof(instance));
            var implementationType = targetInstance.GetType();
            if (implementationType.GetCustomAttribute<GuidAttribute>() is null)
            {
                throw new ArgumentException(
                    $"Plug-in class '{implementationType.FullName}' requires [{nameof(GuidAttribute)}].",
                    nameof(instance));
            }

            var endpointContainer = this.ResolveOrCreateEndpointContainer<TPlugInInterface>();
            var startActive = this.RecordInitialPointDisposition(implementationType);
            endpointContainer.AddPlugIn(targetInstance, startActive);
        }

        /// <summary>
        /// Gets a snapshot of all known plug-in types registered under custom container root interface <typeparamref name="T"/>.
        /// </summary>
        /// <typeparam name="T">The custom container root interface.</typeparam>
        /// <returns>The registered plug-in types.</returns>
        public IEnumerable<Type> GetKnownPlugInsOf<T>()
        {
            lock (this._customRootGate)
            {
                if (!this._implementationsByCustomRoot.TryGetValue(typeof(T), out var bucket) || bucket.Count == 0)
                {
                    return Array.Empty<Type>();
                }

                var snapshot = new Type[bucket.Count];
                bucket.CopyTo(snapshot);
                return snapshot;
            }
        }

        /// <summary>
        /// Gets a snapshot of all active plug-in instances at <typeparamref name="TPlugIn"/>.
        /// </summary>
        /// <typeparam name="TPlugIn">The plug-in point interface.</typeparam>
        /// <returns>The active plug-in instances.</returns>
        public IEnumerable<TPlugIn> GetActivePlugInsOf<TPlugIn>()
            where TPlugIn : class
        {
            var slot = this.LookupEndpointSlot(typeof(TPlugIn));
            return slot is IPlugInContainer<TPlugIn> typedContainer
                ? typedContainer.ActivePlugIns
                : Array.Empty<TPlugIn>();
        }

        /// <summary>
        /// Gets the broadcast proxy implementing <typeparamref name="TPlugIn"/>, or <see langword="null"/>.
        /// Returns <see langword="null"/> for strategy plug-in points.
        /// </summary>
        /// <typeparam name="TPlugIn">The broadcast plug-in point interface.</typeparam>
        /// <returns>The dispatch proxy, or <see langword="null"/>.</returns>
        public TPlugIn? GetPlugInPoint<TPlugIn>()
            where TPlugIn : class =>
            this.LookupEndpointSlot(typeof(TPlugIn)) as TPlugIn;

        /// <summary>
        /// Gets the strategy provider registered for <typeparamref name="TStrategy"/>, or <see langword="null"/> if none was registered.
        /// </summary>
        /// <typeparam name="TKey">The strategy key type.</typeparam>
        /// <typeparam name="TStrategy">The strategy interface type.</typeparam>
        /// <returns>The strategy provider, or <see langword="null"/>.</returns>
        public IStrategyPlugInProvider<TKey, TStrategy>? GetStrategyProvider<TKey, TStrategy>()
            where TKey : notnull
            where TStrategy : class, IStrategyPlugIn<TKey> =>
            this.LookupEndpointSlot(typeof(TStrategy)) as IStrategyPlugInProvider<TKey, TStrategy>;

        /// <summary>
        /// Gets the currently effective strategy for <paramref name="key"/>, or <see langword="null"/>.
        /// </summary>
        /// <typeparam name="TKey">The strategy key type.</typeparam>
        /// <typeparam name="TStrategy">The strategy interface type.</typeparam>
        /// <param name="key">The strategy key.</param>
        /// <returns>The effective strategy, or <see langword="null"/>.</returns>
        public TStrategy? GetStrategy<TKey, TStrategy>(TKey key)
            where TKey : notnull
            where TStrategy : class, IStrategyPlugIn<TKey> =>
            this.GetStrategyProvider<TKey, TStrategy>()?[key];

        /// <summary>
        /// Gets the currently effective strategy for string <paramref name="key"/>, or <see langword="null"/>.
        /// </summary>
        /// <typeparam name="TStrategy">The string-keyed strategy interface type.</typeparam>
        /// <param name="key">The strategy key.</param>
        /// <returns>The effective strategy, or <see langword="null"/>.</returns>
        public TStrategy? GetStrategy<TStrategy>(string key)
            where TStrategy : class, IStrategyPlugIn<string> =>
            this.GetStrategy<string, TStrategy>(key);

        /// <summary>
        /// Returns whether <paramref name="plugInType"/> is currently active.
        /// </summary>
        /// <param name="plugInType">The plug-in type.</param>
        /// <returns><see langword="true"/> if active; otherwise <see langword="false"/>.</returns>
        public bool IsPlugInActive(Type plugInType)
        {
            var targetType = plugInType ?? throw new ArgumentNullException(nameof(plugInType));
            return this.IsPlugInActive(targetType.GUID);
        }

        /// <summary>
        /// Returns whether the plug-in identified by <paramref name="plugInTypeId"/> is currently active.
        /// </summary>
        /// <param name="plugInTypeId">The plug-in GUID.</param>
        /// <returns><see langword="true"/> if active; otherwise <see langword="false"/>.</returns>
        public bool IsPlugInActive(Guid plugInTypeId)
        {
            lock (this._catalogGate)
            {
                return this._catalogById.TryGetValue(plugInTypeId, out var record)
                    && record.Disposition == CatalogDisposition.Enabled;
            }
        }

        /// <summary>
        /// Replaces all previously observed configurations, detaching their change handlers, and applies <paramref name="configurations"/>.
        /// Runtime C# compilation (<see cref="PlugInConfiguration.CustomPlugInSource"/>) and external DLL loading
        /// (<see cref="PlugInConfiguration.ExternalAssemblyName"/>) are disabled in Core v1 and only emit warnings.
        /// </summary>
        /// <param name="configurations">The configuration rows to observe and apply.</param>
        public void ReadConfigurations(IEnumerable<PlugInConfiguration> configurations)
        {
            var incomingRows = configurations ?? throw new ArgumentNullException(nameof(configurations));
            var detachedRows = this.DrainTrackedConfigRows();
            for (var index = 0; index < detachedRows.Length; index++)
            {
                detachedRows[index].PropertyChanged -= this.HandleObservedConfigMutation;
            }

            foreach (var row in incomingRows)
            {
                try
                {
                    this.ApplyConfigurationRow(row);
                }
                catch (Exception applyError)
                {
                    this._diagnosticLogger.LogError(applyError, "Configuration row {Configuration} failed during application.", row);
                }
            }
        }

        /// <summary>
        /// Raises <see cref="PlugInConfigurationChanged"/> for a known plug-in type.
        /// </summary>
        /// <param name="plugInType">The target plug-in type.</param>
        /// <param name="configuration">The updated configuration model.</param>
        public void ConfigurePlugIn(Type plugInType, PlugInConfiguration configuration)
        {
            var targetType = plugInType ?? throw new ArgumentNullException(nameof(plugInType));
            var configModel = configuration ?? throw new ArgumentNullException(nameof(configuration));

            if (this.IsRegisteredInCatalog(targetType.GUID))
            {
                this.EmitConfigurationChanged(targetType, configModel);
            }
        }

        /// <summary>
        /// Raises <see cref="PlugInConfigurationChanged"/> for a known plug-in GUID.
        /// </summary>
        /// <param name="plugInTypeId">The target plug-in GUID.</param>
        /// <param name="configuration">The updated configuration model.</param>
        public void ConfigurePlugIn(Guid plugInTypeId, PlugInConfiguration configuration)
        {
            var configModel = configuration ?? throw new ArgumentNullException(nameof(configuration));
            if (this.TryResolveCatalogType(plugInTypeId, out var resolvedType) && resolvedType is not null)
            {
                this.EmitConfigurationChanged(resolvedType, configModel);
            }
        }

        /// <summary>
        /// Activates <typeparamref name="T"/> if known and permitted by runtime policy.
        /// </summary>
        /// <typeparam name="T">The plug-in class type.</typeparam>
        public void ActivatePlugIn<T>() => this.ActivatePlugIn(typeof(T));

        /// <summary>
        /// Activates <paramref name="plugInType"/> if known and permitted by runtime policy.
        /// </summary>
        /// <param name="plugInType">The plug-in class type.</param>
        public void ActivatePlugIn(Type plugInType)
        {
            var targetType = plugInType ?? throw new ArgumentNullException(nameof(plugInType));
            this.ActivatePlugIn(targetType.GUID);
        }

        /// <summary>
        /// Activates the plug-in identified by <paramref name="plugInTypeId"/> if known and permitted by runtime policy.
        /// </summary>
        /// <param name="plugInTypeId">The plug-in GUID.</param>
        public void ActivatePlugIn(Guid plugInTypeId)
        {
            lock (this._catalogGate)
            {
                if (!this._catalogById.TryGetValue(plugInTypeId, out var record))
                {
                    return;
                }

                var wasEnabled = record.Disposition == CatalogDisposition.Enabled;
                if (!this.EvaluateRuntimePolicy(plugInTypeId))
                {
                    record.Disposition = CatalogDisposition.SuppressedByPolicy;
                    if (wasEnabled)
                    {
                        this.EmitDeactivatedUnsafe(record.ImplementationType);
                    }

                    return;
                }

                record.Disposition = CatalogDisposition.Enabled;
                if (!wasEnabled)
                {
                    this.EmitActivatedUnsafe(record.ImplementationType);
                }
            }
        }

        /// <summary>
        /// Explicitly deactivates <typeparamref name="T"/>, clearing any policy-blocked marker.
        /// </summary>
        /// <typeparam name="T">The plug-in class type.</typeparam>
        public void DeactivatePlugIn<T>() => this.DeactivatePlugIn(typeof(T));

        /// <summary>
        /// Explicitly deactivates <paramref name="plugInType"/>, clearing any policy-blocked marker.
        /// </summary>
        /// <param name="plugInType">The plug-in class type.</param>
        public void DeactivatePlugIn(Type plugInType)
        {
            var targetType = plugInType ?? throw new ArgumentNullException(nameof(plugInType));
            this.DeactivatePlugIn(targetType.GUID);
        }

        /// <summary>
        /// Explicitly deactivates the plug-in identified by <paramref name="plugInTypeId"/>, clearing any policy-blocked marker.
        /// </summary>
        /// <param name="plugInTypeId">The plug-in GUID.</param>
        public void DeactivatePlugIn(Guid plugInTypeId) =>
            this.TransitionToDisabledState(plugInTypeId, markPolicySuppressed: false);

        /// <summary>
        /// Attaches or replaces the runtime policy gate delegate.
        /// </summary>
        /// <param name="isPlugInAllowed">The policy gate predicate, or <see langword="null"/> to allow all plug-ins.</param>
        public void SetRuntimePolicyGate(Func<Guid, bool>? isPlugInAllowed) =>
            Volatile.Write(ref this._runtimePolicyPredicate, isPlugInAllowed);

        /// <summary>
        /// Reconciles all known plug-ins against the current runtime policy gate without mutating persisted <see cref="PlugInConfiguration.IsActive"/> flags.
        /// </summary>
        public void ApplyRuntimePolicy()
        {
            List<(Type ImplementationType, PlugInConfiguration Row)>? deferredRefreshes = null;

            lock (this._catalogGate)
            {
                var snapshot = this.CopyCatalogPairsUnsafe();
                for (var index = 0; index < snapshot.Length; index++)
                {
                    var (id, record) = snapshot[index];
                    if (!this.EvaluateRuntimePolicy(id))
                    {
                        if (record.Disposition == CatalogDisposition.Enabled)
                        {
                            record.Disposition = CatalogDisposition.SuppressedByPolicy;
                            this.EmitDeactivatedUnsafe(record.ImplementationType);
                        }

                        continue;
                    }

                    if (record.Disposition != CatalogDisposition.SuppressedByPolicy)
                    {
                        continue;
                    }

                    var latestRow = this.FindNewestTrackedRowUnsafe(id);
                    if (latestRow is { IsActive: false })
                    {
                        record.Disposition = CatalogDisposition.Disabled;
                        continue;
                    }

                    record.Disposition = CatalogDisposition.Enabled;
                    this.EmitActivatedUnsafe(record.ImplementationType);

                    if (latestRow is not null)
                    {
                        deferredRefreshes ??= new List<(Type, PlugInConfiguration)>();
                        deferredRefreshes.Add((record.ImplementationType, latestRow));
                    }
                }
            }

            if (deferredRefreshes is null)
            {
                return;
            }

            for (var index = 0; index < deferredRefreshes.Count; index++)
            {
                var (implementationType, row) = deferredRefreshes[index];
                this.EmitConfigurationChanged(implementationType, row);
            }
        }

        /// <summary>
        /// If <paramref name="plugInType"/> is currently active, re-emits its latest observed configuration,
        /// or raises <see cref="PlugInActivated"/> if no configuration was observed.
        /// </summary>
        /// <param name="plugInType">The target plug-in type.</param>
        public void NotifyObservedConfigurationRefresh(Type plugInType)
        {
            var targetType = plugInType ?? throw new ArgumentNullException(nameof(plugInType));
            var id = targetType.GUID;
            PlugInConfiguration? newestRow;

            lock (this._catalogGate)
            {
                if (!this._catalogById.TryGetValue(id, out var record)
                    || record.Disposition != CatalogDisposition.Enabled)
                {
                    return;
                }

                newestRow = this.FindNewestTrackedRowUnsafe(id);
                if (newestRow is null)
                {
                    this.EmitActivatedUnsafe(targetType);
                    return;
                }
            }

            this.EmitConfigurationChanged(targetType, newestRow);
        }

        private static MethodInfo LocateGenericRegisterEntryPoint()
        {
            var methods = typeof(PlugInManager).GetMethods(BindingFlags.Instance | BindingFlags.Public);
            for (var index = 0; index < methods.Length; index++)
            {
                var candidate = methods[index];
                if (string.Equals(candidate.Name, nameof(RegisterPlugIn), StringComparison.Ordinal)
                    && candidate.IsGenericMethodDefinition
                    && candidate.GetParameters().Length == 0)
                {
                    return candidate;
                }
            }

            throw new MissingMethodException(typeof(PlugInManager).FullName, nameof(RegisterPlugIn));
        }

        private static Type? ResolveCustomContainerRoot(Type candidateInterface)
        {
            if (candidateInterface.GetCustomAttribute<CustomPlugInContainerAttribute>() is not null)
            {
                return candidateInterface;
            }

            Type? matchedRoot = default;
            var ancestors = candidateInterface.GetInterfaces();
            for (var index = 0; index < ancestors.Length; index++)
            {
                if (ancestors[index].GetCustomAttribute<CustomPlugInContainerAttribute>() is not null)
                {
                    matchedRoot = ancestors[index];
                    break;
                }
            }

            return matchedRoot;
        }

        private static Type? ExtractStrategyKeyType(Type pointInterface)
        {
            if (IsStrategyContract(pointInterface, out var directKey))
            {
                return directKey;
            }

            Type? resolvedKey = default;
            var ancestors = pointInterface.GetInterfaces();
            for (var index = 0; index < ancestors.Length; index++)
            {
                if (IsStrategyContract(ancestors[index], out var inheritedKey))
                {
                    resolvedKey = inheritedKey;
                    break;
                }
            }

            return resolvedKey;
        }

        private static bool IsStrategyContract(Type inspected, out Type? keyType)
        {
            var matchesStrategy = inspected.IsGenericType && inspected.GetGenericTypeDefinition() == typeof(IStrategyPlugIn<>);
            keyType = matchesStrategy ? inspected.GetGenericArguments()[0] : default;
            return matchesStrategy;
        }

        private static List<PlugInRegistration> WrapReflectedTypes(IEnumerable<Type> discoveredTypes)
        {
            var descriptors = new List<PlugInRegistration>();
            foreach (var implementationType in discoveredTypes)
            {
                var capturedType = implementationType;
                descriptors.Add(new PlugInRegistration(capturedType, host => host.BindAllContractsViaReflection(capturedType)));
            }

            return descriptors;
        }

        private List<PlugInRegistration> ScanLoadedDomainAssemblies(Func<Type, bool>? typeFilter)
        {
            var collected = new List<PlugInRegistration>();
            var domainAssemblies = AppDomain.CurrentDomain.GetAssemblies();

            for (var index = 0; index < domainAssemblies.Length; index++)
            {
                var assembly = domainAssemblies[index];
                if (!PlugInRegistryStore.ShouldScanAssembly(assembly))
                {
                    continue;
                }

                foreach (var descriptor in this.ResolveRegistrationsForAssembly(assembly, propagateLoadFailures: false))
                {
                    if (typeFilter is null || typeFilter(descriptor.Type))
                    {
                        collected.Add(descriptor);
                    }
                }
            }

            return collected;
        }

        private IEnumerable<PlugInRegistration> ResolveRegistrationsForAssembly(Assembly assembly, bool propagateLoadFailures)
        {
            if (PlugInRegistryStore.GetRegistry(assembly) is { } generatedRegistry)
            {
                return generatedRegistry.PlugIns;
            }

            var reflectedTypes = propagateLoadFailures
                ? PlugInRegistryStore.DiscoverTypesStrict(assembly)
                : PlugInRegistryStore.DiscoverTypesSafely(assembly);
            return WrapReflectedTypes(reflectedTypes);
        }

        private void CommitValidatedRegistrationBatch(List<PlugInRegistration> batchCandidates)
        {
            this.EnsureNoGuidCollisions(batchCandidates);

            var unseenDescriptors = new List<PlugInRegistration>(capacity: batchCandidates.Count);
            lock (this._catalogGate)
            {
                for (var index = 0; index < batchCandidates.Count; index++)
                {
                    var descriptor = batchCandidates[index];
                    if (!this._catalogById.ContainsKey(descriptor.Type.GUID))
                    {
                        unseenDescriptors.Add(descriptor);
                    }
                }
            }

            this.ExecuteRegistrationSequence(unseenDescriptors);
        }

        private void EnsureNoGuidCollisions(List<PlugInRegistration> batchCandidates)
        {
            var distinctTypes = new HashSet<Type>();
            lock (this._catalogGate)
            {
                foreach (var existing in this._catalogById.Values)
                {
                    distinctTypes.Add(existing.ImplementationType);
                }
            }

            for (var index = 0; index < batchCandidates.Count; index++)
            {
                distinctTypes.Add(batchCandidates[index].Type);
            }

            var typesByGuid = new Dictionary<Guid, List<Type>>(capacity: distinctTypes.Count);
            var hasCollision = false;
            foreach (var candidateType in distinctTypes)
            {
                var id = candidateType.GUID;
                if (!typesByGuid.TryGetValue(id, out var bucket))
                {
                    bucket = new List<Type>(capacity: 1) { candidateType };
                    typesByGuid[id] = bucket;
                }
                else
                {
                    bucket.Add(candidateType);
                    hasCollision = true;
                }
            }

            if (!hasCollision)
            {
                return;
            }

            var messageBuilder = new StringBuilder("Conflicting plug-in GUID registrations: ");
            var separatorNeeded = false;
            foreach (var (collidingGuid, bucket) in typesByGuid)
            {
                if (bucket.Count < 2)
                {
                    continue;
                }

                if (separatorNeeded)
                {
                    messageBuilder.Append("; ");
                }

                separatorNeeded = true;
                messageBuilder.Append(collidingGuid).Append(" => ");
                for (var idx = 0; idx < bucket.Count; idx++)
                {
                    if (idx > 0)
                    {
                        messageBuilder.Append(", ");
                    }

                    messageBuilder.Append(bucket[idx].FullName ?? bucket[idx].Name);
                }
            }

            throw new DuplicatePlugInGuidException(messageBuilder.ToString());
        }

        // Preserved non-public entry point exercised by multi-interface batch parity tests.
        private void RegisterPlugIns(IEnumerable<PlugInRegistration> batch) =>
            this.ExecuteRegistrationSequence(batch);

        private void ExecuteRegistrationSequence(IEnumerable<PlugInRegistration> descriptors)
        {
            foreach (var descriptor in descriptors)
            {
                _activeBatchCell = new BatchInstanceCell();
                try
                {
                    descriptor.Register(this);
                }
                finally
                {
                    _activeBatchCell = null;
                }
            }
        }

        private void BindAllContractsViaReflection(Type implementationType)
        {
            var boundRoots = new HashSet<Type>();
            var implementedInterfaces = implementationType.GetInterfaces();

            for (var index = 0; index < implementedInterfaces.Length; index++)
            {
                var contract = implementedInterfaces[index];
                if (contract.GetCustomAttribute<PlugInPointAttribute>() is not null)
                {
                    GenericRegisterEntryPoint.MakeGenericMethod(contract, implementationType).Invoke(this, parameters: null);
                    continue;
                }

                if (ResolveCustomContainerRoot(contract) is { } rootContract && boundRoots.Add(rootContract))
                {
                    GenericRegisterEntryPoint.MakeGenericMethod(rootContract, implementationType).Invoke(this, parameters: null);
                }
            }
        }

        private void EnsureCatalogEntry(Type implementationType)
        {
            var id = implementationType.GUID;
            lock (this._catalogGate)
            {
                if (!this._catalogById.TryGetValue(id, out var existing))
                {
                    this._catalogById[id] = new CatalogEntry(implementationType);
                }
                else if (existing.ImplementationType != implementationType)
                {
                    existing.ImplementationType = implementationType;
                }
            }
        }

        private bool RecordInitialPointDisposition(Type implementationType)
        {
            var id = implementationType.GUID;
            lock (this._catalogGate)
            {
                if (!this._catalogById.TryGetValue(id, out var record))
                {
                    record = new CatalogEntry(implementationType);
                    this._catalogById[id] = record;
                }
                else
                {
                    record.ImplementationType = implementationType;
                }

                var allowed = this.EvaluateRuntimePolicy(id);
                record.Disposition = allowed
                    ? CatalogDisposition.Enabled
                    : CatalogDisposition.SuppressedByPolicy;
                return allowed;
            }
        }

        private void BindTypeToCustomRoot(Type customRoot, Type implementationType)
        {
            lock (this._customRootGate)
            {
                if (!this._implementationsByCustomRoot.TryGetValue(customRoot, out var bucket))
                {
                    bucket = new HashSet<Type>();
                    this._implementationsByCustomRoot[customRoot] = bucket;
                }

                bucket.Add(implementationType);
            }

            var id = implementationType.GUID;
            lock (this._catalogGate)
            {
                var record = this._catalogById[id];
                if (this.EvaluateRuntimePolicy(id))
                {
                    if (record.Disposition != CatalogDisposition.Enabled)
                    {
                        record.Disposition = CatalogDisposition.Enabled;
                        this.EmitActivatedUnsafe(implementationType);
                    }
                }
                else if (record.Disposition != CatalogDisposition.Enabled)
                {
                    record.Disposition = CatalogDisposition.SuppressedByPolicy;
                }
            }
        }

        private object? AcquireOrConstructPlugInInstance(Type implementationType)
        {
            var cell = _activeBatchCell;
            if (cell?.ReusableInstance is { } cached && cached.GetType() == implementationType)
            {
                return cached;
            }

            try
            {
                var constructed = ActivatorUtilities.CreateInstance(this._scopedServices, implementationType);
                if (cell is not null)
                {
                    cell.ReusableInstance = constructed;
                }

                return constructed;
            }
            catch (Exception constructionError)
            {
                this._diagnosticLogger.LogError(
                    constructionError,
                    "Unable to instantiate plug-in class {ImplementationType}.",
                    implementationType.FullName);
                return default;
            }
        }

        private object? LookupEndpointSlot(Type contractType)
        {
            lock (this._endpointGate)
            {
                return this._plugInPoints.GetValueOrDefault(contractType);
            }
        }

        private IPlugInContainer<TContract> ResolveOrCreateEndpointContainer<TContract>()
            where TContract : class
        {
            var contractType = typeof(TContract);
            lock (this._endpointGate)
            {
                if (this._plugInPoints.TryGetValue(contractType, out var existingSlot))
                {
                    if (existingSlot is IPlugInContainer<TContract> validContainer)
                    {
                        return validContainer;
                    }

                    throw new InvalidPlugInProxyException(
                        $"Endpoint slot for '{contractType.FullName}' holds incompatible type '{existingSlot.GetType().FullName}'.",
                        existingSlot.GetType(),
                        typeof(IPlugInContainer<TContract>));
                }

                var createdSlot = this.CreateEndpointContainerCore<TContract>();
                this._plugInPoints[contractType] = createdSlot;
                return createdSlot;
            }
        }

        private IPlugInContainer<TContract> CreateEndpointContainerCore<TContract>()
            where TContract : class
        {
            var contractType = typeof(TContract);
            if (ExtractStrategyKeyType(contractType) is { } keyType)
            {
                var closedProviderType = typeof(StrategyPlugInProvider<,>).MakeGenericType(keyType, contractType);
                return (IPlugInContainer<TContract>)ActivatorUtilities.CreateInstance(this._scopedServices, closedProviderType);
            }

            if (PlugInProxyRegistry.TryCreate<TContract>(this, out var precompiledProxy) && precompiledProxy is not null)
            {
                return precompiledProxy;
            }

            return BroadcastProxyEmitter.CreateProxy<TContract>(this, this._logFactory);
        }

        private PlugInConfiguration[] DrainTrackedConfigRows()
        {
            lock (this._catalogGate)
            {
                if (this._trackedConfigRows.Count == 0)
                {
                    return Array.Empty<PlugInConfiguration>();
                }

                var drained = this._trackedConfigRows.ToArray();
                this._trackedConfigRows.Clear();
                return drained;
            }
        }

        private void ApplyConfigurationRow(PlugInConfiguration row)
        {
            var configRow = row ?? throw new ArgumentNullException(nameof(row));
            if (!this.TryResolveCatalogType(configRow.TypeId, out var resolvedType) || resolvedType is null)
            {
                this.LogUnresolvedConfigurationRow(configRow);
                return;
            }

            if (configRow.IsActive)
            {
                this.ActivatePlugIn(resolvedType);
            }
            else
            {
                this.DeactivatePlugIn(resolvedType);
            }

            this.ConfigurePlugIn(resolvedType, configRow);
            configRow.PropertyChanged += this.HandleObservedConfigMutation;

            lock (this._catalogGate)
            {
                this._trackedConfigRows.Add(configRow);
            }
        }

        private void LogUnresolvedConfigurationRow(PlugInConfiguration configRow)
        {
            if (!string.IsNullOrWhiteSpace(configRow.ExternalAssemblyName))
            {
                this._diagnosticLogger.LogWarning(
                    "External assembly loading is disabled in Core v1; ignoring {Configuration}.",
                    configRow);
            }
            else if (!string.IsNullOrWhiteSpace(configRow.CustomPlugInSource))
            {
                this._diagnosticLogger.LogWarning(
                    "CustomPlugInSource compilation is disabled in Core v1; ignoring {Configuration}.",
                    configRow);
            }

            this._diagnosticLogger.LogWarning(
                "Unknown plug-in identifier {TypeId} in {Configuration}.",
                configRow.TypeId,
                configRow);
        }

        private void HandleObservedConfigMutation(object? sender, PropertyChangedEventArgs changeArgs)
        {
            if (sender is not PlugInConfiguration mutatedRow)
            {
                return;
            }

            if (!this.TryResolveCatalogType(mutatedRow.TypeId, out var resolvedType) || resolvedType is null)
            {
                return;
            }

            if (string.Equals(changeArgs.PropertyName, nameof(PlugInConfiguration.IsActive), StringComparison.Ordinal))
            {
                if (!mutatedRow.IsActive)
                {
                    this.DeactivatePlugIn(resolvedType);
                    return;
                }

                this.ActivatePlugIn(resolvedType);
                if (this.IsPlugInActive(resolvedType))
                {
                    this.ConfigurePlugIn(resolvedType, mutatedRow);
                }
            }
            else if (string.Equals(changeArgs.PropertyName, nameof(PlugInConfiguration.CustomConfiguration), StringComparison.Ordinal))
            {
                this.ConfigurePlugIn(resolvedType, mutatedRow);
            }
        }

        private void TransitionToDisabledState(Guid plugInTypeId, bool markPolicySuppressed)
        {
            lock (this._catalogGate)
            {
                if (!this._catalogById.TryGetValue(plugInTypeId, out var record))
                {
                    return;
                }

                var wasEnabled = record.Disposition == CatalogDisposition.Enabled;
                record.Disposition = markPolicySuppressed
                    ? CatalogDisposition.SuppressedByPolicy
                    : CatalogDisposition.Disabled;

                if (wasEnabled)
                {
                    this.EmitDeactivatedUnsafe(record.ImplementationType);
                }
            }
        }

        private Type[] SnapshotCatalogTypes()
        {
            lock (this._catalogGate)
            {
                var count = this._catalogById.Count;
                if (count == 0)
                {
                    return Array.Empty<Type>();
                }

                var result = new Type[count];
                var index = 0;
                foreach (var entry in this._catalogById.Values)
                {
                    result[index++] = entry.ImplementationType;
                }

                return result;
            }
        }

        private KeyValuePair<Guid, CatalogEntry>[] CopyCatalogPairsUnsafe()
        {
            var count = this._catalogById.Count;
            if (count == 0)
            {
                return Array.Empty<KeyValuePair<Guid, CatalogEntry>>();
            }

            var pairs = new KeyValuePair<Guid, CatalogEntry>[count];
            var index = 0;
            foreach (var pair in this._catalogById)
            {
                pairs[index++] = pair;
            }

            return pairs;
        }

        private bool IsRegisteredInCatalog(Guid plugInTypeId)
        {
            lock (this._catalogGate)
            {
                return this._catalogById.ContainsKey(plugInTypeId);
            }
        }

        private bool TryResolveCatalogType(Guid plugInTypeId, out Type? resolvedType)
        {
            lock (this._catalogGate)
            {
                var found = this._catalogById.TryGetValue(plugInTypeId, out var record);
                resolvedType = found ? record!.ImplementationType : default;
                return found;
            }
        }

        private bool EvaluateRuntimePolicy(Guid plugInTypeId)
        {
            var predicate = Volatile.Read(ref this._runtimePolicyPredicate);
            return predicate is null || predicate(plugInTypeId);
        }

        private PlugInConfiguration? FindNewestTrackedRowUnsafe(Guid plugInTypeId)
        {
            PlugInConfiguration? latestMatch = default;
            for (var cursor = this._trackedConfigRows.Count - 1; cursor >= 0; cursor--)
            {
                var row = this._trackedConfigRows[cursor];
                if (row.TypeId == plugInTypeId)
                {
                    latestMatch = row;
                    break;
                }
            }

            return latestMatch;
        }

        private void EmitActivatedUnsafe(Type implementationType) =>
            this.PlugInActivated?.Invoke(this, new PlugInEventArgs(implementationType));

        private void EmitDeactivatedUnsafe(Type implementationType) =>
            this.PlugInDeactivated?.Invoke(this, new PlugInEventArgs(implementationType));

        private void EmitConfigurationChanged(Type implementationType, PlugInConfiguration configModel) =>
            this.PlugInConfigurationChanged?.Invoke(this, new PlugInConfigurationChangedEventArgs(implementationType, configModel));

        /// <summary>
        /// Thrown when two distinct plug-in types share the same <see cref="Type.GUID"/>.
        /// </summary>
        public sealed class DuplicatePlugInGuidException : InvalidOperationException
        {
            /// <summary>
            /// Initializes a new instance of the <see cref="DuplicatePlugInGuidException"/> class.
            /// </summary>
            /// <param name="message">The diagnostic message listing colliding GUIDs and type names.</param>
            public DuplicatePlugInGuidException(string message)
                : base(message)
            {
            }
        }

        /// <summary>
        /// Thrown when an existing plug-in point entry does not implement the expected container interface.
        /// </summary>
        public sealed class InvalidPlugInProxyException : InvalidOperationException
        {
            /// <summary>
            /// Initializes a new instance of the <see cref="InvalidPlugInProxyException"/> class.
            /// </summary>
            /// <param name="message">The error message.</param>
            /// <param name="type">The actual entry type found.</param>
            /// <param name="expectedType">The expected container type.</param>
            public InvalidPlugInProxyException(string message, Type type, Type expectedType)
                : base(message)
            {
                this.Type = type;
                this.ExpectedType = expectedType;
            }

            /// <summary>
            /// Gets the actual entry type found.
            /// </summary>
            public Type Type { get; }

            /// <summary>
            /// Gets the expected container interface type.
            /// </summary>
            public Type ExpectedType { get; }
        }

        private sealed class CatalogEntry
        {
            public CatalogEntry(Type implementationType)
            {
                this.ImplementationType = implementationType;
            }

            public Type ImplementationType { get; set; }

            public CatalogDisposition Disposition { get; set; }
        }

        private sealed class BatchInstanceCell
        {
            public object? ReusableInstance { get; set; }
        }

        private sealed class ScopedHostServiceProvider : IServiceProvider
        {
            private readonly PlugInManager _ownerManager;
            private readonly ILoggerFactory _logFactory;
            private readonly IServiceProvider _parentProvider;

            public ScopedHostServiceProvider(
                PlugInManager ownerManager,
                ILoggerFactory logFactory,
                IServiceProvider parentProvider)
            {
                this._ownerManager = ownerManager;
                this._logFactory = logFactory;
                this._parentProvider = parentProvider;
            }

            public object? GetService(Type serviceType)
            {
                if (serviceType == typeof(PlugInManager))
                {
                    return this._ownerManager;
                }

                if (serviceType == typeof(ILoggerFactory))
                {
                    return this._logFactory;
                }

                return this._parentProvider.GetService(serviceType);
            }
        }
    }
}
