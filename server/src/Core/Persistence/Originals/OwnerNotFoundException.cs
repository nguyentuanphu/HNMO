// <copyright file="OwnerNotFoundException.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>Is thrown if the object which owns the data doesn't exist.</summary>
/// <param name="ownerType">The type of the owner.</param>
/// <param name="ownerId">The identifier of the owner.</param>
/// <remarks>HNMO has its own file for this. It stands in for it, so that the project can be built and tested alone.</remarks>
public class OwnerNotFoundException(Type ownerType, Guid ownerId) : InvalidOperationException("Owner not found")
{
    /// <summary>Gets the type of the owner.</summary>
    public Type OwnerType { get; } = ownerType;

    /// <summary>Gets the identifier of the owner.</summary>
    public Guid OwnerId { get; } = ownerId;
}
