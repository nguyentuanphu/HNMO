// <copyright file="PlugInInterfaces.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.PlugIns
{
    using System;
    using System.Collections.Generic;

    /// <summary>
    /// Holds known and active plug-in instances for a single plug-in point or container.
    /// </summary>
    /// <typeparam name="TPlugIn">The plug-in interface type.</typeparam>
    public interface IPlugInContainer<TPlugIn>
        where TPlugIn : class
    {
        /// <summary>
        /// Gets a point-in-time view of currently active plug-in instances.
        /// </summary>
        IEnumerable<TPlugIn> ActivePlugIns { get; }

        /// <summary>
        /// Adds a plug-in instance to this container.
        /// </summary>
        /// <param name="plugIn">The plug-in instance.</param>
        /// <param name="isActive">Whether the instance starts active.</param>
        void AddPlugIn(TPlugIn plugIn, bool isActive);
    }

    /// <summary>
    /// Provides lookup of the currently effective plug-in for a specialized interface under <typeparamref name="TPlugIn"/>.
    /// </summary>
    /// <typeparam name="TPlugIn">The root custom plug-in interface type.</typeparam>
    public interface ICustomPlugInContainer<in TPlugIn>
        where TPlugIn : class
    {
        /// <summary>
        /// Gets the currently effective plug-in implementing <typeparamref name="T"/>, or <see langword="null"/>.
        /// </summary>
        /// <typeparam name="T">The specialized plug-in interface type.</typeparam>
        /// <returns>The effective instance, or <see langword="null"/> if none is active.</returns>
        T? GetPlugIn<T>()
            where T : class, TPlugIn;
    }

    /// <summary>
    /// Exposes an assembly's plug-in registrations in definition order.
    /// </summary>
    public interface IPlugInRegistry
    {
        /// <summary>
        /// Gets the ordered list of plug-in registrations.
        /// </summary>
        IReadOnlyList<PlugInRegistration> PlugIns { get; }
    }

    /// <summary>
    /// Represents a single plug-in class registration action emitted by a registry.
    /// </summary>
    /// <param name="Type">The concrete plug-in type.</param>
    /// <param name="Register">The registration callback invoked against a <see cref="PlugInManager"/>.</param>
    public sealed record PlugInRegistration(Type Type, Action<PlugInManager> Register);

    /// <summary>
    /// Base interface for keyed strategy plug-ins.
    /// </summary>
    /// <typeparam name="TKey">The strategy key type.</typeparam>
    public interface IStrategyPlugIn<out TKey>
    {
        /// <summary>
        /// Gets the key identifying this strategy.
        /// </summary>
        TKey Key { get; }
    }

    /// <summary>
    /// Exposes currently effective strategy plug-ins by key.
    /// </summary>
    /// <typeparam name="TKey">The strategy key type.</typeparam>
    /// <typeparam name="TStrategy">The strategy interface type.</typeparam>
    public interface IStrategyPlugInProvider<in TKey, out TStrategy>
        where TKey : notnull
        where TStrategy : class, IStrategyPlugIn<TKey>
    {
        /// <summary>
        /// Gets a snapshot collection of the currently effective strategies.
        /// </summary>
        IReadOnlyCollection<TStrategy> AvailableStrategies { get; }

        /// <summary>
        /// Gets the currently effective strategy for <paramref name="key"/>, or <see langword="null"/> when absent.
        /// </summary>
        /// <param name="key">The strategy key.</param>
        /// <returns>The effective strategy, or <see langword="null"/>.</returns>
        TStrategy? this[TKey key] { get; }
    }

    /// <summary>
    /// Implemented by plug-ins that accept a JSON-persisted typed configuration object.
    /// </summary>
    /// <typeparam name="TCustomConfig">The configuration model type.</typeparam>
    public interface ISupportCustomConfiguration<TCustomConfig>
        where TCustomConfig : class
    {
        /// <summary>
        /// Gets or sets the plug-in configuration object.
        /// </summary>
        TCustomConfig? Configuration { get; set; }
    }

    /// <summary>
    /// Implemented by plug-ins that can create a default configuration object during database seeding.
    /// </summary>
    public interface ISupportDefaultCustomConfiguration
    {
        /// <summary>
        /// Creates a default configuration object for this plug-in.
        /// </summary>
        /// <returns>The default configuration instance.</returns>
        object CreateDefaultConfig();
    }

    /// <summary>
    /// Marker interface instructing initialization and seeding to default <see cref="PlugInConfiguration.IsActive"/> to <see langword="false"/>.
    /// </summary>
    public interface IDisabledByDefault
    {
    }
}
