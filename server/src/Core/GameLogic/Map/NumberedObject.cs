// <copyright file="NumberedObject.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// An object with the number which it had when something happened to it.
/// </summary>
/// <remarks>
/// Until an observer is told, the object may have left the map, and it may be back with another number.
/// A view has to read the number of an object at once when it's called, not after waiting for something. One gap remains:
/// if the number changes between the check and the view, the view gets the new one. So an object should not return to a map
/// in the same moment in which it leaves.
/// </remarks>
/// <param name="obj">The object.</param>
internal sealed class NumberedObject(ILocateable obj) : IIdentifiable
{
    /// <summary>Gets the object.</summary>
    public ILocateable Object { get; } = obj;

    /// <summary>Gets the number which the object had.</summary>
    public ushort Id { get; } = obj.Id;

    /// <summary>Gets a value indicating whether the object was dead. Whoever came to it at that moment doesn't see it.</summary>
    public bool WasDead { get; } = obj is IAttackable { IsAlive: false };

    /// <summary>Gets a value indicating whether the object still has this number.</summary>
    public bool IsCurrent => this.Object.Id == this.Id;
}
