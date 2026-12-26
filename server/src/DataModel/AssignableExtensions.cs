// <copyright file="AssignableExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel;

using HNMO.DataModel.Configuration;

/// <summary>
/// Extensions for <see cref="IAssignable{T}"/>.
/// </summary>
public static class AssignableExtensions
{
    /// <summary>
    /// Gets the object which a reference points to after the values of another object were assigned.
    /// </summary>
    /// <typeparam name="T">The type of the referenced object.</typeparam>
    /// <param name="gameConfiguration">The game configuration.</param>
    /// <param name="current">The object which is referenced now.</param>
    /// <param name="other">The object which the other one references. It may belong to another instance of the configuration.</param>
    /// <param name="isPart">If set to <c>true</c>, the referenced object is a part of the one which references it, so a new one is copied.</param>
    /// <returns>The object of the given configuration.</returns>
    public static T? ResolveReference<T>(this GameConfiguration gameConfiguration, T? current, T? other, bool isPart)
        where T : class
    {
        if (other is null)
        {
            return null;
        }

        if (object.Equals(current, other))
        {
            // Still the same object: changes of its own values are assigned to it separately.
            return current;
        }

        return gameConfiguration.GetObjectOfConfig(other)
               ?? (isPart ? (other as ICloneable<T>)?.Clone(gameConfiguration) : null);
    }

    /// <summary>
    /// Assigns a collection to another one, resolving the objects to the ones
    /// which are contained in the given <see cref="GameConfiguration"/>.
    /// </summary>
    /// <typeparam name="T">The type of the collection elements.</typeparam>
    /// <param name="collection">The target collection.</param>
    /// <param name="other">The other collection.</param>
    /// <param name="gameConfiguration">The game configuration.</param>
    public static void AssignCollection<T>(this ICollection<T> collection, ICollection<T> other, GameConfiguration gameConfiguration)
        where T : class
    {
        var itemsToRemove = collection.Except(other).ToList();
        var itemsToAdd = other.Except(collection).ToList();

        itemsToRemove.ForEach(i => collection.Remove(i));
        itemsToAdd.ForEach(i => collection.Add(
            gameConfiguration.GetObjectOfConfig(i)
            ?? (i as ICloneable<T>)?.Clone(gameConfiguration)
            ?? (i as ICloneable)?.Clone() as T
            ?? i));
    }

    /// <summary>
    /// Assigns a collection to another one.
    /// </summary>
    /// <typeparam name="T">The type of the collection values.</typeparam>
    /// <param name="collection">The target collection.</param>
    /// <param name="other">The other collection.</param>
    public static void AssignCollection<T>(this ICollection<T> collection, ICollection<T> other)
        where T : struct
    {
        var itemsToRemove = collection.Except(other).ToList();
        var itemsToAdd = other.Except(collection).ToList();

        itemsToRemove.ForEach(i => collection.Remove(i));
        itemsToAdd.ForEach(collection.Add);
    }
}