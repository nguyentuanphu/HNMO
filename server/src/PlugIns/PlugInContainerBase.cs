// <copyright file="PlugInContainerBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.PlugIns;

using System.ComponentModel;
using System.Reflection;
using Microsoft.Extensions.Logging;
using Nito.AsyncEx;

/// <summary>
/// Base class for the implementation of plugin point proxies.
/// </summary>
/// <remarks>
/// It is used by <see cref="PlugInDynamicProxy"/> and compile-time source generators to implement proxies.
/// The container subscribes to the events of its <see cref="PlugInManager"/>, which usually lives as long as the
/// whole server. A container with a shorter lifetime (e.g. one per player) has to be disposed to unsubscribe again,
/// otherwise the manager keeps it and everything it references alive.
/// </remarks>
/// <typeparam name="TPlugIn">The type of the plug in.</typeparam>
/// <seealso cref="IPlugInContainer{TPlugIn}" />
public class PlugInContainerBase<TPlugIn> : IPlugInContainer<TPlugIn>, IDisposable
    where TPlugIn : class
{
    private readonly IList<TPlugIn> _knownPlugIns = new List<TPlugIn>();

    /// <summary>
    /// Initializes a new instance of the <see cref="PlugInContainerBase{TPlugIn}" /> class.
    /// </summary>
    /// <param name="manager">The plugin manager which manages this instance.</param>
    protected PlugInContainerBase(PlugInManager manager)
    {
        this.Manager = manager ?? throw new ArgumentNullException(nameof(manager));
        this.Manager.PlugInActivated += this.OnPlugInActivated;
        this.Manager.PlugInDeactivated += this.OnPlugInDeactivated;
        this.Manager.PlugInConfigurationChanged += this.OnPlugInConfigurationChanged;
    }

    /// <inheritdoc />
    IEnumerable<TPlugIn> IPlugInContainer<TPlugIn>.ActivePlugIns => this.ActivePlugIns;

    /// <summary>
    /// Gets the plugin manager which manages this instance.
    /// </summary>
    protected PlugInManager Manager { get; }

    /// <summary>
    /// Gets the reader writer lock which is used to add and remove plugins.
    /// </summary>
    protected AsyncReaderWriterLock Lock { get; } = new();

    /// <summary>
    /// Gets a value indicating whether this instance is disposed.
    /// </summary>
    protected bool IsDisposed { get; private set; }

    /// <summary>
    /// Gets the currently active plug ins.
    /// </summary>
    /// <value>
    /// The currently active plug ins.
    /// </value>
    protected IList<TPlugIn> ActivePlugIns { get; } = new List<TPlugIn>();

    /// <summary>
    /// Gets the known plug ins.
    /// </summary>
    protected IEnumerable<TPlugIn> KnownPlugIns
    {
        get
        {
            using var l = this.Lock.ReaderLock();
            return this._knownPlugIns.ToList();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        this.Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <inheritdoc />
    /// <exception cref="T:System.Threading.SynchronizationLockException">The current thread has not entered the lock in write mode.</exception>
    /// <exception cref="T:System.Threading.LockRecursionException">The <see cref="P:System.Threading.ReaderWriterLockSlim.RecursionPolicy"></see> property is <see cref="F:System.Threading.LockRecursionPolicy.NoRecursion"></see> and the current thread has already entered the lock in any mode.   -or-   The current thread has entered read mode, so trying to enter the lock in write mode would create the possibility of a deadlock.   -or-   The recursion number would exceed the capacity of the counter. The limit is so large that applications should never encounter it.</exception>
    public void AddPlugIn(TPlugIn plugIn, bool isActive)
    {
        using var l = this.Lock.WriterLock();
        this._knownPlugIns.Add(plugIn);
        if (isActive)
        {
            this.ActivatePlugIn(plugIn);
        }
    }

    /// <summary>
    /// Removes the plug in from the <see cref="KnownPlugIns"/>.
    /// </summary>
    /// <param name="plugIn">The plug in.</param>
    protected void RemovePlugIn(TPlugIn plugIn)
    {
        using var l = this.Lock.WriterLock();
        this._knownPlugIns.Remove(plugIn);
    }

    /// <summary>
    /// Activates the plug in.
    /// </summary>
    /// <param name="plugIn">The plug in.</param>
    protected virtual void ActivatePlugIn(TPlugIn plugIn)
    {
        this.ActivePlugIns.Add(plugIn);
    }

    /// <summary>
    /// Deactivates the plug in.
    /// </summary>
    /// <param name="plugIn">The plug in.</param>
    protected virtual void DeactivatePlugIn(TPlugIn plugIn)
    {
        this.ActivePlugIns.Remove(plugIn);
    }

    /// <summary>
    /// Is called before the plug in of the specified type gets activated.
    /// </summary>
    /// <param name="plugInType">Type of the plug in.</param>
    protected virtual void BeforeActivatePlugInType(Type plugInType)
    {
        // can be overwritten to do additional stuff before activating the type.
    }

    /// <summary>
    /// Is called after the specified plug in has been deactivated.
    /// </summary>
    /// <param name="deactivatedPlugIn">The deactivated plug in.</param>
    protected virtual void AfterDeactivatePlugInType(TPlugIn deactivatedPlugIn)
    {
        // can be overwritten to do additional stuff after deactivating the plugin.
    }

    /// <summary>
    /// Creates a point-in-time snapshot of <see cref="ActivePlugIns"/> under the reader lock.
    /// </summary>
    /// <returns>A snapshot array of currently active plugins.</returns>
    protected TPlugIn[] SnapshotActivePlugIns()
    {
        using var l = this.Lock.ReaderLock();
        return this.ActivePlugIns.Count == 0 ? Array.Empty<TPlugIn>() : this.ActivePlugIns.ToArray();
    }

    /// <summary>
    /// Asynchronously creates a point-in-time snapshot of <see cref="ActivePlugIns"/> under the reader lock.
    /// </summary>
    /// <returns>A snapshot array of currently active plugins.</returns>
    protected async ValueTask<TPlugIn[]> SnapshotActivePlugInsAsync()
    {
        using var l = await this.Lock.ReaderLockAsync().ConfigureAwait(false);
        return this.ActivePlugIns.Count == 0 ? Array.Empty<TPlugIn>() : this.ActivePlugIns.ToArray();
    }

    /// <summary>
    /// Logs an unhandled exception thrown by an invoked plugin so sibling plugins continue running.
    /// </summary>
    /// <param name="plugIn">The plugin that threw.</param>
    /// <param name="exception">The exception thrown.</param>
    protected void LogPlugInError(TPlugIn plugIn, Exception exception)
    {
        this.Manager.Logger.LogError(exception, "Error while invoking plugin {PlugInType} on {ContainerType}.", plugIn.GetType().FullName, this.GetType().Name);
    }

    /// <summary>
    /// Releases the subscriptions to the <see cref="Manager"/>.
    /// </summary>
    /// <param name="disposing"><c>true</c> to release both managed and unmanaged resources; <c>false</c> to release only unmanaged resources.</param>
    protected virtual void Dispose(bool disposing)
    {
        if (this.IsDisposed)
        {
            return;
        }

        this.IsDisposed = true;
        if (disposing)
        {
            this.Manager.PlugInActivated -= this.OnPlugInActivated;
            this.Manager.PlugInDeactivated -= this.OnPlugInDeactivated;
            this.Manager.PlugInConfigurationChanged -= this.OnPlugInConfigurationChanged;
        }
    }

    /// <summary>
    /// Finds the known plugin.
    /// </summary>
    /// <param name="plugInType">Type of the plug in.</param>
    /// <returns>The known plugin, if found. Otherwise, null.</returns>
    protected TPlugIn? FindKnownPlugin(Type plugInType)
    {
        using var l = this.Lock.ReaderLock();
        return this._knownPlugIns.FirstOrDefault(p => p.GetType() == plugInType);
    }

    /// <summary>
    /// Dispatches a synchronous plugin interface method across all active plugins in this container.
    /// </summary>
    /// <param name="interfaceMethod">The interface method being invoked.</param>
    /// <param name="args">The invocation arguments.</param>
    /// <param name="cancelEventArgsIndex">The index of a <see cref="CancelEventArgs"/> argument, or <c>-1</c>.</param>
    protected void DispatchPlugInMethod(MethodInfo interfaceMethod, object?[] args, int cancelEventArgsIndex)
    {
        var cancelArgs = cancelEventArgsIndex >= 0 ? args[cancelEventArgsIndex] as CancelEventArgs : null;
        foreach (var plugIn in this.SnapshotActivePlugIns())
        {
            if (cancelArgs is { Cancel: true })
            {
                break;
            }

            try
            {
                interfaceMethod.Invoke(plugIn, args);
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
    /// Dispatches an asynchronous <see cref="Task"/> plugin interface method across all active plugins in this container.
    /// </summary>
    /// <param name="interfaceMethod">The interface method being invoked.</param>
    /// <param name="args">The invocation arguments.</param>
    /// <param name="cancelEventArgsIndex">The index of a <see cref="CancelEventArgs"/> argument, or <c>-1</c>.</param>
    /// <returns>A task representing the asynchronous dispatch operation.</returns>
    protected Task DispatchPlugInTaskAsync(MethodInfo interfaceMethod, object?[] args, int cancelEventArgsIndex)
        => this.DispatchPlugInCoreAsync(interfaceMethod, args, cancelEventArgsIndex).AsTask();

    /// <summary>
    /// Dispatches an asynchronous <see cref="ValueTask"/> plugin interface method across all active plugins in this container.
    /// </summary>
    /// <param name="interfaceMethod">The interface method being invoked.</param>
    /// <param name="args">The invocation arguments.</param>
    /// <param name="cancelEventArgsIndex">The index of a <see cref="CancelEventArgs"/> argument, or <c>-1</c>.</param>
    /// <returns>A value task representing the asynchronous dispatch operation.</returns>
    protected ValueTask DispatchPlugInValueTaskAsync(MethodInfo interfaceMethod, object?[] args, int cancelEventArgsIndex)
        => this.DispatchPlugInCoreAsync(interfaceMethod, args, cancelEventArgsIndex);

    private async ValueTask DispatchPlugInCoreAsync(MethodInfo interfaceMethod, object?[] args, int cancelEventArgsIndex)
    {
        var cancelArgs = cancelEventArgsIndex >= 0 ? args[cancelEventArgsIndex] as CancelEventArgs : null;
        foreach (var plugIn in await this.SnapshotActivePlugInsAsync().ConfigureAwait(false))
        {
            if (cancelArgs is { Cancel: true })
            {
                break;
            }

            try
            {
                var result = interfaceMethod.Invoke(plugIn, args);
                if (result is Task task)
                {
                    await task.ConfigureAwait(false);
                }
                else if (result is ValueTask valueTask)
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

    private TPlugIn? FindActivePlugin(Type plugInType)
    {
        using var l = this.Lock.ReaderLock();
        return this.ActivePlugIns.FirstOrDefault(p => p.GetType() == plugInType);
    }

    private bool IsEventRelevant(PlugInEventArgs e) => typeof(TPlugIn).IsAssignableFrom(e.PlugInType);

    private void OnPlugInDeactivated(object? sender, PlugInEventArgs e)
    {
        if (!this.IsEventRelevant(e))
        {
            return;
        }

        TPlugIn? plugIn;
        using (this.Lock.WriterLock())
        {
            plugIn = this.ActivePlugIns.FirstOrDefault(p => p.GetType() == e.PlugInType);
            if (plugIn is null)
            {
                return;
            }

            this.DeactivatePlugIn(plugIn);
        }

        this.AfterDeactivatePlugInType(plugIn);
    }

    private void OnPlugInActivated(object? sender, PlugInEventArgs e)
    {
        if (!this.IsEventRelevant(e))
        {
            return;
        }

        this.BeforeActivatePlugInType(e.PlugInType);

        using (this.Lock.WriterLock())
        {
            if (this.ActivePlugIns.Any(p => p.GetType() == e.PlugInType))
            {
                return;
            }

            var plugIn = this._knownPlugIns.FirstOrDefault(p => p.GetType() == e.PlugInType);
            if (plugIn is null)
            {
                return;
            }

            this.ActivatePlugIn(plugIn);
        }
    }

    private void OnPlugInConfigurationChanged(object? sender, PlugInConfigurationChangedEventArgs e)
    {
        if (!this.IsEventRelevant(e))
        {
            return;
        }

        var plugIn = this.FindActivePlugin(e.PlugInType) ?? this.FindKnownPlugin(e.PlugInType);
        if (plugIn is null)
        {
            return;
        }

        if (e.PlugInType.GetCustomConfigurationSupportInterfaceType()
            is { } configSupportInterface)
        {
            var configType = configSupportInterface.GenericTypeArguments[0];
            var typedCustomConfiguration = e.Configuration.GetConfiguration(configType, this.Manager.CustomConfigReferenceHandler);
            configSupportInterface
                .GetProperty(nameof(ISupportCustomConfiguration<object>.Configuration))
                ?.SetMethod
                ?.Invoke(plugIn, new[] { typedCustomConfiguration });
        }
    }
}