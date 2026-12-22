// <copyright file="PersistentType.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>A stored type.</summary>
/// <param name="type">The type.</param>
/// <param name="hasFactory">If set to <c>true</c>, objects can be created without arguments.</param>
/// <remarks>HNMO has its own file for this. It stands in for it, so that the project can be built and tested alone.</remarks>
public abstract class PersistentType(Type type, bool hasFactory)
{
    /// <summary>Gets the type.</summary>
    public Type Type { get; } = type;

    /// <summary>Gets a value indicating whether objects can be created without arguments.</summary>
    public bool HasFactory { get; } = hasFactory;

    /// <summary>Creates an object.</summary>
    /// <returns>The object, or <c>null</c> without a factory.</returns>
    public abstract object? CreateInstance();
}
