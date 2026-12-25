// <copyright file="ICachedRepository.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

/// <summary>A repository which keeps its objects.</summary>
internal interface ICachedRepository : IRepository
{
    /// <summary>Replaces, adds or removes an object, if the objects were loaded already.</summary>
    /// <param name="id">The identifier.</param>
    /// <param name="item">The object, or <c>null</c> to remove it.</param>
    void Refresh(Guid id, object? item);

    /// <summary>Forgets all objects.</summary>
    void Reset();
}
