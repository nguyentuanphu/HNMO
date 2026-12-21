// <copyright file="PlugInProxyRegistry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.PlugIns
{
    using System;
    using System.Collections.Concurrent;
    using System.Reflection;
    using System.Runtime.CompilerServices;

    /// <summary>
    /// Registry for compile-time generated broadcast plug-in proxy factories.
    /// </summary>
    public static class PlugInProxyRegistry
    {
        private static readonly ConcurrentDictionary<Type, Func<PlugInManager, object>> Factories = new();
        private static readonly ConcurrentDictionary<Module, bool> InitializedModules = new();

        /// <summary>
        /// Registers a factory creating the <see cref="IPlugInContainer{TPlugIn}"/> proxy for <typeparamref name="TPlugIn"/>.
        /// </summary>
        /// <typeparam name="TPlugIn">The broadcast plug-in point interface type.</typeparam>
        /// <param name="factory">The factory accepting a <see cref="PlugInManager"/>.</param>
        public static void Register<TPlugIn>(Func<PlugInManager, IPlugInContainer<TPlugIn>> factory)
            where TPlugIn : class
        {
            ArgumentNullException.ThrowIfNull(factory);
            Factories[typeof(TPlugIn)] = factory;
        }

        internal static bool TryCreate<TPlugIn>(PlugInManager manager, out IPlugInContainer<TPlugIn>? container)
            where TPlugIn : class
        {
            var interfaceType = typeof(TPlugIn);
            if (!Factories.TryGetValue(interfaceType, out var factory))
            {
                EnsureModuleInitialized(interfaceType.Module);
                if (!Factories.TryGetValue(interfaceType, out factory))
                {
                    container = null;
                    return false;
                }
            }

            container = factory(manager) as IPlugInContainer<TPlugIn>;
            return container is not null;
        }

        private static void EnsureModuleInitialized(Module module)
        {
            if (InitializedModules.TryAdd(module, true))
            {
                RuntimeHelpers.RunModuleConstructor(module.ModuleHandle);
            }
        }
    }
}
