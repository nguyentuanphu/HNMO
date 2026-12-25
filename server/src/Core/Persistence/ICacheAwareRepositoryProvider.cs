// <copyright file="ICacheAwareRepositoryProvider.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>A provider which keeps the configuration in the memory.</summary>
public interface ICacheAwareRepositoryProvider : IRepositoryProvider
{
    /// <summary>Loads the configuration, if it isn't in the memory yet.</summary>
    void EnsureCachesForCurrentGameConfiguration();

    /// <summary>Forgets the configuration, so that the next request loads it again.</summary>
    void ResetCache();

    /// <summary>Brings the values of a changed object to the one in the memory, which stays the same object.</summary>
    /// <param name="changedInstance">The changed object.</param>
    /// <returns>The task.</returns>
    ValueTask UpdateCachedInstanceAsync(object changedInstance);
}
