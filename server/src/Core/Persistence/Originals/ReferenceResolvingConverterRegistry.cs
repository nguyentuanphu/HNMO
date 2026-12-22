// <copyright file="ReferenceResolvingConverterRegistry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Json;

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

/// <summary>Knows the converters which were generated together with the stored classes.</summary>
/// <remarks>HNMO has its own file for this. It stands in for it, so that the project can be built and tested alone.</remarks>
public static class ReferenceResolvingConverterRegistry
{
    private static readonly ConcurrentDictionary<Type, Func<Type[], JsonConverter>> Factories = new();

    /// <summary>Registers the converter of a class. The generated code calls it.</summary>
    /// <typeparam name="T">The class.</typeparam>
    /// <param name="factory">Creates the converter. Its argument are the types which it leaves out.</param>
    public static void Register<T>(Func<Type[], JsonConverter<T>> factory)
        where T : class
        => Factories[typeof(T)] = factory;

    /// <summary>Creates the converter of a class.</summary>
    /// <param name="type">The class.</param>
    /// <param name="ignoredTypes">The types which it leaves out.</param>
    /// <returns>The converter, if there is one for this class.</returns>
    public static JsonConverter? TryCreate(Type type, Type[] ignoredTypes)
    {
        if (!Factories.TryGetValue(type, out var factory))
        {
            RuntimeHelpers.RunModuleConstructor(type.Module.ModuleHandle);
            Factories.TryGetValue(type, out factory);
        }

        return factory?.Invoke(ignoredTypes);
    }
}
