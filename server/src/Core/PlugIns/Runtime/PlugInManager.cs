// <copyright file="PlugInManager.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.PlugIns
{
    using System;
    using System.Collections.Generic;
    using System.ComponentModel;
    using System.ComponentModel.Design;
    using System.Linq;
    using System.Reflection;
    using System.Text.Json.Serialization;
    using System.Threading;
    using Microsoft.Extensions.DependencyInjection;
    using Microsoft.Extensions.Logging;

    /// <summary>
    /// Coordinates discovery, registration, dependency-injected instantiation, lifecycle,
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

        private static readonly MethodInfo RegisterPlugInMethod = typeof(PlugInManager)
            .GetMethods(BindingFlags.Instance | BindingFlags.Public)
            .Single(static m => m.Name == nameof(RegisterPlugIn) && m.IsGenericMethodDefinition && m.GetParameters().Length == 0);

        [ThreadStatic]
        private static object? _lastCreatedPlugIn;

        [ThreadStatic]
        private static bool _isBatchRegistering;

        private readonly Lock _activationLock = new();
        private readonly Lock _plugInPointsLock = new();
        private readonly Lock _knownPerInterfaceLock = new();
        private readonly Dictionary<Guid, Type> _knownPlugIns = new();
        private readonly HashSet<Guid> _activePlugIns = new();
        private readonly HashSet<Guid> _blockedByPolicy = new();
        private readonly List<PlugInConfiguration> _observedConfigurations = new();
        private readonly Dictionary<Type, object> _plugInPoints = new();
        private readonly Dictionary<Type, HashSet<Type>> _knownPlugInsPerInterfaceType = new();
        private readonly ILoggerFactory _loggerFactory;
        private readonly ILogger<PlugInManager> _logger;
        private readonly IServiceProvider _serviceProvider;
        private Func<Guid, bool>? _isPlugInAllowed;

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
            : this(configurations, loggerFactory, serviceProvider, customConfigReferenceHandler, null)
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
            this._loggerFactory = loggerFactory ?? throw new ArgumentNullException(nameof(loggerFactory));
            this._logger = loggerFactory.CreateLogger<PlugInManager>();
            this._serviceProvider = serviceProvider ?? throw new ArgumentNullException(nameof(serviceProvider));
            this.CustomConfigReferenceHandler = customConfigReferenceHandler;
            Volatile.Write(ref this._isPlugInAllowed, isPlugInAllowed);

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
        public IReadOnlyCollection<Type> KnownPlugInTypes
        {
            get
            {
                lock (this._activationLock)
                {
                    return this._knownPlugIns.Values.ToArray();
                }
            }
        }

        /// <summary>
        /// Gets the JSON reference handler used when deserializing custom plug-in configurations.
        /// </summary>
        public ReferenceHandler? CustomConfigReferenceHandler { get; }

        /// <summary>
        /// Gets a value indicating whether a runtime policy gate delegate is currently attached.
        /// </summary>
        public bool HasRuntimePolicyGate => Volatile.Read(ref this._isPlugInAllowed) is not null;

        /// <summary>
        /// Discovers concrete types decorated with <see cref="PlugInAttribute"/> in <paramref name="assembly"/>.
        /// </summary>
        /// <param name="assembly">The assembly to inspect.</param>
        /// <returns>The discovered plug-in types in definition order.</returns>
        public static IEnumerable<Type> DiscoverPlugInTypes(Assembly assembly)
        {
            ArgumentNullException.ThrowIfNull(assembly);
            return PlugInRegistryStore.DiscoverTypesStrict(assembly);
        }

        /// <summary>
        /// Discovers and registers all eligible plug-ins from currently loaded non-framework assemblies.
        /// </summary>
        public void DiscoverAndRegisterPlugIns()
        {
            var discovered = new List<PlugInRegistration>();
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (!PlugInRegistryStore.ShouldScanAssembly(assembly))
                {
                    continue;
                }

                discovered.AddRange(this.DiscoverAssemblyRegistrations(assembly, strictReflection: false));
            }

            this.RegisterBatchWithValidation(discovered);
        }

        /// <summary>
        /// Discovers and registers plug-ins from <paramref name="assembly"/>.
        /// </summary>
        /// <param name="assembly">The assembly to scan.</param>
        public void DiscoverAndRegisterPlugIns(Assembly assembly)
        {
            ArgumentNullException.ThrowIfNull(assembly);
            var discovered = this.DiscoverAssemblyRegistrations(assembly, strictReflection: true).ToList();
            this.RegisterBatchWithValidation(discovered);
        }

        /// <summary>
        /// Discovers and registers plug-ins assignable to <typeparamref name="T"/> without duplicate-GUID batch filtering.
        /// </summary>
        /// <typeparam name="T">The base type or interface filter.</typeparam>
        public void DiscoverAndRegisterPlugInsOf<T>()
        {
            var targetType = typeof(T);
            var discovered = new List<PlugInRegistration>();
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (!PlugInRegistryStore.ShouldScanAssembly(assembly))
                {
                    continue;
                }

                foreach (var registration in this.DiscoverAssemblyRegistrations(assembly, strictReflection: false))
                {
                    if (targetType.IsAssignableFrom(registration.Type))
                    {
                        discovered.Add(registration);
                    }
                }
            }

            this.RegisterPlugIns(discovered);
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
            var interfaceType = typeof(TPlugInInterface);
            var plugInType = typeof(TPlugInClass);

            this.RegisterPlugInType(plugInType);

            if (interfaceType.GetCustomAttribute<PlugInPointAttribute>() is not null)
            {
                var instance = this.GetOrCreatePlugInInstance(plugInType);
                if (instance is not TPlugInInterface typedInstance)
                {
                    return;
                }

                this.RegisterPlugInAtPlugInPoint(typedInstance);
                return;
            }

            var rootContainerInterface = FindCustomPlugInContainerRoot(interfaceType);
            if (rootContainerInterface is not null)
            {
                lock (this._knownPerInterfaceLock)
                {
                    if (!this._knownPlugInsPerInterfaceType.TryGetValue(rootContainerInterface, out var set))
                    {
                        set = new HashSet<Type>();
                        this._knownPlugInsPerInterfaceType[rootContainerInterface] = set;
                    }

                    set.Add(plugInType);
                }

                var guid = plugInType.GUID;
                lock (this._activationLock)
                {
                    if (this.IsPlugInAllowedByPolicy(guid))
                    {
                        this._blockedByPolicy.Remove(guid);
                        if (this._activePlugIns.Add(guid))
                        {
                            this.PlugInActivated?.Invoke(this, new PlugInEventArgs(plugInType));
                        }
                    }
                    else
                    {
                        this._blockedByPolicy.Add(guid);
                    }
                }

                return;
            }

            this._logger.LogWarning(
                "Interface {InterfaceType} on plug-in {PlugInType} is neither a [{PlugInPointAttr}] nor a [{CustomContainerAttr}]; skipping registration.",
                interfaceType.FullName,
                plugInType.FullName,
                nameof(PlugInPointAttribute),
                nameof(CustomPlugInContainerAttribute));
        }

        /// <summary>
        /// Registers a plug-in instance at the <typeparamref name="TPlugInInterface"/> plug-in point.
        /// </summary>
        /// <typeparam name="TPlugInInterface">The plug-in point interface.</typeparam>
        /// <param name="instance">The plug-in instance carrying <see cref="System.Runtime.InteropServices.GuidAttribute"/>.</param>
        /// <exception cref="ArgumentException">Thrown when the instance type lacks <see cref="System.Runtime.InteropServices.GuidAttribute"/>.</exception>
        /// <exception cref="InvalidPlugInProxyException">Thrown when an existing container entry does not implement <see cref="IPlugInContainer{TPlugIn}"/>.</exception>
        public void RegisterPlugInAtPlugInPoint<TPlugInInterface>(TPlugInInterface instance)
            where TPlugInInterface : class
        {
            ArgumentNullException.ThrowIfNull(instance);

            var plugInType = instance.GetType();
            if (plugInType.GetCustomAttribute<System.Runtime.InteropServices.GuidAttribute>() is null)
            {
                throw new ArgumentException(
                    $"Plug-in type '{plugInType.FullName}' must be decorated with [{nameof(System.Runtime.InteropServices.GuidAttribute)}].",
                    nameof(instance));
            }

            this.RegisterPlugInType(plugInType);
            var container = this.GetOrCreatePlugInPointContainer<TPlugInInterface>();

            var guid = plugInType.GUID;
            bool allowActive;
            lock (this._activationLock)
            {
                allowActive = this.IsPlugInAllowedByPolicy(guid);
                if (allowActive)
                {
                    this._blockedByPolicy.Remove(guid);
                    this._activePlugIns.Add(guid);
                }
                else
                {
                    this._blockedByPolicy.Add(guid);
                    this._activePlugIns.Remove(guid);
                }
            }

            container.AddPlugIn(instance, allowActive);
        }

        /// <summary>
        /// Gets a snapshot of all known plug-in types registered under custom container root interface <typeparamref name="T"/>.
        /// </summary>
        /// <typeparam name="T">The custom container root interface.</typeparam>
        /// <returns>The registered plug-in types.</returns>
        public IEnumerable<Type> GetKnownPlugInsOf<T>()
        {
            lock (this._knownPerInterfaceLock)
            {
                return this._knownPlugInsPerInterfaceType.TryGetValue(typeof(T), out var set)
                    ? set.ToArray()
                    : Array.Empty<Type>();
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
            lock (this._plugInPointsLock)
            {
                if (this._plugInPoints.TryGetValue(typeof(TPlugIn), out var entry)
                    && entry is IPlugInContainer<TPlugIn> container)
                {
                    return container.ActivePlugIns;
                }
            }

            return Array.Empty<TPlugIn>();
        }

        /// <summary>
        /// Gets the broadcast proxy implementing <typeparamref name="TPlugIn"/>, or <see langword="null"/>.
        /// Returns <see langword="null"/> for strategy plug-in points.
        /// </summary>
        /// <typeparam name="TPlugIn">The broadcast plug-in point interface.</typeparam>
        /// <returns>The dispatch proxy, or <see langword="null"/>.</returns>
        public TPlugIn? GetPlugInPoint<TPlugIn>()
            where TPlugIn : class
        {
            lock (this._plugInPointsLock)
            {
                return this._plugInPoints.TryGetValue(typeof(TPlugIn), out var entry)
                    ? entry as TPlugIn
                    : null;
            }
        }

        /// <summary>
        /// Gets the strategy provider registered for <typeparamref name="TStrategy"/>, or <see langword="null"/> if none was registered.
        /// </summary>
        /// <typeparam name="TKey">The strategy key type.</typeparam>
        /// <typeparam name="TStrategy">The strategy interface type.</typeparam>
        /// <returns>The strategy provider, or <see langword="null"/>.</returns>
        public IStrategyPlugInProvider<TKey, TStrategy>? GetStrategyProvider<TKey, TStrategy>()
            where TKey : notnull
            where TStrategy : class, IStrategyPlugIn<TKey>
        {
            lock (this._plugInPointsLock)
            {
                return this._plugInPoints.TryGetValue(typeof(TStrategy), out var entry)
                    ? entry as IStrategyPlugInProvider<TKey, TStrategy>
                    : null;
            }
        }

        /// <summary>
        /// Gets the currently effective strategy for <paramref name="key"/>, or <see langword="null"/>.
        /// </summary>
        /// <typeparam name="TKey">The strategy key type.</typeparam>
        /// <typeparam name="TStrategy">The strategy interface type.</typeparam>
        /// <param name="key">The strategy key.</param>
        /// <returns>The effective strategy, or <see langword="null"/>.</returns>
        public TStrategy? GetStrategy<TKey, TStrategy>(TKey key)
            where TKey : notnull
            where TStrategy : class, IStrategyPlugIn<TKey>
        {
            return this.GetStrategyProvider<TKey, TStrategy>()?[key];
        }

        /// <summary>
        /// Gets the currently effective strategy for string <paramref name="key"/>, or <see langword="null"/>.
        /// </summary>
        /// <typeparam name="TStrategy">The string-keyed strategy interface type.</typeparam>
        /// <param name="key">The strategy key.</param>
        /// <returns>The effective strategy, or <see langword="null"/>.</returns>
        public TStrategy? GetStrategy<TStrategy>(string key)
            where TStrategy : class, IStrategyPlugIn<string>
        {
            return this.GetStrategy<string, TStrategy>(key);
        }

        /// <summary>
        /// Returns whether <paramref name="plugInType"/> is currently active.
        /// </summary>
        /// <param name="plugInType">The plug-in type.</param>
        /// <returns><see langword="true"/> if active; otherwise <see langword="false"/>.</returns>
        public bool IsPlugInActive(Type plugInType)
        {
            ArgumentNullException.ThrowIfNull(plugInType);
            return this.IsPlugInActive(plugInType.GUID);
        }

        /// <summary>
        /// Returns whether the plug-in identified by <paramref name="plugInTypeId"/> is currently active.
        /// </summary>
        /// <param name="plugInTypeId">The plug-in GUID.</param>
        /// <returns><see langword="true"/> if active; otherwise <see langword="false"/>.</returns>
        public bool IsPlugInActive(Guid plugInTypeId)
        {
            lock (this._activationLock)
            {
                return this._activePlugIns.Contains(plugInTypeId);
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
            ArgumentNullException.ThrowIfNull(configurations);

            PlugInConfiguration[] previous;
            lock (this._activationLock)
            {
                previous = this._observedConfigurations.ToArray();
                this._observedConfigurations.Clear();
            }

            foreach (var oldConfig in previous)
            {
                oldConfig.PropertyChanged -= this.OnConfigurationPropertyChanged;
            }

            foreach (var configuration in configurations)
            {
                try
                {
                    this.ReadConfiguration(configuration);
                }
                catch (Exception ex)
                {
                    this._logger.LogError(ex, "Failed to apply plug-in configuration {Configuration}.", configuration);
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
            ArgumentNullException.ThrowIfNull(plugInType);
            ArgumentNullException.ThrowIfNull(configuration);

            lock (this._activationLock)
            {
                if (!this._knownPlugIns.ContainsKey(plugInType.GUID))
                {
                    return;
                }
            }

            this.PlugInConfigurationChanged?.Invoke(this, new PlugInConfigurationChangedEventArgs(plugInType, configuration));
        }

        /// <summary>
        /// Raises <see cref="PlugInConfigurationChanged"/> for a known plug-in GUID.
        /// </summary>
        /// <param name="plugInTypeId">The target plug-in GUID.</param>
        /// <param name="configuration">The updated configuration model.</param>
        public void ConfigurePlugIn(Guid plugInTypeId, PlugInConfiguration configuration)
        {
            ArgumentNullException.ThrowIfNull(configuration);

            Type? plugInType;
            lock (this._activationLock)
            {
                if (!this._knownPlugIns.TryGetValue(plugInTypeId, out plugInType))
                {
                    return;
                }
            }

            this.PlugInConfigurationChanged?.Invoke(this, new PlugInConfigurationChangedEventArgs(plugInType, configuration));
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
            ArgumentNullException.ThrowIfNull(plugInType);
            this.ActivatePlugIn(plugInType.GUID);
        }

        /// <summary>
        /// Activates the plug-in identified by <paramref name="plugInTypeId"/> if known and permitted by runtime policy.
        /// </summary>
        /// <param name="plugInTypeId">The plug-in GUID.</param>
        public void ActivatePlugIn(Guid plugInTypeId)
        {
            lock (this._activationLock)
            {
                if (!this._knownPlugIns.TryGetValue(plugInTypeId, out var plugInType))
                {
                    return;
                }

                if (!this.IsPlugInAllowedByPolicy(plugInTypeId))
                {
                    this._blockedByPolicy.Add(plugInTypeId);
                    if (this._activePlugIns.Remove(plugInTypeId))
                    {
                        this.PlugInDeactivated?.Invoke(this, new PlugInEventArgs(plugInType));
                    }

                    return;
                }

                this._blockedByPolicy.Remove(plugInTypeId);
                if (this._activePlugIns.Add(plugInTypeId))
                {
                    this.PlugInActivated?.Invoke(this, new PlugInEventArgs(plugInType));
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
            ArgumentNullException.ThrowIfNull(plugInType);
            this.DeactivatePlugIn(plugInType.GUID);
        }

        /// <summary>
        /// Explicitly deactivates the plug-in identified by <paramref name="plugInTypeId"/>, clearing any policy-blocked marker.
        /// </summary>
        /// <param name="plugInTypeId">The plug-in GUID.</param>
        public void DeactivatePlugIn(Guid plugInTypeId)
        {
            this.DeactivatePlugInInternal(plugInTypeId, blockedByPolicy: false);
        }

        /// <summary>
        /// Attaches or replaces the runtime policy gate delegate.
        /// </summary>
        /// <param name="isPlugInAllowed">The policy gate predicate, or <see langword="null"/> to allow all plug-ins.</param>
        public void SetRuntimePolicyGate(Func<Guid, bool>? isPlugInAllowed)
        {
            Volatile.Write(ref this._isPlugInAllowed, isPlugInAllowed);
        }

        /// <summary>
        /// Reconciles all known plug-ins against the current runtime policy gate without mutating persisted <see cref="PlugInConfiguration.IsActive"/> flags.
        /// </summary>
        public void ApplyRuntimePolicy()
        {
            List<(Type PlugInType, PlugInConfiguration Configuration)> pendingConfigRefreshes = new();

            lock (this._activationLock)
            {
                var knownSnapshot = this._knownPlugIns.ToArray();
                for (var i = 0; i < knownSnapshot.Length; i++)
                {
                    var (guid, plugInType) = knownSnapshot[i];
                    if (!this.IsPlugInAllowedByPolicy(guid))
                    {
                        if (this._activePlugIns.Contains(guid))
                        {
                            this._blockedByPolicy.Add(guid);
                            this._activePlugIns.Remove(guid);
                            this.PlugInDeactivated?.Invoke(this, new PlugInEventArgs(plugInType));
                        }
                    }
                    else if (this._blockedByPolicy.Remove(guid))
                    {
                        var latestConfig = this.FindLatestObservedConfigurationUnsafe(guid);
                        if (latestConfig is not null && !latestConfig.IsActive)
                        {
                            continue;
                        }

                        if (this._activePlugIns.Add(guid))
                        {
                            this.PlugInActivated?.Invoke(this, new PlugInEventArgs(plugInType));
                        }

                        if (latestConfig is not null)
                        {
                            pendingConfigRefreshes.Add((plugInType, latestConfig));
                        }
                    }
                }
            }

            foreach (var (plugInType, configuration) in pendingConfigRefreshes)
            {
                this.PlugInConfigurationChanged?.Invoke(this, new PlugInConfigurationChangedEventArgs(plugInType, configuration));
            }
        }

        /// <summary>
        /// If <paramref name="plugInType"/> is currently active, re-emits its latest observed configuration,
        /// or raises <see cref="PlugInActivated"/> if no configuration was observed.
        /// </summary>
        /// <param name="plugInType">The target plug-in type.</param>
        public void NotifyObservedConfigurationRefresh(Type plugInType)
        {
            ArgumentNullException.ThrowIfNull(plugInType);

            var guid = plugInType.GUID;
            PlugInConfiguration? latestConfig;
            lock (this._activationLock)
            {
                if (!this._activePlugIns.Contains(guid))
                {
                    return;
                }

                latestConfig = this.FindLatestObservedConfigurationUnsafe(guid);
                if (latestConfig is null)
                {
                    this.PlugInActivated?.Invoke(this, new PlugInEventArgs(plugInType));
                    return;
                }
            }

            this.PlugInConfigurationChanged?.Invoke(this, new PlugInConfigurationChangedEventArgs(plugInType, latestConfig));
        }

        private static Type? FindCustomPlugInContainerRoot(Type interfaceType)
        {
            if (interfaceType.GetCustomAttribute<CustomPlugInContainerAttribute>() is not null)
            {
                return interfaceType;
            }

            foreach (var baseInterface in interfaceType.GetInterfaces())
            {
                if (baseInterface.GetCustomAttribute<CustomPlugInContainerAttribute>() is not null)
                {
                    return baseInterface;
                }
            }

            return null;
        }

        private static bool TryGetStrategyKeyType(Type interfaceType, out Type? keyType)
        {
            foreach (var candidate in interfaceType.GetInterfaces().Prepend(interfaceType))
            {
                if (candidate.IsGenericType && candidate.GetGenericTypeDefinition() == typeof(IStrategyPlugIn<>))
                {
                    keyType = candidate.GetGenericArguments()[0];
                    return true;
                }
            }

            keyType = null;
            return false;
        }

        private static List<PlugInRegistration> BuildReflectionRegistrations(IEnumerable<Type> plugInTypes)
        {
            var registrations = new List<PlugInRegistration>();
            foreach (var plugInType in plugInTypes)
            {
                var capturedType = plugInType;
                registrations.Add(new PlugInRegistration(capturedType, manager => manager.RegisterPlugInInterfaces(capturedType)));
            }

            return registrations;
        }

        private IEnumerable<PlugInRegistration> DiscoverAssemblyRegistrations(Assembly assembly, bool strictReflection)
        {
            var registry = PlugInRegistryStore.GetRegistry(assembly);
            if (registry is not null)
            {
                return registry.PlugIns;
            }

            var types = strictReflection
                ? PlugInRegistryStore.DiscoverTypesStrict(assembly)
                : PlugInRegistryStore.DiscoverTypesSafely(assembly);
            return BuildReflectionRegistrations(types);
        }

        private void RegisterBatchWithValidation(List<PlugInRegistration> candidates)
        {
            this.ValidateNoDuplicateGuids(candidates);

            List<PlugInRegistration> newRegistrations;
            lock (this._activationLock)
            {
                newRegistrations = candidates
                    .Where(r => !this._knownPlugIns.ContainsKey(r.Type.GUID))
                    .ToList();
            }

            this.RegisterPlugIns(newRegistrations);
        }

        private void ValidateNoDuplicateGuids(List<PlugInRegistration> candidates)
        {
            var uniqueTypes = new HashSet<Type>();
            lock (this._activationLock)
            {
                foreach (var existingType in this._knownPlugIns.Values)
                {
                    uniqueTypes.Add(existingType);
                }
            }

            foreach (var candidate in candidates)
            {
                uniqueTypes.Add(candidate.Type);
            }

            var duplicates = uniqueTypes
                .GroupBy(static t => t.GUID)
                .Where(static g => g.Count() > 1)
                .ToList();

            if (duplicates.Count == 0)
            {
                return;
            }

            var details = string.Join(
                "; ",
                duplicates.Select(static g => $"{g.Key}: {string.Join(", ", g.Select(static t => t.FullName ?? t.Name))}"));
            throw new DuplicatePlugInGuidException($"Duplicate plug-in GUIDs detected: {details}");
        }

        private void RegisterPlugIns(IEnumerable<PlugInRegistration> registrations)
        {
            foreach (var registration in registrations)
            {
                _isBatchRegistering = true;
                _lastCreatedPlugIn = null;
                try
                {
                    registration.Register(this);
                }
                finally
                {
                    _lastCreatedPlugIn = null;
                    _isBatchRegistering = false;
                }
            }
        }

        private void RegisterPlugInInterfaces(Type plugInType)
        {
            var seenContainerRoots = new HashSet<Type>();
            foreach (var iface in plugInType.GetInterfaces())
            {
                if (iface.GetCustomAttribute<PlugInPointAttribute>() is not null)
                {
                    var closedMethod = RegisterPlugInMethod.MakeGenericMethod(iface, plugInType);
                    closedMethod.Invoke(this, null);
                    continue;
                }

                var rootContainer = FindCustomPlugInContainerRoot(iface);
                if (rootContainer is not null && seenContainerRoots.Add(rootContainer))
                {
                    var closedMethod = RegisterPlugInMethod.MakeGenericMethod(rootContainer, plugInType);
                    closedMethod.Invoke(this, null);
                }
            }
        }

        private void RegisterPlugInType(Type plugInType)
        {
            lock (this._activationLock)
            {
                this._knownPlugIns[plugInType.GUID] = plugInType;
            }
        }

        private object? GetOrCreatePlugInInstance(Type plugInType)
        {
            if (_isBatchRegistering && _lastCreatedPlugIn is not null && _lastCreatedPlugIn.GetType() == plugInType)
            {
                return _lastCreatedPlugIn;
            }

            try
            {
                var instance = this.CreateInstanceWithManagerServices(plugInType);
                if (_isBatchRegistering)
                {
                    _lastCreatedPlugIn = instance;
                }

                return instance;
            }
            catch (Exception ex)
            {
                this._logger.LogError(ex, "Failed to create plug-in instance of type {PlugInType}.", plugInType.FullName);
                return null;
            }
        }

        private object CreateInstanceWithManagerServices(Type targetType)
        {
            using var serviceContainer = new ServiceContainer(this._serviceProvider);
            serviceContainer.AddService(typeof(PlugInManager), this);
            serviceContainer.AddService(typeof(ILoggerFactory), this._loggerFactory);
            return ActivatorUtilities.CreateInstance(serviceContainer, targetType);
        }

        private IPlugInContainer<TPlugInInterface> GetOrCreatePlugInPointContainer<TPlugInInterface>()
            where TPlugInInterface : class
        {
            var interfaceType = typeof(TPlugInInterface);
            lock (this._plugInPointsLock)
            {
                if (this._plugInPoints.TryGetValue(interfaceType, out var existing))
                {
                    if (existing is IPlugInContainer<TPlugInInterface> typedContainer)
                    {
                        return typedContainer;
                    }

                    throw new InvalidPlugInProxyException(
                        $"Existing plug-in point entry for '{interfaceType.FullName}' is of type '{existing.GetType().FullName}' and does not implement '{typeof(IPlugInContainer<TPlugInInterface>).FullName}'.",
                        existing.GetType(),
                        typeof(IPlugInContainer<TPlugInInterface>));
                }

                IPlugInContainer<TPlugInInterface> created;
                if (TryGetStrategyKeyType(interfaceType, out var keyType))
                {
                    var providerType = typeof(StrategyPlugInProvider<,>).MakeGenericType(keyType!, interfaceType);
                    created = (IPlugInContainer<TPlugInInterface>)this.CreateInstanceWithManagerServices(providerType);
                }
                else if (PlugInProxyRegistry.TryCreate<TPlugInInterface>(this, out var registeredProxy) && registeredProxy is not null)
                {
                    created = registeredProxy;
                }
                else
                {
                    created = BroadcastProxyEmitter.CreateProxy<TPlugInInterface>(this, this._loggerFactory);
                }

                this._plugInPoints[interfaceType] = created;
                return created;
            }
        }

        private void ReadConfiguration(PlugInConfiguration configuration)
        {
            ArgumentNullException.ThrowIfNull(configuration);

            Type? plugInType;
            lock (this._activationLock)
            {
                this._knownPlugIns.TryGetValue(configuration.TypeId, out plugInType);
            }

            if (plugInType is null)
            {
                if (!string.IsNullOrWhiteSpace(configuration.ExternalAssemblyName))
                {
                    this._logger.LogWarning(
                        "External plug-in assembly loading is disabled in HNMO.Core.PlugIns; skipping {Configuration}.",
                        configuration);
                }
                else if (!string.IsNullOrWhiteSpace(configuration.CustomPlugInSource))
                {
                    this._logger.LogWarning(
                        "Runtime compilation of CustomPlugInSource is disabled in HNMO.Core.PlugIns; skipping {Configuration}.",
                        configuration);
                }

                this._logger.LogWarning("Unknown plug-in type id {TypeId} referenced by configuration {Configuration}.", configuration.TypeId, configuration);
                return;
            }

            if (configuration.IsActive)
            {
                this.ActivatePlugIn(plugInType);
            }
            else
            {
                this.DeactivatePlugIn(plugInType);
            }

            this.ConfigurePlugIn(plugInType, configuration);
            configuration.PropertyChanged += this.OnConfigurationPropertyChanged;

            lock (this._activationLock)
            {
                this._observedConfigurations.Add(configuration);
            }
        }

        private void OnConfigurationPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (sender is not PlugInConfiguration configuration)
            {
                return;
            }

            Type? plugInType;
            lock (this._activationLock)
            {
                if (!this._knownPlugIns.TryGetValue(configuration.TypeId, out plugInType))
                {
                    return;
                }
            }

            if (string.Equals(e.PropertyName, nameof(PlugInConfiguration.IsActive), StringComparison.Ordinal))
            {
                if (configuration.IsActive)
                {
                    this.ActivatePlugIn(plugInType);
                    if (this.IsPlugInActive(plugInType))
                    {
                        this.ConfigurePlugIn(plugInType, configuration);
                    }
                }
                else
                {
                    this.DeactivatePlugIn(plugInType);
                }
            }
            else if (string.Equals(e.PropertyName, nameof(PlugInConfiguration.CustomConfiguration), StringComparison.Ordinal))
            {
                this.ConfigurePlugIn(plugInType, configuration);
            }
        }

        private void DeactivatePlugInInternal(Guid plugInTypeId, bool blockedByPolicy)
        {
            lock (this._activationLock)
            {
                if (!this._knownPlugIns.TryGetValue(plugInTypeId, out var plugInType))
                {
                    return;
                }

                if (blockedByPolicy)
                {
                    this._blockedByPolicy.Add(plugInTypeId);
                }
                else
                {
                    this._blockedByPolicy.Remove(plugInTypeId);
                }

                if (this._activePlugIns.Remove(plugInTypeId))
                {
                    this.PlugInDeactivated?.Invoke(this, new PlugInEventArgs(plugInType));
                }
            }
        }

        private bool IsPlugInAllowedByPolicy(Guid plugInTypeId)
        {
            var gate = Volatile.Read(ref this._isPlugInAllowed);
            return gate is null || gate(plugInTypeId);
        }

        private PlugInConfiguration? FindLatestObservedConfigurationUnsafe(Guid plugInTypeId)
        {
            for (var i = this._observedConfigurations.Count - 1; i >= 0; i--)
            {
                var candidate = this._observedConfigurations[i];
                if (candidate.TypeId == plugInTypeId)
                {
                    return candidate;
                }
            }

            return null;
        }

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
    }
}
