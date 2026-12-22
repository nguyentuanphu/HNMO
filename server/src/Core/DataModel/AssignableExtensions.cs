// <copyright file="AssignableExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel;

using HNMO.DataModel.Configuration;

/// <summary>
/// Extensions to take over the elements of collections.
/// </summary>
public static class AssignableExtensions
{
    /// <summary>
    /// Removes the elements which the other collection does not have, and adds those which are missing.
    /// An added element is the equal object of the configuration, or else a clone, or else the element itself.
    /// </summary>
    /// <typeparam name="T">The type of the elements.</typeparam>
    /// <param name="collection">The collection to change.</param>
    /// <param name="other">The other collection.</param>
    /// <param name="gameConfiguration">The configuration in which the elements are looked up.</param>
    public static void AssignCollection<T>(this ICollection<T> collection, ICollection<T> other, GameConfiguration gameConfiguration)
        where T : class
    {
        Assign(collection, other, x => gameConfiguration.GetObjectOfConfig(x) ?? (x as ICloneable<T>)?.Clone(gameConfiguration) ?? (x as ICloneable)?.Clone() as T ?? x);
    }

    /// <summary>
    /// Removes the values which the other collection does not have, and adds those which are missing.
    /// </summary>
    /// <typeparam name="T">The type of the values.</typeparam>
    /// <param name="collection">The collection to change.</param>
    /// <param name="other">The other collection.</param>
    public static void AssignCollection<T>(this ICollection<T> collection, ICollection<T> other)
        where T : struct
    {
        Assign(collection, other, x => x);
    }

    private static void Assign<T>(ICollection<T> collection, ICollection<T> other, Func<T, T> resolve)
    {
        var added = other.Except(collection).ToList();
        foreach (var element in collection.Where(x => !other.Contains(x)).ToList())
        {
            collection.Remove(element);
        }

        added.ForEach(x => collection.Add(resolve(x)));
    }
}
