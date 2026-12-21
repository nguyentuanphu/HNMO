// <copyright file="PlugInRegistryStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.PlugIns
{
    using System;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.Linq;
    using System.Reflection;

    /// <summary>
    /// Synchronized cache and discovery helper for generated <see cref="IPlugInRegistry"/> instances
    /// and reflection-based fallback scanning.
    /// </summary>
    internal static class PlugInRegistryStore
    {
        private static readonly string[] IgnoredAssemblyPrefixes =
        {
            "System",
            "Microsoft",
            "Nito",
            "Blazor",
        };

        private static readonly ConcurrentDictionary<Assembly, IPlugInRegistry?> RegistryCache = new();

        public static bool AreGeneratedRegistriesDisabled()
        {
            return AppContext.TryGetSwitch(PlugInManager.DisableGeneratedRegistriesSwitch, out var disabled) && disabled;
        }

        public static bool ShouldScanAssembly(Assembly assembly)
        {
            var fullName = assembly.FullName;
            if (string.IsNullOrEmpty(fullName))
            {
                return false;
            }

            for (var i = 0; i < IgnoredAssemblyPrefixes.Length; i++)
            {
                if (fullName.StartsWith(IgnoredAssemblyPrefixes[i], StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }

        public static IPlugInRegistry? GetRegistry(Assembly assembly)
        {
            if (AreGeneratedRegistriesDisabled())
            {
                return null;
            }

            return RegistryCache.GetOrAdd(assembly, static asm =>
            {
                var attribute = asm.GetCustomAttribute<PlugInRegistryAttribute>();
                if (attribute is null)
                {
                    return null;
                }

                return Activator.CreateInstance(attribute.RegistryType) as IPlugInRegistry;
            });
        }

        public static IEnumerable<Type> DiscoverTypesSafely(Assembly assembly)
        {
            try
            {
                return FilterPlugInTypes(assembly.DefinedTypes.Select(t => t.AsType()));
            }
            catch (ReflectionTypeLoadException ex)
            {
                return FilterPlugInTypes(ex.Types.Where(static t => t is not null)!);
            }
            catch
            {
                return Array.Empty<Type>();
            }
        }

        public static IEnumerable<Type> DiscoverTypesStrict(Assembly assembly)
        {
            return FilterPlugInTypes(assembly.DefinedTypes.Select(t => t.AsType()));
        }

        public static Type? FindTypeById(Guid typeId)
        {
            if (typeId == Guid.Empty)
            {
                return null;
            }

            var assemblies = AppDomain.CurrentDomain.GetAssemblies();
            if (!AreGeneratedRegistriesDisabled())
            {
                foreach (var assembly in assemblies)
                {
                    if (!ShouldScanAssembly(assembly))
                    {
                        continue;
                    }

                    IPlugInRegistry? registry;
                    try
                    {
                        registry = GetRegistry(assembly);
                    }
                    catch
                    {
                        registry = null;
                    }

                    if (registry is null)
                    {
                        continue;
                    }

                    foreach (var registration in registry.PlugIns)
                    {
                        if (registration.Type.GUID == typeId)
                        {
                            return registration.Type;
                        }
                    }
                }
            }

            foreach (var assembly in assemblies)
            {
                if (!ShouldScanAssembly(assembly))
                {
                    continue;
                }

                IEnumerable<Type> types;
                try
                {
                    types = assembly.DefinedTypes.Select(static t => t.AsType());
                }
                catch (ReflectionTypeLoadException ex)
                {
                    types = ex.Types.Where(static t => t is not null)!;
                }
                catch
                {
                    continue;
                }

                foreach (var type in types)
                {
                    try
                    {
                        if (type.GUID == typeId)
                        {
                            return type;
                        }
                    }
                    catch
                    {
                        // Ignore dynamic or unloadable types without stable GUID metadata.
                    }
                }
            }

            return null;
        }

        private static List<Type> FilterPlugInTypes(IEnumerable<Type> candidateTypes)
        {
            var result = new List<Type>();
            foreach (var type in candidateTypes)
            {
                if (!type.IsClass || type.IsAbstract)
                {
                    continue;
                }

                if (type.GetCustomAttribute<PlugInAttribute>(inherit: true) is not null)
                {
                    result.Add(type);
                }
            }

            return result;
        }
    }
}
