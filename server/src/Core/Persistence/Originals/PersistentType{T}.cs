// <copyright file="PersistentType{T}.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>A stored type.</summary>
/// <typeparam name="T">The type.</typeparam>
/// <param name="factory">Creates an object.</param>
/// <remarks>HNMO has its own file for this. It stands in for it, so that the project can be built and tested alone.</remarks>
public sealed class PersistentType<T>(Func<T>? factory) : PersistentType(typeof(T), factory is not null)
    where T : class
{
    /// <inheritdoc />
    public override object? CreateInstance() => factory?.Invoke();
}
