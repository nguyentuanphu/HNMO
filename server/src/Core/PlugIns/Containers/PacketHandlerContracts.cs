// <copyright file="PacketHandlerContracts.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.PlugIns
{
    using System;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.ComponentModel.Design;
    using System.Linq;
    using System.Reflection;
    using System.Runtime.InteropServices;
    using System.Threading.Tasks;
    using Microsoft.Extensions.DependencyInjection;
    using Microsoft.Extensions.Logging;

    /// <summary>
    /// Declares the parent group packet opcode for an <see cref="ISubPacketHandlerPlugIn"/>.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = false)]
    public sealed class BelongsToGroupAttribute : Attribute
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="BelongsToGroupAttribute"/> class.
        /// </summary>
        /// <param name="groupKey">The parent group packet opcode.</param>
        public BelongsToGroupAttribute(byte groupKey)
        {
            this.GroupKey = groupKey;
        }

        /// <summary>
        /// Gets the parent group packet opcode.
        /// </summary>
        public byte GroupKey { get; }
    }

    /// <summary>
    /// Base contract for byte-keyed packet and sub-packet handler plug-ins.
    /// </summary>
    public interface IPacketHandlerPlugInBase : IStrategyPlugIn<byte>
    {
        /// <summary>
        /// Gets a value indicating whether unencrypted packets (<c>header &lt; 0xC3</c>) must be rejected.
        /// </summary>
        bool IsEncryptionExpected { get; }

        /// <summary>
        /// Handles an incoming packet.
        /// </summary>
        /// <param name="player">The player session context.</param>
        /// <param name="packet">The raw packet buffer.</param>
        /// <returns>A <see cref="ValueTask"/> completing when handling finishes.</returns>
        ValueTask HandlePacketAsync(object player, Memory<byte> packet);
    }

    /// <summary>
    /// Root custom container interface for top-level packet handler plug-ins.
    /// </summary>
    [Guid("DB9741B7-D4D7-4AB6-8179-E770C5EE38CE")]
    [CustomPlugInContainer("Packet Handler Plug-Ins", "Byte-keyed main packet handler plug-ins.")]
    public interface IPacketHandlerPlugIn : IPacketHandlerPlugInBase
    {
    }

    /// <summary>
    /// Root custom container interface for group sub-packet handler plug-ins.
    /// </summary>
    [Guid("FE1F03E3-5214-4C99-B537-FCC0555EAB06")]
    [CustomPlugInContainer("Sub-Packet Handler Plug-Ins", "Byte-keyed group sub-packet handler plug-ins.")]
    public interface ISubPacketHandlerPlugIn : IPacketHandlerPlugInBase
    {
    }

    /// <summary>
    /// Version-preference comparison extensions for packet handlers.
    /// </summary>
    public static class PacketHandlerPlugInExtensions
    {
        /// <summary>
        /// Determines whether <paramref name="currentlyActivePlugIn"/> is preferred over <paramref name="newPlugIn"/>
        /// based strictly on <see cref="MinimumClientAttribute"/> (<c>&gt; 0</c>).
        /// Exact contract spelling preserved from spec v1.1.
        /// </summary>
        /// <param name="currentlyActivePlugIn">The currently effective handler.</param>
        /// <param name="newPlugIn">The candidate handler.</param>
        /// <returns><see langword="true"/> if the current handler takes precedence; otherwise <see langword="false"/>.</returns>
        public static bool IsPreferedTo(this IPacketHandlerPlugInBase currentlyActivePlugIn, IPacketHandlerPlugInBase newPlugIn)
        {
            ArgumentNullException.ThrowIfNull(currentlyActivePlugIn);
            ArgumentNullException.ThrowIfNull(newPlugIn);

            var currentMin = currentlyActivePlugIn.GetType().GetCustomAttribute<MinimumClientAttribute>(inherit: false)?.Client ?? default;
            var newMin = newPlugIn.GetType().GetCustomAttribute<MinimumClientAttribute>(inherit: false)?.Client ?? default;
            return currentMin.CompareTo(newMin) > 0;
        }
    }

    /// <summary>
    /// Client-version-aware container for byte-keyed packet handlers.
    /// Stateless handlers are cached process-wide; handlers requiring <see cref="IClientVersionProvider"/>
    /// are owned per container and disposed with it.
    /// </summary>
    /// <typeparam name="THandler">The packet handler interface type.</typeparam>
    public class PacketHandlerPlugInContainer<THandler> : StrategyPlugInProvider<byte, THandler>
        where THandler : class, IPacketHandlerPlugInBase
    {
        private static readonly ConcurrentDictionary<Type, THandler> CachedHandlers = new();

        private readonly IClientVersionProvider _clientVersionProvider;
        private readonly IServiceProvider? _serviceProvider;
        private readonly Func<Type, bool>? _typeFilter;
        private readonly HashSet<THandler> _ownedHandlers = new();
        private readonly object _ownedLock = new();

        /// <summary>
        /// Initializes a new instance of the <see cref="PacketHandlerPlugInContainer{THandler}"/> class.
        /// Callers invoke <see cref="Initialize"/> explicitly after construction.
        /// </summary>
        /// <param name="clientVersionProvider">The client version provider.</param>
        /// <param name="manager">The owning plug-in manager.</param>
        /// <param name="loggerFactory">The logger factory.</param>
        /// <param name="serviceProvider">Optional parent service provider.</param>
        /// <param name="typeFilter">Optional additional filter predicate for candidate handler types.</param>
        public PacketHandlerPlugInContainer(
            IClientVersionProvider clientVersionProvider,
            PlugInManager manager,
            ILoggerFactory loggerFactory,
            IServiceProvider? serviceProvider = null,
            Func<Type, bool>? typeFilter = null)
            : base(manager, loggerFactory)
        {
            this._clientVersionProvider = clientVersionProvider ?? throw new ArgumentNullException(nameof(clientVersionProvider));
            this._serviceProvider = serviceProvider;
            this._typeFilter = typeFilter;
            this._clientVersionProvider.ClientVersionChanged += this.OnClientVersionChanged;
        }

        /// <summary>
        /// Populates this container from active known plug-ins matching client version and optional group filters.
        /// </summary>
        public void Initialize()
        {
            foreach (var plugInType in this.Manager.GetKnownPlugInsOf<THandler>())
            {
                if (this.Manager.IsPlugInActive(plugInType) && !this.ContainsKnownPlugIn(plugInType))
                {
                    this.CreatePlugInIfSuitable(plugInType);
                }
            }
        }

        /// <summary>
        /// Dispatches a packet using the standard opcode index (<c>header % 2 == 1 ? 2 : 3</c>)
        /// and rejects unencrypted packets (<c>header &lt; 0xC3</c>) when required by the handler.
        /// </summary>
        /// <param name="player">The player session context.</param>
        /// <param name="packet">The raw packet buffer.</param>
        /// <returns>A <see cref="ValueTask"/> completing when dispatch finishes or the packet is dropped.</returns>
        public ValueTask HandlePacketAsync(object player, Memory<byte> packet)
        {
            return this.DispatchByIndexAsync(player, packet, oddOffset: 2, evenOffset: 3);
        }

        /// <summary>
        /// Dispatches a packet using custom header-parity opcode offsets.
        /// </summary>
        /// <param name="player">The player session context.</param>
        /// <param name="packet">The raw packet buffer.</param>
        /// <param name="oddOffset">The opcode byte offset for odd headers (<c>0xC1</c>, <c>0xC3</c>).</param>
        /// <param name="evenOffset">The opcode byte offset for even headers (<c>0xC2</c>, <c>0xC4</c>).</param>
        /// <returns>A <see cref="ValueTask"/> completing when dispatch finishes or the packet is dropped.</returns>
        internal async ValueTask DispatchByIndexAsync(object player, Memory<byte> packet, int oddOffset, int evenOffset)
        {
            if (packet.Length == 0)
            {
                return;
            }

            var header = packet.Span[0];
            var typeIndex = (header % 2 == 1) ? oddOffset : evenOffset;
            if (packet.Length <= typeIndex)
            {
                return;
            }

            var handler = this[packet.Span[typeIndex]];
            if (handler is null)
            {
                return;
            }

            if (handler.IsEncryptionExpected && header < 0xC3)
            {
                this.Logger.LogWarning(
                    "Dropping unencrypted packet (header 0x{Header:X2}) for handler {HandlerType} requiring encryption.",
                    header,
                    handler.GetType().FullName);
                return;
            }

            await handler.HandlePacketAsync(player, packet).ConfigureAwait(false);
        }

        /// <inheritdoc />
        protected override void ActivatePlugIn(THandler plugIn)
        {
            var current = this.GetEffectiveStrategyUnsafe(plugIn.Key);
            if (current is not null && !ReferenceEquals(current, plugIn))
            {
                if (current.IsPreferedTo(plugIn))
                {
                    return;
                }

                base.DeactivatePlugIn(current);
            }

            base.ActivatePlugIn(plugIn);
            this.SetEffectivePlugin(plugIn);
        }

        /// <inheritdoc />
        protected override void DeactivatePlugIn(THandler plugIn)
        {
            base.DeactivatePlugIn(plugIn);
            if (this.GetEffectiveStrategyUnsafe(plugIn.Key) is not null)
            {
                return;
            }

            var replacement = this.GetKnownPlugInsUnsafe()
                .Where(candidate =>
                    candidate.Key == plugIn.Key
                    && !ReferenceEquals(candidate, plugIn)
                    && this.Manager.IsPlugInActive(candidate.GetType()))
                .OrderByDescending(static candidate => GetMinimumClient(candidate.GetType()))
                .FirstOrDefault();

            if (replacement is not null)
            {
                base.ActivatePlugIn(replacement);
                this.SetEffectivePlugin(replacement);
            }
        }

        /// <inheritdoc />
        protected override void OnPlugInActivated(Type plugInType)
        {
            if (typeof(THandler).IsAssignableFrom(plugInType) && !this.ContainsKnownPlugIn(plugInType))
            {
                this.CreatePlugInIfSuitable(plugInType);
                return;
            }

            base.OnPlugInActivated(plugInType);
        }

        /// <inheritdoc />
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                this._clientVersionProvider.ClientVersionChanged -= this.OnClientVersionChanged;

                THandler[] ownedSnapshot;
                lock (this._ownedLock)
                {
                    ownedSnapshot = this._ownedHandlers.ToArray();
                    this._ownedHandlers.Clear();
                }

                foreach (var handler in ownedSnapshot)
                {
                    if (handler is IDisposable disposable)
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

        private static bool IsStatelessHandler(Type handlerType)
        {
            return handlerType.GetConstructors()
                .Any(static ctor => ctor.GetParameters().All(static p => p.ParameterType != typeof(IClientVersionProvider)));
        }

        private void CreatePlugInIfSuitable(Type plugInType)
        {
            if (this._typeFilter is not null && !this._typeFilter(plugInType))
            {
                return;
            }

            if (!this._clientVersionProvider.ClientVersion.IsPlugInSuitable(plugInType))
            {
                return;
            }

            try
            {
                THandler handler;
                if (IsStatelessHandler(plugInType))
                {
                    handler = CachedHandlers.GetOrAdd(plugInType, type =>
                    {
                        // It isn't disposed, because it would dispose the logger factory of the whole server.
                        var serviceContainer = new ServiceContainer(this._serviceProvider);
                        serviceContainer.AddService(typeof(PlugInManager), this.Manager);
                        serviceContainer.AddService(typeof(ILoggerFactory), this.LoggerFactory);
                        return (THandler)ActivatorUtilities.CreateInstance(serviceContainer, type);
                    });
                }
                else
                {
                    // It isn't disposed, because it would dispose the logger factory of the whole server.
                    var serviceContainer = new ServiceContainer(this._serviceProvider);
                    serviceContainer.AddService(typeof(PlugInManager), this.Manager);
                    serviceContainer.AddService(typeof(ILoggerFactory), this.LoggerFactory);
                    serviceContainer.AddService(typeof(IClientVersionProvider), this._clientVersionProvider);
                    handler = (THandler)ActivatorUtilities.CreateInstance(serviceContainer, plugInType);
                    lock (this._ownedLock)
                    {
                        this._ownedHandlers.Add(handler);
                    }
                }

                this.AddPlugIn(handler, isActive: true);
            }
            catch (Exception ex)
            {
                this.Logger.LogError(ex, "Failed to create packet handler plug-in {PlugInType}.", plugInType.FullName);
            }
        }

        private void OnClientVersionChanged(object? sender, EventArgs e)
        {
            if (this.IsDisposed)
            {
                return;
            }

            var currentVersion = this._clientVersionProvider.ClientVersion;
            foreach (var handler in this.KnownPlugIns)
            {
                if (!currentVersion.IsPlugInSuitable(handler.GetType()))
                {
                    this.RemoveKnownPlugIn(handler.GetType());
                    this.DisposeIfOwned(handler);
                }
            }

            this.Initialize();
        }

        private void DisposeIfOwned(THandler handler)
        {
            bool wasOwned;
            lock (this._ownedLock)
            {
                wasOwned = this._ownedHandlers.Remove(handler);
            }

            if (wasOwned && handler is IDisposable disposable)
            {
                disposable.Dispose();
            }
        }
    }

    /// <summary>
    /// Base class for packet handlers that delegate sub-opcodes to <see cref="ISubPacketHandlerPlugIn"/>
    /// instances decorated with a matching <see cref="BelongsToGroupAttribute"/>.
    /// </summary>
    public abstract class GroupPacketHandlerPlugIn : IPacketHandlerPlugIn, IDisposable
    {
        private readonly PacketHandlerPlugInContainer<ISubPacketHandlerPlugIn> _subHandlers;

        /// <summary>
        /// Initializes a new instance of the <see cref="GroupPacketHandlerPlugIn"/> class.
        /// </summary>
        /// <param name="clientVersionProvider">The client version provider.</param>
        /// <param name="manager">The owning plug-in manager.</param>
        /// <param name="loggerFactory">The logger factory.</param>
        /// <param name="serviceProvider">Optional parent service provider.</param>
        protected GroupPacketHandlerPlugIn(
            IClientVersionProvider clientVersionProvider,
            PlugInManager manager,
            ILoggerFactory loggerFactory,
            IServiceProvider? serviceProvider = null)
        {
            this._subHandlers = new PacketHandlerPlugInContainer<ISubPacketHandlerPlugIn>(
                clientVersionProvider,
                manager,
                loggerFactory,
                serviceProvider,
                type => type.GetCustomAttribute<BelongsToGroupAttribute>(inherit: false)?.GroupKey == this.Key);
            this._subHandlers.Initialize();
        }

        /// <inheritdoc />
        public abstract byte Key { get; }

        /// <inheritdoc />
        public virtual bool IsEncryptionExpected => false;

        /// <summary>
        /// Gets the sub-packet handler strategy provider for this group.
        /// </summary>
        public IStrategyPlugInProvider<byte, ISubPacketHandlerPlugIn> SubHandlers => this._subHandlers;

        /// <inheritdoc />
        public virtual ValueTask HandlePacketAsync(object player, Memory<byte> packet)
        {
            return this._subHandlers.DispatchByIndexAsync(player, packet, oddOffset: 3, evenOffset: 4);
        }

        /// <inheritdoc />
        public void Dispose()
        {
            this.Dispose(disposing: true);
            GC.SuppressFinalize(this);
        }

        /// <summary>
        /// Disposes the underlying sub-packet handler container.
        /// </summary>
        /// <param name="disposing"><see langword="true"/> when called from <see cref="Dispose()"/>.</param>
        protected virtual void Dispose(bool disposing)
        {
            if (disposing)
            {
                this._subHandlers.Dispose();
            }
        }
    }
}
