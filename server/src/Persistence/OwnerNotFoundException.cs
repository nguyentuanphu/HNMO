// <copyright file="OwnerNotFoundException.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>
/// The exception which is thrown when a data source can't find the requested owner object.
/// </summary>
public class OwnerNotFoundException : InvalidOperationException
{
    /// <summary>
    /// Initializes a new instance of the <see cref="OwnerNotFoundException"/> class.
    /// </summary>
    /// <param name="ownerType">The type of the owner.</param>
    /// <param name="ownerId">The requested id, or <see cref="Guid.Empty"/> if the first owner was requested.</param>
    public OwnerNotFoundException(Type ownerType, Guid ownerId)
        : base("Owner not found")
    {
        this.OwnerType = ownerType;
        this.OwnerId = ownerId;
    }

    /// <summary>
    /// Gets the type of the owner.
    /// </summary>
    public Type OwnerType { get; }

    /// <summary>
    /// Gets the requested id.
    /// </summary>
    public Guid OwnerId { get; }
}
