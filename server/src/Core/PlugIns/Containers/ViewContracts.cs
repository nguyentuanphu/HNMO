// <copyright file="ViewContracts.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.PlugIns
{
    using System;
    using System.ComponentModel.Design;
    using System.Linq;
    using System.Reflection;
    using Microsoft.Extensions.DependencyInjection;
    using Microsoft.Extensions.Logging;

    /// <summary>
    /// Supplies live <see cref="ClientVersion"/> state and change notifications to client-version-aware containers.
    /// </summary>
    public interface IClientVersionProvider
    {
        /// <summary>
        /// Occurs when <see cref="ClientVersion"/> changes.
        /// </summary>
        event EventHandler? ClientVersionChanged;

        /// <summary>
        /// Gets the current client version.
        /// </summary>
        ClientVersion ClientVersion { get; }
    }

    /// <summary>
    /// Root custom container interface for remote view plug-ins.
    /// Intentionally has no <see cref="System.Runtime.InteropServices.GuidAttribute"/> per spec v1.1 Q5.
    /// </summary>
    [CustomPlugInContainer("View Plug-Ins", "Client-version-aware remote view plug-ins.")]
    public interface IViewPlugIn
    {
    }

    /// <summary>
    /// Selects the highest-version suitable <see cref="IViewPlugIn"/> for each specialized view interface.
    /// </summary>
    public class ViewPlugInContainer : CustomPlugInContainerBase<IViewPlugIn>
    {
        private readonly IClientVersionProvider? _clientVersionProvider;
        private readonly IServiceProvider? _serviceProvider;

        /// <summary>
        /// Initializes a new instance of the <see cref="ViewPlugInContainer"/> class for a fixed client version.
        /// </summary>
        /// <param name="manager">The owning plug-in manager.</param>
        /// <param name="clientVersion">The fixed client version.</param>
        /// <param name="loggerFactory">The logger factory.</param>
        /// <param name="serviceProvider">Optional parent service provider for view instantiation.</param>
        public ViewPlugInContainer(
            PlugInManager manager,
            ClientVersion clientVersion,
            ILoggerFactory loggerFactory,
            IServiceProvider? serviceProvider = null)
            : base(manager, loggerFactory)
        {
            this.Client = clientVersion;
            this._serviceProvider = serviceProvider;
            this.Initialize();
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="ViewPlugInContainer"/> class bound to a live <see cref="IClientVersionProvider"/>.
        /// </summary>
        /// <param name="manager">The owning plug-in manager.</param>
        /// <param name="clientVersionProvider">The client version provider.</param>
        /// <param name="loggerFactory">The logger factory.</param>
        /// <param name="serviceProvider">Optional parent service provider for view instantiation.</param>
        public ViewPlugInContainer(
            PlugInManager manager,
            IClientVersionProvider clientVersionProvider,
            ILoggerFactory loggerFactory,
            IServiceProvider? serviceProvider = null)
            : base(manager, loggerFactory)
        {
            this._clientVersionProvider = clientVersionProvider ?? throw new ArgumentNullException(nameof(clientVersionProvider));
            this._serviceProvider = serviceProvider;
            this.Client = clientVersionProvider.ClientVersion;
            this._clientVersionProvider.ClientVersionChanged += this.OnClientVersionChanged;
            this.Initialize();
        }

        /// <summary>
        /// Gets the active client version used for suitability filtering.
        /// </summary>
        public ClientVersion Client { get; private set; }

        /// <inheritdoc />
        protected override void CreatePlugInIfSuitable(Type plugInType)
        {
            if (!this.Client.IsPlugInSuitable(plugInType))
            {
                return;
            }

            try
            {
                // It isn't disposed, because it would dispose the logger factory of the whole server.
                var serviceContainer = new ServiceContainer(this._serviceProvider);
                serviceContainer.AddService(typeof(PlugInManager), this.Manager);
                serviceContainer.AddService(typeof(ILoggerFactory), this.LoggerFactory);
                if (this._clientVersionProvider is not null)
                {
                    serviceContainer.AddService(typeof(IClientVersionProvider), this._clientVersionProvider);
                }

                var instance = (IViewPlugIn)ActivatorUtilities.CreateInstance(serviceContainer, plugInType);
                this.AddPlugIn(instance, isActive: true);
            }
            catch (Exception ex)
            {
                this.Logger.LogError(ex, "Failed to create view plug-in {PlugInType}.", plugInType.FullName);
            }
        }

        /// <inheritdoc />
        protected override bool IsNewPlugInReplacingOld(IViewPlugIn currentEffectivePlugIn, IViewPlugIn activatedPlugIn)
        {
            var currentMin = GetMinimumClient(currentEffectivePlugIn.GetType());
            var activatedMin = GetMinimumClient(activatedPlugIn.GetType());
            return currentMin.CompareTo(activatedMin) < 0;
        }

        /// <inheritdoc />
        protected override IViewPlugIn? DetermineEffectivePlugIn(Type interfaceType)
        {
            return this.GetActivePlugInsOfUnsafe(interfaceType)
                .OrderByDescending(static p => GetMinimumClient(p.GetType()), ClientVersionDescendingComparer.Instance)
                .FirstOrDefault();
        }

        /// <inheritdoc />
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (this._clientVersionProvider is not null)
                {
                    this._clientVersionProvider.ClientVersionChanged -= this.OnClientVersionChanged;
                }

                foreach (var plugIn in this.KnownPlugIns)
                {
                    if (plugIn is IDisposable disposable)
                    {
                        disposable.Dispose();
                    }
                }
            }

            base.Dispose(disposing);
        }

        private static ClientVersion GetMinimumClient(Type plugInType)
        {
            return plugInType.GetCustomAttribute<MinimumClientAttribute>(inherit: false)?.Client ?? default;
        }

        private void OnClientVersionChanged(object? sender, EventArgs e)
        {
            if (this.IsDisposed || this._clientVersionProvider is null)
            {
                return;
            }

            this.Client = this._clientVersionProvider.ClientVersion;
            foreach (var plugIn in this.KnownPlugIns)
            {
                if (!this.Client.IsPlugInSuitable(plugIn.GetType()))
                {
                    var removed = this.RemoveKnownPlugIn(plugIn.GetType());
                    if (removed is IDisposable disposable)
                    {
                        disposable.Dispose();
                    }
                }
            }

            this.Initialize();
        }

        private sealed class ClientVersionDescendingComparer : System.Collections.Generic.IComparer<ClientVersion>
        {
            public static readonly ClientVersionDescendingComparer Instance = new();

            public int Compare(ClientVersion x, ClientVersion y)
            {
                return x.CompareTo(y);
            }
        }
    }
}
