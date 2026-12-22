// <copyright file="StoredObject.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>Checks that an object is of the stored type.</summary>
internal static class StoredObject
{
    /// <summary>Gets the object as the stored type.</summary>
    /// <typeparam name="TStored">The stored type.</typeparam>
    /// <param name="value">The object.</param>
    /// <returns>The same object.</returns>
    /// <exception cref="ArgumentException">The object isn't of the stored type.</exception>
    public static TStored Get<TStored>(object? value)
        where TStored : class
        => value as TStored ?? throw new ArgumentException($"The object has to be of the type {typeof(TStored)}, but is {value?.GetType().ToString() ?? "null"}.", nameof(value));
}
