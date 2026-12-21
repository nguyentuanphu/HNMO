// <copyright file="PlugInContainerBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.PlugIns
{
    using System;
    using System.Collections.Generic;
    using System.ComponentModel;
    using System.Linq;
    using System.Reflection;
    using System.Threading;
    using System.Threading.Tasks;
    using Microsoft.Extensions.Logging;
    using Nito.AsyncEx;

    /// <summary>
    /// Base class for plug-in point containers and custom plug-in containers.
    /// Subscribes to <see cref="PlugInManager"/> lifecycle events and releases subscriptions on <see cref="Dispose()"/>.
    /// </summary>
    /// <typeparam name="TPlugIn">The plug-in interface type managed by this container.</typeparam>
    public class PlugInContainerBase<TPlugIn> : IPlugInContainer<TPlugIn>, IDisposable
        where TPlugIn : class
    {
        private readonly Dictionary<Type, TPlugIn> _knownPlugInsByType = new();
        private readonly List<TPlugIn> _activePlugIns = new();
        private int _isDisposed;

        /// <summary>
        /// Initializes a new instance of the <see cref="PlugInContainerBase{TPlugIn}"/> class.
        /// </summary>
        /// <param name="manager">The owning plug-in manager.</param>
        /// <param name="loggerFactory">The logger factory used for dispatch and lifecycle diagnostics.</param>
        protected PlugInContainerBase(PlugInManager manager, ILoggerFactory loggerFactory)
        {
            this.Manager = manager ?? throw new ArgumentNullException(nameof(manager));
            this.LoggerFactory = loggerFactory ?? throw new ArgumentNullException(nameof(loggerFactory));
            this.Logger = loggerFactory.CreateLogger(this.GetType());

            this.Manager.PlugInActivated += this.HandlePlugInActivated;
            this.Manager.PlugInDeactivated += this.HandlePlugInDeactivated;
            this.Manager.PlugInConfigurationChanged += this.HandlePlugInConfigurationChanged;
        }

        /// <inheritdoc />
        public IEnumerable<TPlugIn> ActivePlugIns => this.SnapshotActivePlugIns();

        /// <summary>
        /// Gets a value indicating whether this container has been disposed.
        /// </summary>
        protected bool IsDisposed => Volatile.Read(ref this._isDisposed) != 0;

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
        protected AsyncReaderWriterLock Lock { get; } = new();

        /// <summary>
        /// Gets a point-in-time snapshot of all known plug-in instances in this container.
        /// </summary>
        protected IReadOnlyCollection<TPlugIn> KnownPlugIns
        {
            get
            {
                using (this.Lock.ReaderLock())
                {
                    return this._knownPlugInsByType.Values.ToArray();
                }
            }
        }

        /// <inheritdoc />
        public virtual void AddPlugIn(TPlugIn plugIn, bool isActive)
        {
            ArgumentNullException.ThrowIfNull(plugIn);

            using (this.Lock.WriterLock())
            {
                this._knownPlugInsByType[plugIn.GetType()] = plugIn;
                if (isActive)
                {
                    this.ActivatePlugIn(plugIn);
                }
            }
        }

        /// <inheritdoc />
        public void Dispose()
        {
            this.Dispose(disposing: true);
            GC.SuppressFinalize(this);
        }

        /// <summary>
        /// Captures a point-in-time snapshot array of currently active plug-in instances.
        /// </summary>
        /// <returns>An array containing the active instances in registration order.</returns>
        protected TPlugIn[] SnapshotActivePlugIns()
        {
            using (this.Lock.ReaderLock())
            {
                return this._activePlugIns.Count == 0 ? Array.Empty<TPlugIn>() : this._activePlugIns.ToArray();
            }
        }

        /// <summary>
        /// Captures a snapshot of currently active plug-in instances implementing <paramref name="interfaceType"/>.
        /// </summary>
        /// <param name="interfaceType">The specialized interface type to filter by.</param>
        /// <returns>Matching active plug-in instances.</returns>
        protected IReadOnlyList<TPlugIn> SnapshotActivePlugInsOf(Type interfaceType)
        {
            using (this.Lock.ReaderLock())
            {
                return this._activePlugIns.Where(p => interfaceType.IsInstanceOfType(p)).ToArray();
            }
        }

        /// <summary>
        /// Gets known plug-in instances without acquiring <see cref="Lock"/>. Callers must hold the reader or writer lock.
        /// </summary>
        /// <returns>The live known plug-in values.</returns>
        protected IReadOnlyCollection<TPlugIn> GetKnownPlugInsUnsafe()
        {
            return this._knownPlugInsByType.Values;
        }

        /// <summary>
        /// Gets active plug-in instances implementing <paramref name="interfaceType"/> without acquiring <see cref="Lock"/>.
        /// Callers must hold the reader or writer lock.
        /// </summary>
        /// <param name="interfaceType">The specialized interface type to filter by.</param>
        /// <returns>Matching active plug-in instances.</returns>
        protected IReadOnlyList<TPlugIn> GetActivePlugInsOfUnsafe(Type interfaceType)
        {
            return this._activePlugIns.Where(p => interfaceType.IsInstanceOfType(p)).ToArray();
        }

        /// <summary>
        /// Removes the specified plug-in type from this container's known and active sets.
        /// </summary>
        /// <param name="plugInType">The plug-in type to remove.</param>
        /// <returns>The removed instance, or <see langword="null"/> if not known.</returns>
        protected TPlugIn? RemoveKnownPlugIn(Type plugInType)
        {
            using (this.Lock.WriterLock())
            {
                if (!this._knownPlugInsByType.Remove(plugInType, out var removed))
                {
                    return null;
                }

                this.DeactivatePlugIn(removed);
                return removed;
            }
        }

        /// <summary>
        /// Returns whether the specified plug-in type is currently tracked as known by this container.
        /// </summary>
        /// <param name="plugInType">The plug-in type.</param>
        /// <returns><see langword="true"/> if known; otherwise <see langword="false"/>.</returns>
        protected bool ContainsKnownPlugIn(Type plugInType)
        {
            using (this.Lock.ReaderLock())
            {
                return this._knownPlugInsByType.ContainsKey(plugInType);
            }
        }

        /// <summary>
        /// Activates a known plug-in instance. Must be called while holding the writer lock.
        /// </summary>
        /// <param name="plugIn">The plug-in instance.</param>
        protected virtual void ActivatePlugIn(TPlugIn plugIn)
        {
            if (!this._activePlugIns.Contains(plugIn))
            {
                this._activePlugIns.Add(plugIn);
            }
        }

        /// <summary>
        /// Deactivates a known plug-in instance. Must be called while holding the writer lock.
        /// </summary>
        /// <param name="plugIn">The plug-in instance.</param>
        protected virtual void DeactivatePlugIn(TPlugIn plugIn)
        {
            this._activePlugIns.Remove(plugIn);
        }

        /// <summary>
        /// Called when the owning manager activates a plug-in type.
        /// </summary>
        /// <param name="plugInType">The activated plug-in type.</param>
        protected virtual void OnPlugInActivated(Type plugInType)
        {
            using (this.Lock.WriterLock())
            {
                if (this._knownPlugInsByType.TryGetValue(plugInType, out var plugIn))
                {
                    this.ActivatePlugIn(plugIn);
                }
            }
        }

        /// <summary>
        /// Called when the owning manager deactivates a plug-in type.
        /// </summary>
        /// <param name="plugInType">The deactivated plug-in type.</param>
        protected virtual void OnPlugInDeactivated(Type plugInType)
        {
            using (this.Lock.WriterLock())
            {
                if (this._knownPlugInsByType.TryGetValue(plugInType, out var plugIn))
                {
                    this.DeactivatePlugIn(plugIn);
                }
            }
        }

        /// <summary>
        /// Invoked outside the container writer lock when a plug-in's configuration changes.
        /// </summary>
        /// <param name="plugInType">The plug-in type.</param>
        /// <param name="configuration">The updated configuration model.</param>
        protected virtual void OnPlugInConfigurationChanged(Type plugInType, PlugInConfiguration configuration)
        {
            TPlugIn? plugIn;
            using (this.Lock.ReaderLock())
            {
                if (!this._knownPlugInsByType.TryGetValue(plugInType, out plugIn))
                {
                    return;
                }
            }

            var supportInterface = plugInType.GetCustomConfigurationSupportInterfaceType();
            if (supportInterface is null)
            {
                return;
            }

            var configType = plugInType.GetCustomConfigurationType();
            if (configType is null)
            {
                return;
            }

            var deserialized = configuration.GetConfiguration(configType, this.Manager.CustomConfigReferenceHandler);
            var property = supportInterface.GetProperty(nameof(ISupportCustomConfiguration<object>.Configuration));
            property?.SetValue(plugIn, deserialized);
        }

        /// <summary>
        /// Dispatches a synchronous broadcast call across a snapshot of active plug-ins.
        /// </summary>
        /// <param name="method">The interface method to invoke.</param>
        /// <param name="args">The boxed invocation arguments.</param>
        /// <param name="cancelArgs">The first <see cref="CancelEventArgs"/> argument, if any.</param>
        protected void DispatchVoid(MethodInfo method, object?[] args, CancelEventArgs? cancelArgs)
        {
            var snapshot = this.SnapshotActivePlugIns();
            for (var i = 0; i < snapshot.Length; i++)
            {
                if (cancelArgs is { Cancel: true })
                {
                    break;
                }

                var plugIn = snapshot[i];
                try
                {
                    method.Invoke(plugIn, args);
                }
                catch (TargetInvocationException ex) when (ex.InnerException is not null)
                {
                    this.LogPlugInError(plugIn, ex.InnerException);
                }
                catch (Exception ex)
                {
                    this.LogPlugInError(plugIn, ex);
                }
            }
        }

        /// <summary>
        /// Dispatches an asynchronous <see cref="Task"/> broadcast call sequentially across a snapshot of active plug-ins.
        /// </summary>
        /// <param name="method">The interface method to invoke.</param>
        /// <param name="args">The boxed invocation arguments.</param>
        /// <param name="cancelArgs">The first <see cref="CancelEventArgs"/> argument, if any.</param>
        /// <returns>A <see cref="Task"/> completing once all eligible plug-ins finish.</returns>
        protected async Task DispatchTaskAsync(MethodInfo method, object?[] args, CancelEventArgs? cancelArgs)
        {
            var snapshot = this.SnapshotActivePlugIns();
            for (var i = 0; i < snapshot.Length; i++)
            {
                if (cancelArgs is { Cancel: true })
                {
                    break;
                }

                var plugIn = snapshot[i];
                try
                {
                    if (method.Invoke(plugIn, args) is Task task)
                    {
                        await task.ConfigureAwait(false);
                    }
                }
                catch (TargetInvocationException ex) when (ex.InnerException is not null)
                {
                    this.LogPlugInError(plugIn, ex.InnerException);
                }
                catch (Exception ex)
                {
                    this.LogPlugInError(plugIn, ex);
                }
            }
        }

        /// <summary>
        /// Dispatches an asynchronous <see cref="ValueTask"/> broadcast call sequentially across a snapshot of active plug-ins.
        /// </summary>
        /// <param name="method">The interface method to invoke.</param>
        /// <param name="args">The boxed invocation arguments.</param>
        /// <param name="cancelArgs">The first <see cref="CancelEventArgs"/> argument, if any.</param>
        /// <returns>A <see cref="ValueTask"/> completing once all eligible plug-ins finish.</returns>
        protected async ValueTask DispatchValueTaskAsync(MethodInfo method, object?[] args, CancelEventArgs? cancelArgs)
        {
            var snapshot = this.SnapshotActivePlugIns();
            for (var i = 0; i < snapshot.Length; i++)
            {
                if (cancelArgs is { Cancel: true })
                {
                    break;
                }

                var plugIn = snapshot[i];
                try
                {
                    if (method.Invoke(plugIn, args) is ValueTask valueTask)
                    {
                        await valueTask.ConfigureAwait(false);
                    }
                }
                catch (TargetInvocationException ex) when (ex.InnerException is not null)
                {
                    this.LogPlugInError(plugIn, ex.InnerException);
                }
                catch (Exception ex)
                {
                    this.LogPlugInError(plugIn, ex);
                }
            }
        }

        /// <summary>
        /// Releases manager event subscriptions and optional subclass resources.
        /// </summary>
        /// <param name="disposing"><see langword="true"/> when called from <see cref="Dispose()"/>.</param>
        protected virtual void Dispose(bool disposing)
        {
            if (Interlocked.Exchange(ref this._isDisposed, 1) != 0)
            {
                return;
            }

            if (disposing)
            {
                this.Manager.PlugInActivated -= this.HandlePlugInActivated;
                this.Manager.PlugInDeactivated -= this.HandlePlugInDeactivated;
                this.Manager.PlugInConfigurationChanged -= this.HandlePlugInConfigurationChanged;
            }
        }

        private void LogPlugInError(TPlugIn plugIn, Exception exception)
        {
            this.Logger.LogError(
                exception,
                "Error executing plug-in {PlugInType} in container {ContainerType}.",
                plugIn.GetType().FullName,
                this.GetType().Name);
        }

        private void HandlePlugInActivated(object? sender, PlugInEventArgs e)
        {
            if (this.IsDisposed)
            {
                return;
            }

            this.OnPlugInActivated(e.PlugInType);
        }

        private void HandlePlugInDeactivated(object? sender, PlugInEventArgs e)
        {
            if (this.IsDisposed)
            {
                return;
            }

            this.OnPlugInDeactivated(e.PlugInType);
        }

        private void HandlePlugInConfigurationChanged(object? sender, PlugInConfigurationChangedEventArgs e)
        {
            if (this.IsDisposed)
            {
                return;
            }

            this.OnPlugInConfigurationChanged(e.PlugInType, e.Configuration);
        }
    }
}
