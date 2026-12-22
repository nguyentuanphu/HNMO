// <copyright file="PlugInContainerBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.PlugIns
{
    using System;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.ComponentModel;
    using System.Reflection;
    using System.Text.Json.Serialization;
    using System.Threading;
    using System.Threading.Tasks;
    using Microsoft.Extensions.Logging;
    using Nito.AsyncEx;

    /// <summary>
    /// Base class for plug-in point containers and custom plug-in containers.
    /// Maintains copy-on-write active snapshots and releases <see cref="PlugInManager"/> subscriptions on <see cref="Dispose()"/>.
    /// </summary>
    /// <typeparam name="TPlugIn">The plug-in interface type managed by this container.</typeparam>
    public class PlugInContainerBase<TPlugIn> : IPlugInContainer<TPlugIn>, IDisposable
        where TPlugIn : class
    {
        private readonly Dictionary<Type, TPlugIn> _rosterByType = new Dictionary<Type, TPlugIn>();
        private readonly List<TPlugIn> _activeRoster = new List<TPlugIn>();
        private TPlugIn[] _activeSnapshot = Array.Empty<TPlugIn>();
        private int _disposeState;

        /// <summary>
        /// Initializes a new instance of the <see cref="PlugInContainerBase{TPlugIn}"/> class.
        /// </summary>
        /// <param name="manager">The owning plug-in manager.</param>
        /// <param name="loggerFactory">The logger factory used for dispatch and lifecycle diagnostics.</param>
        protected PlugInContainerBase(PlugInManager manager, ILoggerFactory loggerFactory)
        {
            var hostManager = manager ?? throw new ArgumentNullException(nameof(manager));
            var logFactory = loggerFactory ?? throw new ArgumentNullException(nameof(loggerFactory));

            this.Manager = hostManager;
            this.LoggerFactory = logFactory;
            this.Logger = logFactory.CreateLogger(this.GetType());
            this.AttachLifecycleListeners(hostManager);
        }

        /// <inheritdoc />
        public IEnumerable<TPlugIn> ActivePlugIns => Array.AsReadOnly(this.CaptureActiveSnapshot());

        /// <summary>
        /// Gets a value indicating whether this container has been disposed.
        /// </summary>
        protected bool IsDisposed => Volatile.Read(ref this._disposeState) != 0;

        /// <summary>
        /// Gets the owning <see cref="PlugInManager"/>.
        /// </summary>
        protected PlugInManager Manager { get; }

        /// <summary>
        /// Gets the logger factory supplied to this container.
        /// </summary>
        protected ILoggerFactory LoggerFactory { get; }

        /// <summary>
        /// Gets the logger for this container instance.
        /// </summary>
        protected ILogger Logger { get; }

        /// <summary>
        /// Gets the async reader/writer lock protecting known and active plug-in collections.
        /// </summary>
        protected AsyncReaderWriterLock Lock { get; } = new AsyncReaderWriterLock();

        /// <summary>
        /// Gets a point-in-time snapshot of all known plug-in instances in this container.
        /// </summary>
        protected IReadOnlyCollection<TPlugIn> KnownPlugIns => this.CopyKnownRoster();

        /// <inheritdoc />
        public virtual void AddPlugIn(TPlugIn plugIn, bool isActive)
        {
            var member = plugIn ?? throw new ArgumentNullException(nameof(plugIn));
            using var writeLease = this.EnterWriterScope();
            this._rosterByType[member.GetType()] = member;
            if (isActive)
            {
                this.ActivatePlugIn(member);
            }
        }

        /// <inheritdoc />
        public void Dispose()
        {
            this.Dispose(disposing: true);
            GC.SuppressFinalize(obj: this);
        }

        internal IDisposable EnterReaderScope() => this.Lock.ReaderLock();

        internal IDisposable EnterWriterScope() => this.Lock.WriterLock();

        internal void IncludeInActiveRoster(TPlugIn member)
        {
            if (this._activeRoster.Contains(member))
            {
                return;
            }

            this._activeRoster.Add(member);
            this.RefreshActiveSnapshotUnsafe();
        }

        internal void ExcludeFromActiveRoster(TPlugIn member)
        {
            if (this._activeRoster.Remove(member))
            {
                this.RefreshActiveSnapshotUnsafe();
            }
        }

        internal TPlugIn? FindFirstActiveAssignableUnsafe(Type contractType)
        {
            TPlugIn? matchedMember = default;
            var count = this._activeRoster.Count;
            for (var index = 0; index < count; index++)
            {
                var candidate = this._activeRoster[index];
                if (contractType.IsInstanceOfType(candidate))
                {
                    matchedMember = candidate;
                    break;
                }
            }

            return matchedMember;
        }

        internal void PromoteKnownMemberToActive(Type implementationType)
        {
            using var writeLease = this.EnterWriterScope();
            if (this._rosterByType.TryGetValue(implementationType, out var existingMember))
            {
                this.ActivatePlugIn(existingMember);
            }
        }

        /// <summary>
        /// Gets known plug-in instances without acquiring <see cref="Lock"/>. Callers must hold the reader or writer lock.
        /// </summary>
        /// <returns>The live known plug-in values.</returns>
        protected IReadOnlyCollection<TPlugIn> GetKnownPlugInsUnsafe() => this._rosterByType.Values;

        /// <summary>
        /// Gets active plug-in instances implementing <paramref name="interfaceType"/> without acquiring <see cref="Lock"/>.
        /// Callers must hold the reader or writer lock.
        /// </summary>
        /// <param name="interfaceType">The specialized interface type to filter by.</param>
        /// <returns>Matching active plug-in instances.</returns>
        protected IReadOnlyList<TPlugIn> GetActivePlugInsOfUnsafe(Type interfaceType)
        {
            var total = this._activeRoster.Count;
            if (total == 0)
            {
                return Array.Empty<TPlugIn>();
            }

            var filtered = new List<TPlugIn>(capacity: total);
            for (var index = 0; index < total; index++)
            {
                var candidate = this._activeRoster[index];
                if (interfaceType.IsInstanceOfType(candidate))
                {
                    filtered.Add(candidate);
                }
            }

            return filtered;
        }

        /// <summary>
        /// Removes the specified plug-in type from this container's known and active sets.
        /// </summary>
        /// <param name="plugInType">The plug-in type to remove.</param>
        /// <returns>The removed instance, or <see langword="null"/> if not known.</returns>
        protected TPlugIn? RemoveKnownPlugIn(Type plugInType)
        {
            using var writeLease = this.EnterWriterScope();
            if (!this._rosterByType.Remove(plugInType, out var evicted))
            {
                return default;
            }

            this.DeactivatePlugIn(evicted);
            return evicted;
        }

        /// <summary>
        /// Returns whether the specified plug-in type is currently tracked as known by this container.
        /// </summary>
        /// <param name="plugInType">The plug-in type.</param>
        /// <returns><see langword="true"/> if known; otherwise <see langword="false"/>.</returns>
        protected bool ContainsKnownPlugIn(Type plugInType)
        {
            using var readLease = this.EnterReaderScope();
            return this._rosterByType.ContainsKey(plugInType);
        }

        /// <summary>
        /// Activates a known plug-in instance. Must be called while holding the writer lock.
        /// </summary>
        /// <param name="plugIn">The plug-in instance.</param>
        protected virtual void ActivatePlugIn(TPlugIn plugIn) => this.IncludeInActiveRoster(plugIn);

        /// <summary>
        /// Deactivates a known plug-in instance. Must be called while holding the writer lock.
        /// </summary>
        /// <param name="plugIn">The plug-in instance.</param>
        protected virtual void DeactivatePlugIn(TPlugIn plugIn) => this.ExcludeFromActiveRoster(plugIn);

        /// <summary>
        /// Called when the owning manager activates a plug-in type.
        /// </summary>
        /// <param name="plugInType">The activated plug-in type.</param>
        protected virtual void OnPlugInActivated(Type plugInType) => this.PromoteKnownMemberToActive(plugInType);

        /// <summary>
        /// Called when the owning manager deactivates a plug-in type.
        /// </summary>
        /// <param name="plugInType">The deactivated plug-in type.</param>
        protected virtual void OnPlugInDeactivated(Type plugInType)
        {
            using var writeLease = this.EnterWriterScope();
            if (this._rosterByType.TryGetValue(plugInType, out var existingMember))
            {
                this.DeactivatePlugIn(existingMember);
            }
        }

        /// <summary>
        /// Invoked outside the container writer lock when a plug-in's configuration changes.
        /// </summary>
        /// <param name="plugInType">The plug-in type.</param>
        /// <param name="configuration">The updated configuration model.</param>
        protected virtual void OnPlugInConfigurationChanged(Type plugInType, PlugInConfiguration configuration)
        {
            if (!this.TryResolveKnownMember(plugInType, out var targetMember) || targetMember is null)
            {
                return;
            }

            PlugInCustomConfigApplier.TryBindConfiguration(
                targetMember,
                plugInType,
                configuration,
                this.Manager.CustomConfigReferenceHandler);
        }

        /// <summary>
        /// Executes a synchronous broadcast invocation across a point-in-time active snapshot.
        /// </summary>
        /// <param name="stepInvoker">The compiled per-member invocation thunk.</param>
        /// <param name="callArgs">The packed call arguments.</param>
        /// <param name="cancellationGate">The first <see cref="CancelEventArgs"/> parameter, when present.</param>
        protected void ExecuteSyncBroadcast(
            Action<TPlugIn, object?[]> stepInvoker,
            object?[] callArgs,
            CancelEventArgs? cancellationGate)
        {
            var members = this.CaptureActiveSnapshot();
            var cursor = 0;
            while (cursor < members.Length)
            {
                if (IsCancellationRequested(cancellationGate))
                {
                    return;
                }

                var currentMember = members[cursor++];
                try
                {
                    stepInvoker(currentMember, callArgs);
                }
                catch (Exception dispatchFailure)
                {
                    this.RecordMemberDispatchFailure(currentMember, dispatchFailure);
                }
            }
        }

        /// <summary>
        /// Executes an asynchronous <see cref="Task"/> broadcast invocation sequentially across a point-in-time active snapshot.
        /// </summary>
        /// <param name="stepInvoker">The compiled per-member invocation thunk.</param>
        /// <param name="callArgs">The packed call arguments.</param>
        /// <param name="cancellationGate">The first <see cref="CancelEventArgs"/> parameter, when present.</param>
        /// <returns>A <see cref="Task"/> completing once all eligible members finish.</returns>
        protected Task ExecuteTaskBroadcastAsync(
            Func<TPlugIn, object?[], Task> stepInvoker,
            object?[] callArgs,
            CancelEventArgs? cancellationGate)
        {
            var members = this.CaptureActiveSnapshot();
            return members.Length == 0
                ? Task.CompletedTask
                : this.RunTaskBroadcastSequenceAsync(members, stepInvoker, callArgs, cancellationGate);
        }

        /// <summary>
        /// Executes an asynchronous <see cref="ValueTask"/> broadcast invocation sequentially across a point-in-time active snapshot.
        /// </summary>
        /// <param name="stepInvoker">The compiled per-member invocation thunk.</param>
        /// <param name="callArgs">The packed call arguments.</param>
        /// <param name="cancellationGate">The first <see cref="CancelEventArgs"/> parameter, when present.</param>
        /// <returns>A <see cref="ValueTask"/> completing once all eligible members finish.</returns>
        protected ValueTask ExecuteValueTaskBroadcastAsync(
            Func<TPlugIn, object?[], ValueTask> stepInvoker,
            object?[] callArgs,
            CancelEventArgs? cancellationGate)
        {
            var members = this.CaptureActiveSnapshot();
            return members.Length == 0
                ? ValueTask.CompletedTask
                : this.RunValueTaskBroadcastSequenceAsync(members, stepInvoker, callArgs, cancellationGate);
        }

        /// <summary>
        /// Releases manager event subscriptions and optional subclass resources.
        /// </summary>
        /// <param name="disposing"><see langword="true"/> when called from <see cref="Dispose()"/>.</param>
        protected virtual void Dispose(bool disposing)
        {
            var wasAlreadyDisposed = Interlocked.Exchange(ref this._disposeState, value: 1) != 0;
            if (!wasAlreadyDisposed && disposing)
            {
                this.DetachLifecycleListeners(this.Manager);
            }
        }

        private static bool IsCancellationRequested(CancelEventArgs? cancellationGate) =>
            cancellationGate is not null && cancellationGate.Cancel;

        private void AttachLifecycleListeners(PlugInManager hostManager)
        {
            hostManager.PlugInActivated += this.RelayActivatedSignal;
            hostManager.PlugInDeactivated += this.RelayDeactivatedSignal;
            hostManager.PlugInConfigurationChanged += this.RelaySettingsUpdatedSignal;
        }

        private void DetachLifecycleListeners(PlugInManager hostManager)
        {
            hostManager.PlugInActivated -= this.RelayActivatedSignal;
            hostManager.PlugInDeactivated -= this.RelayDeactivatedSignal;
            hostManager.PlugInConfigurationChanged -= this.RelaySettingsUpdatedSignal;
        }

        private TPlugIn[] CaptureActiveSnapshot()
        {
            using var readLease = this.EnterReaderScope();
            return this._activeSnapshot;
        }

        private void RefreshActiveSnapshotUnsafe()
        {
            this._activeSnapshot = this._activeRoster.Count == 0
                ? Array.Empty<TPlugIn>()
                : this._activeRoster.ToArray();
        }

        private TPlugIn[] CopyKnownRoster()
        {
            using var readLease = this.EnterReaderScope();
            var count = this._rosterByType.Count;
            if (count == 0)
            {
                return Array.Empty<TPlugIn>();
            }

            var copy = new TPlugIn[count];
            this._rosterByType.Values.CopyTo(copy, index: 0);
            return copy;
        }

        private bool TryResolveKnownMember(Type implementationType, out TPlugIn? resolved)
        {
            using var readLease = this.EnterReaderScope();
            return this._rosterByType.TryGetValue(implementationType, out resolved);
        }

        private async Task RunTaskBroadcastSequenceAsync(
            TPlugIn[] members,
            Func<TPlugIn, object?[], Task> stepInvoker,
            object?[] callArgs,
            CancelEventArgs? cancellationGate)
        {
            var cursor = 0;
            while (cursor < members.Length)
            {
                if (IsCancellationRequested(cancellationGate))
                {
                    return;
                }

                var currentMember = members[cursor++];
                try
                {
                    var pendingTask = stepInvoker(currentMember, callArgs);
                    if (pendingTask is not null)
                    {
                        await pendingTask.ConfigureAwait(false);
                    }
                }
                catch (Exception dispatchFailure)
                {
                    this.RecordMemberDispatchFailure(currentMember, dispatchFailure);
                }
            }
        }

        private async ValueTask RunValueTaskBroadcastSequenceAsync(
            TPlugIn[] members,
            Func<TPlugIn, object?[], ValueTask> stepInvoker,
            object?[] callArgs,
            CancelEventArgs? cancellationGate)
        {
            var cursor = 0;
            while (cursor < members.Length)
            {
                if (IsCancellationRequested(cancellationGate))
                {
                    return;
                }

                var currentMember = members[cursor++];
                try
                {
                    var pendingStep = stepInvoker(currentMember, callArgs);
                    if (!pendingStep.IsCompletedSuccessfully)
                    {
                        await pendingStep.ConfigureAwait(false);
                    }
                }
                catch (Exception dispatchFailure)
                {
                    this.RecordMemberDispatchFailure(currentMember, dispatchFailure);
                }
            }
        }

        private void RecordMemberDispatchFailure(TPlugIn faultingMember, Exception capturedFault)
        {
            var rootCause = capturedFault is TargetInvocationException { InnerException: { } unwrapped }
                ? unwrapped
                : capturedFault;

            this.Logger.LogError(
                rootCause,
                "Broadcast invocation faulted in {MemberType} within {OwnerContainer}.",
                faultingMember.GetType().FullName,
                this.GetType().Name);
        }

        private void RelayActivatedSignal(object? sender, PlugInEventArgs signal)
        {
            if (!this.IsDisposed)
            {
                this.OnPlugInActivated(signal.PlugInType);
            }
        }

        private void RelayDeactivatedSignal(object? sender, PlugInEventArgs signal)
        {
            if (!this.IsDisposed)
            {
                this.OnPlugInDeactivated(signal.PlugInType);
            }
        }

        private void RelaySettingsUpdatedSignal(object? sender, PlugInConfigurationChangedEventArgs signal)
        {
            if (!this.IsDisposed)
            {
                this.OnPlugInConfigurationChanged(signal.PlugInType, signal.Configuration);
            }
        }
    }

    internal static class PlugInCustomConfigApplier
    {
        private static readonly MethodInfo GenericSetterFactory = typeof(PlugInCustomConfigApplier)
            .GetMethod(nameof(ApplyStronglyTypedConfig), BindingFlags.Static | BindingFlags.NonPublic)!;

        private static readonly ConcurrentDictionary<Type, Action<object, PlugInConfiguration, ReferenceHandler?>?> CompiledBinders =
            new ConcurrentDictionary<Type, Action<object, PlugInConfiguration, ReferenceHandler?>?>();

        public static void TryBindConfiguration(
            object targetInstance,
            Type implementationType,
            PlugInConfiguration rawConfiguration,
            ReferenceHandler? referenceHandler)
        {
            var binder = CompiledBinders.GetOrAdd(implementationType, BuildConfigBinder);
            binder?.Invoke(targetInstance, rawConfiguration, referenceHandler);
        }

        private static Action<object, PlugInConfiguration, ReferenceHandler?>? BuildConfigBinder(Type implementationType)
        {
            return implementationType.GetCustomConfigurationType() is { } configModelType
                ? GenericSetterFactory
                    .MakeGenericMethod(configModelType)
                    .CreateDelegate<Action<object, PlugInConfiguration, ReferenceHandler?>>()
                : default;
        }

        private static void ApplyStronglyTypedConfig<TConfigModel>(
            object targetInstance,
            PlugInConfiguration rawConfiguration,
            ReferenceHandler? referenceHandler)
            where TConfigModel : class
        {
            if (targetInstance is ISupportCustomConfiguration<TConfigModel> configurableTarget)
            {
                configurableTarget.Configuration = rawConfiguration.GetConfiguration<TConfigModel>(referenceHandler);
            }
        }
    }
}
