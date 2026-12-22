// <copyright file="IMigratableDatabaseContextProvider.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Threading;

/// <summary>A provider of contexts whose database can be made and brought up to date.</summary>
/// <remarks>Unconfirmed: the types of the parameters and results.</remarks>
public interface IMigratableDatabaseContextProvider : IPersistenceContextProvider
{
    /// <summary>Determines whether the database exists.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c>, if it exists.</returns>
    Task<bool> DatabaseExistsAsync(CancellationToken cancellationToken = default);

    /// <summary>Determines whether the database has all updates.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c>, if it has.</returns>
    Task<bool> IsDatabaseUpToDateAsync(CancellationToken cancellationToken = default);

    /// <summary>Applies the updates which the database doesn't have yet.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    Task ApplyAllPendingUpdatesAsync(CancellationToken cancellationToken = default);

    /// <summary>Waits until the database has all updates.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    Task WaitForUpdatedDatabaseAsync(CancellationToken cancellationToken = default);

    /// <summary>Determines whether the database can be reached.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c>, if it can.</returns>
    Task<bool> CanConnectToDatabaseAsync(CancellationToken cancellationToken = default);

    /// <summary>Determines whether the updates have to be applied without a question.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c>, if they have to.</returns>
    Task<bool> ShouldDoAutoSchemaUpdateAsync(CancellationToken cancellationToken = default);

    /// <summary>Removes all data and makes the database anew.</summary>
    /// <param name="recreate">Unconfirmed, also its name: a flag which is set by default. The database in memory doesn't use it.</param>
    /// <returns>A handle which is disposed when the first data is written (section 4.4).</returns>
    Task<IDisposable> ReCreateDatabaseAsync(bool recreate = true);

    /// <summary>Forgets the objects which were loaded.</summary>
    void ResetCache();
}
