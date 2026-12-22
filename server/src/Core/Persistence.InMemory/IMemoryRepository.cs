// <copyright file="IMemoryRepository.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.InMemory;

/// <summary>A repository which keeps its objects in memory.</summary>
/// <remarks>Unconfirmed: the members. The spec has only the name.</remarks>
public interface IMemoryRepository : IRepository
{
    /// <summary>Adds an object. It is dropped if the key is in use.</summary>
    /// <param name="key">The key.</param>
    /// <param name="obj">The object.</param>
    void Add(Guid key, object obj);

    /// <summary>Removes an object.</summary>
    /// <param name="key">The key.</param>
    void Remove(Guid key);

    /// <summary>Moves the objects which are new since the last call to their current identifiers.</summary>
    void OnSaveChanges();
}
