// <copyright file="LeavingObject.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// An object which leaves the view of an observer, with the number under which the observer knows it.
/// </summary>
/// <remarks>
/// Until the observer is told, the object may already be back on the map with another number.
/// </remarks>
/// <param name="obj">The object.</param>
internal sealed class LeavingObject(ILocateable obj) : IIdentifiable
{
    /// <summary>Gets the object.</summary>
    public ILocateable Object { get; } = obj;

    /// <summary>Gets the number which the object had.</summary>
    public ushort Id { get; } = obj.Id;
}
